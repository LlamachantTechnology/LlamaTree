using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit.Abstractions;

namespace LlamaTree.Tests;

/// <summary>
/// The host's supervisor of a running application, tried on the booking sample for real: a commit of the sample's
/// repository is copied out, built by the SDK and started as a process on 127.0.0.1, and what the session says of it
/// is held against what is there (processes by number and start, listeners, folders). Beside a session a service of
/// the same program is left running that no session started (<see cref="DecoyAsync"/>): whatever a session does,
/// that one has to be answering afterwards. Every process ended here is one a test or its session started.
/// </summary>
public partial class EngineeringApplicationSessionTests(BookingSample sample, ITestOutputHelper said) : IClassFixture<BookingSample>, IDisposable
{
    private readonly TempFolder temp = new();
    private readonly List<AppSession> made = [];
    private int stores;

    /// <summary>The packages already on this computer: what a session's builder may read its dependencies from.</summary>
    private static string Packages => Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } set ? set
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    private static readonly AppSessionLimits Limits = new(TimeSpan.FromSeconds(240), TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(20));

    /// <summary>dotnet as a profile holds it: found once, by its full path, with the digest of its contents.</summary>
    private static readonly Lazy<AppFileRef> Dotnet = new(() => AppSpecs.Ok(AppExecutables.Resolve("dotnet", [])));

    private string Sessions => Path.Combine(temp.Path, "sessions");
    private string HostData => Path.Combine(temp.Path, "host data");

    public void Dispose()
    {
        // Whatever a test left: only ever sessions made here, each putting away what it started itself.
        foreach (var session in made) session.DisposeAsync().AsTask().GetAwaiter().GetResult();
        temp.Dispose();
    }

    private static JsonArray Texts(params string[] texts) => new([.. texts.Select(t => (JsonNode?)t)]);

    /// <summary>A scenario as a run approved it, with the trusted profiles it was approved against and the run's own record of the approval.</summary>
    private sealed record Scenario(AppPinned Pinned, AppTrusted Trusted, ScenarioRef Approved);

    /// <summary>
    /// The trusted profiles as written for the sample, before anything has read them, with what a test changes in
    /// them: the first is the booking service as a session starts it, built in the copy by dotnet (named by its
    /// full path and digest), told the file to answer in and this go's id, stopped by ending its input.
    /// </summary>
    private static JsonObject Written(Action<JsonObject>? profile = null, string[]? resources = null, Action<JsonObject>? catalog = null)
    {
        var all = AppSpecs.Catalog();
        {
            var p = all["profiles"]![0]!.AsObject();
            p["build"] = new JsonObject { ["executable"] = Dotnet.Value.Name, ["digest"] = Dotnet.Value.Digest, ["arguments"] = Texts("build", "{copy}/src/Booking.Service/Booking.Service.csproj", "-nologo", "-v:q", "-m:1", "-nodeReuse:false") };
            p["launch"] = new JsonObject
            {
                ["executable"] = Dotnet.Value.Name, ["digest"] = Dotnet.Value.Digest,
                ["arguments"] = Texts("{copy}/src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll", "--store", "{store}", "--seed", "{fixture}", "--port", "{port}", "--port-file", "{ready}", "--instance", "{invocation}", "--stop-on-stdin-close"),
            };
            p["resources"] = Texts(resources ?? []);
            profile?.Invoke(p);
            catalog?.Invoke(all);
        }
        return all;
    }

    /// <summary>The booking scenario, approved for a run and read back for running, against the trusted profiles as <see cref="Written"/> and read.</summary>
    private Scenario Approved(Action<JsonObject>? profile = null, string fixture = BookingSample.Seed, string[]? resources = null, Action<JsonObject>? catalog = null)
    {
        var trusted = AppSpecs.Ok(AppTrusted.Read(Written(profile, resources, catalog).ToJsonString()));
        var store = new AppScenarioStore(Path.Combine(temp.Path, "run-" + Interlocked.Increment(ref stores)), AppSpecs.RunId, AppCollection.Disclosed, [sample.Repo]);
        var run = new AppSpecs.RunRecord();
        var given = AppSpecs.Ok(store.Define(AppSpecs.Owner, AppSpecs.Booking(s => s["fixture"] = fixture), "approval-1", trusted, run.At(AppStage.Planning)));
        AppSpecs.Ok(AppSpecs.Recording(store, run, given, AppSpecs.Owner));
        var pinned = AppSpecs.Ok(store.Use(AppSpecs.Host, given.Kept.Spec.Id, trusted, run.Now));
        // The run's reference as the run keeps it: with what the scenario was approved to run with.
        var reference = run.Approved.Single();
        reference.Identity = pinned.Identity;
        return new Scenario(pinned, trusted, reference);
    }

    /// <summary>
    /// <paramref name="read"/> with its profile changed after it was read: trusted profiles made without their reader, pinned and recorded
    /// by the run as if they had been approved so. What the session refuses of them, it refuses by itself.
    /// </summary>
    private static Scenario Unread(Scenario read, Func<Teams.Engineering.ApplicationTests.AppProfile, Teams.Engineering.ApplicationTests.AppProfile> change)
    {
        var unread = read.Trusted with { Profiles = [.. read.Trusted.Profiles.Select(p => p.Id == read.Pinned.Profile.Id && p.Version == read.Pinned.Profile.Version ? change(p) : p)] };
        var with = AppSpecs.Ok(unread.Pin(read.Pinned.Spec));
        Assert.NotEqual(read.Pinned.Identity, with.Identity);
        var recorded = new ScenarioRef { Id = read.Approved.Id, Version = read.Approved.Version, Digest = read.Approved.Digest, Required = read.Approved.Required, Role = read.Approved.Role, Approval = read.Approved.Approval, Identity = with.Identity };
        return new Scenario(with, unread, recorded);
    }

    /// <summary>
    /// How long a test waits for something the session bounds: the limits that bound it, added up, and as much again with a little more for a
    /// machine that is busy. A wait that runs out is then a limit that was not kept, and not a guess that was too short.
    /// </summary>
    private static TimeSpan Within(params TimeSpan[] limits) => TimeSpan.FromTicks(limits.Sum(l => l.Ticks) * 2) + TimeSpan.FromSeconds(15);

    private Scenario? usual;

    private static string NewGo() => "go-" + Guid.NewGuid().ToString("N")[..12];

    /// <summary>A go a person asked for, to look at something: with no reservation, and said to be that.</summary>
    private async Task<AppSessionRequest> RequestAsync(string variant = "correction", Scenario? scenario = null, AppSessionLimits? limits = null)
    {
        scenario ??= usual ??= Approved();
        var (go, commit) = (NewGo(), await sample.CommitAsync(variant));
        return new(sample.Repo, commit, scenario.Pinned, scenario.Trusted, scenario.Approved, go, limits ?? Limits)
        {
            Attended = AppAttendance.ByPerson("a test", go, commit, scenario.Pinned.Identity), Purpose = CheckPurpose.Diagnostic, PackageCache = Packages,
        };
    }

    /// <summary>Where the tests' git keeps the folder with no hooks in it and the file with nothing in it: under the test's own folder, never under the app's data.</summary>
    private string GitNothing => Path.Combine(temp.Path, "git-nothing");

    /// <summary>
    /// What the sessions' git commands are given in these tests: a global configuration of the tests' own (and the
    /// system's left out), so that a setting of the machine's or of whoever runs the tests changes nothing here.
    /// </summary>
    private PullRequestHeadsOptions GitOptions()
    {
        var global = Path.Combine(temp.Path, "git-global.config");
        if (!File.Exists(global)) File.WriteAllText(global, "[llamatree]\n\ttest = isolated\n");
        return new PullRequestHeadsOptions { Isolation = new Dictionary<string, string?> { ["GIT_CONFIG_GLOBAL"] = global, ["GIT_CONFIG_NOSYSTEM"] = "1" }, SafeRoot = GitNothing };
    }

    private AppSessions Host(EngineeringJournal? journal = null) => new(Sessions, HostData, journal, GitOptions()) { AboveTop = temp.Path };   // nothing a session is held to here depends on what stands above the tests' own folder on this computer

    /// <summary>
    /// The request as a person asks for it now: their word is given for one go, of one commit and one scenario, and
    /// is good once, so a test that changes any of those, or asks twice, has the person ask again. One that says
    /// nobody is there stays that.
    /// </summary>
    private static AppSessionRequest Asked(AppSessionRequest request) =>
        request.Attended == null ? request : request with { Attended = AppAttendance.ByPerson(request.Attended.Surface, request.InvocationId, request.Commit, request.Pinned.Identity) };

    private static Task<AppSessionReport> RunAsync(AppSessions host, AppSessionRequest request, Func<AppBound, CancellationToken, Task> driver) => host.RunAsync(Asked(request), driver);

    private async Task<AppSession> PrepareAsync(AppSessions host, AppSessionRequest request)
    {
        var session = await host.PrepareAsync(Asked(request));
        lock (made) made.Add(session);
        return session;
    }

    /// <summary>A service of the sample's starting commit that no session started: the same program under the same name, on a port of its own.</summary>
    private async Task<BookingService> DecoyAsync()
    {
        try { return await sample.StartAsync("base"); }
        catch (TimeoutException ex) { throw new InvalidOperationException("The service that is to be left alone didn't start: " + ex.Message); }
    }

    /// <summary>Whether the very process that was <paramref name="pid"/>, started at <paramref name="startedAt"/>, is still running.</summary>
    private static bool Running(int pid, DateTime startedAt) => AppProcessIdentity.Of(pid) is { } now && (now.StartedAt - startedAt).Duration() <= AppProcessIdentity.Slack;

    /// <summary>Ends a process this test, or a session of it, started: by its number and the moment it was seen started at, both.</summary>
    private static void EndOwn(int pid, DateTime startedAt)
    {
        try
        {
            using var left = Process.GetProcessById(pid);
            if ((left.StartTime.ToUniversalTime() - startedAt).Duration() <= AppProcessIdentity.Slack) { left.Kill(entireProcessTree: true); left.WaitForExit(10_000); }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private static async Task AnswersAsync(BookingService decoy)
    {
        using var health = await decoy.Http.GetAsync("/health");
        using var body = JsonDocument.Parse(await health.Content.ReadAsStringAsync());
        Assert.Equal(decoy.Instance, body.RootElement.GetProperty("instance").GetString());
        Assert.Equal(decoy.ProcessId, body.RootElement.GetProperty("pid").GetInt32());
    }

    private void Say(AppSessionReport report) =>
        said.WriteLine($"{report.SessionId}: {report.Stage}, {report.Outcome}{(report.Reason != null ? "/" + report.Reason : "")}, cleanup {report.Cleanup}. {report.Why}{(report.Journal != null ? " Journal: " + report.Journal : "")}");

    /// <summary>What a session has to have left: no process of its own, nothing listening where it listened, no folder, no record.</summary>
    private void NothingLeft(AppSessions host, AppSessionReport report, bool itsPort = true)
    {
        Say(report);
        Assert.Equal(AppSessionStage.Stopped, report.Stage);
        if (report.Launch is { } launch) Assert.False(Running(launch.ProcessId, launch.StartedAt), $"Process {launch.ProcessId} of {report.SessionId} is still running.");
        if (itsPort && report.Readiness?.Port is { } port && report.Readiness.Listener == AppListener.Owned) Assert.True(AppSessionNative.Free(port), $"Something still listens on {port}.");
        if (report.Root.Length > 0) Assert.False(Directory.Exists(report.Root), $"{report.Root} is still there.");
        Assert.DoesNotContain(host.Store.Records(), r => r.SessionId == report.SessionId);
        Assert.Empty(report.Quarantined);
    }

    private static async Task<int> CountAsync(HttpClient http, Uri origin)
    {
        using var reply = await http.GetAsync(new Uri(origin, "bookings"));
        using var body = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("count").GetInt32();
    }

    private static readonly Func<AppBound, CancellationToken, Task> Nothing = (_, _) => Task.CompletedTask;

    /// <summary>Something on this computer that is not the application and answers every request the same way: what stands in for another process on a port.</summary>
    private sealed class Stranger : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new();
        private readonly Task serving;
        private int asked;

        public Stranger(Func<string> answer)
        {
            listener.Start();
            serving = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                    try
                    {
                        using var client = await listener.AcceptTcpClientAsync(stop.Token);
                        var stream = client.GetStream();
                        await stream.ReadAsync(new byte[4096], stop.Token);
                        Interlocked.Increment(ref asked);
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(answer()), stop.Token);
                    }
                    catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException) { }
            });
        }

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        public int Asked => Volatile.Read(ref asked);

        public static string Redirect => "HTTP/1.1 302 Found\r\nLocation: http://example.invalid/health\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        public static string Json(string body) => $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";

        public async ValueTask DisposeAsync()
        {
            stop.Cancel();
            listener.Stop();
            await serving;
        }
    }

    // ---------------------------------------------------------------- commits made for a test, without touching the repository's folder

    private string Git(string? input, params string[] arguments)
    {
        var psi = sample.GitStart(arguments);
        psi.RedirectStandardInput = true;
        using var p = Process.Start(psi)!;
        var (output, error) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
        if (input != null) p.StandardInput.Write(input);
        p.StandardInput.Close();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, error.Result);
        return output.Result.Trim();
    }

    /// <summary>A commit on top of <paramref name="variant"/> with more entries at its top: each a mode ("100644", "120000", "160000"), a name and what it holds (a file's text, a link's target, a commit's id).</summary>
    private async Task<string> CommitWithAsync(string variant, params (string Mode, string Name, string Holds)[] more)
    {
        var parent = await sample.CommitAsync(variant);
        var entries = Git(null, "ls-tree", parent).Replace("\r", "");
        foreach (var (mode, name, holds) in more)
            entries += mode == "160000" ? $"\n160000 commit {holds}\t{name}" : $"\n{mode} blob {Git(holds, "hash-object", "-w", "--stdin")}\t{name}";
        return Git("made for a test", "commit-tree", Git(entries + "\n", "mktree"), "-p", parent);
    }

    /// <summary>A file MSBuild reads beside every project of the commit: what a candidate can make a build do.</summary>
    private static string AfterBuild(string tasks) =>
        $"""<Project><Target Name="MadeForATest" AfterTargets="Build" Condition="'$(MSBuildProjectName)' == 'Booking.Service'">{tasks}</Target></Project>""";

    // ---------------------------------------------------------------- the whole of it

    [BookingSampleFact]
    public async Task A_session_builds_the_commit_in_a_copy_of_its_own_starts_it_and_leaves_nothing_behind()
    {
        await using var decoy = await DecoyAsync();
        var planted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables()) planted[e.Key.ToString()!] = e.Value?.ToString() ?? "";
        foreach (var name in new[] { "GITHUB_TOKEN", "GH_ENTERPRISE_TOKEN", "ANTHROPIC_API_KEY", "OPENAI_API_KEY", "AWS_SECRET_ACCESS_KEY", "AZURE_CLIENT_SECRET", "GOOGLE_APPLICATION_CREDENTIALS", "MY_SERVICE_TOKEN", "SSH_AUTH_SOCK", "GIT_DIR", "UNLISTED_THING" })
            planted[name] = "planted-" + name;
        var started = new ConcurrentDictionary<string, IReadOnlyDictionary<string, string>>();
        // A folder with spaces in its name, as a person's own often has.
        var host = new AppSessions(Path.Combine(temp.Path, "my sessions", "of today"), HostData) { Parent = planted, Environments = (role, all) => started[role] = all };
        // The person's own packages, as far as the session is told of any: a folder with something in it, which has to be as it was afterwards, to the moment each thing in it was written.
        var theirs = Path.Combine(temp.Path, "the person's packages");
        Directory.CreateDirectory(Path.Combine(theirs, "some.package", "1.0.0"));
        File.WriteAllText(Path.Combine(theirs, "some.package", "1.0.0", "some.package.nuspec"), "<package />");
        // (A folder by its name, a file by its name, its size and the moment it was last written: the system moves a folder's own moment by itself for a while after something was made in it.)
        string[] Kept() => [.. new DirectoryInfo(theirs).EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Select(e => $"{Path.GetRelativePath(theirs, e.FullName)} {(e is FileInfo f ? $"{f.Length} {f.LastWriteTimeUtc.Ticks}" : "a folder")}").Order(StringComparer.Ordinal)];
        var asItWas = Kept();
        var request = (await RequestAsync()) with { PackageCache = theirs };

        AppBound? given = null;
        var (count, refused) = (-1, 0);
        var report = await RunAsync(host, request, async (bound, ct) =>
        {
            given = bound;
            using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
            using var reply = await http.PostAsync(AppSpecs.Ok(AppPaths.Target(bound.Origin!, "/bookings")), new StringContent("""{"start":"2030-01-15T10:00:00Z","end":"2030-01-15T11:00:00Z"}""", Encoding.UTF8, "application/json"), ct);
            refused = (int)reply.StatusCode;
            count = await CountAsync(http, bound.Origin!);
        });
        var shown = report.ToJson();
        shown["build"]?.AsObject().Remove("manifest");
        said.WriteLine(shown.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        Assert.True(report.Outcome == AppSessionOutcome.Ok, report.Why + "\n" + report.BuildOutput + report.Error);
        Assert.Equal((AppCompletion.Complete, AppCleanup.Complete), (report.Completion, report.Cleanup));
        // The driver was given the application that was started, on this computer, and it is the corrected build: the booking inside another is refused and one is kept.
        Assert.Equal((409, 1), (refused, count));
        Assert.Equal($"http://127.0.0.1:{report.Readiness!.Port}/", given!.Origin!.ToString());
        Assert.NotEqual(decoy.Port, report.Readiness.Port);
        // Which process and which build: seen, and said as digests.
        Assert.True(Canonical.IsDigest(report.Observed.Process) && Canonical.IsDigest(report.Observed.Build));
        Assert.Equal(report.Build!.Manifest!.Digest, report.Observed.Build);
        Assert.Equal((request.Commit, 0), (report.Build.Commit, report.Build.ExitCode));
        Assert.Equal(40, report.Build.Tree.Length);
        Assert.True(Canonical.IsDigest(report.Build.CommandIdentity) && Canonical.IsDigest(report.Build.Inputs));
        Assert.Equal("src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll", report.Build.Manifest.Entry);
        Assert.Contains(report.Build.Manifest.Files, f => f.Path.EndsWith("/Booking.Core.dll", StringComparison.Ordinal));
        // Everything of the copy is listed, and so looked at again after the driver: the sources and what a page would be served from, not only what is beside the entry.
        Assert.Contains(report.Build.Manifest.Files, f => f.Path == "Booking.slnx");
        // What was started: the profile's program by the full path and the contents it was approved with, in the copy, in a group of the session's own.
        var launch = report.Launch!;
        Assert.Equal((Dotnet.Value.Name, Dotnet.Value.Digest, Dotnet.Value.Digest), (launch.Executable, launch.ExecutableDigest, report.Build.ExecutableDigest));
        Assert.Equal(Path.Combine(report.Root, "copy"), launch.Folder);
        Assert.True(OriginPaths.Inside(launch.Artifact, report.Root));
        Assert.Contains(" ", report.Root);
        Assert.Equal(OperatingSystem.IsWindows() ? AppProcessGroup.Job : AppProcessGroup.ProcessGroup, launch.Group);
        // A driver of a service is given where it answers, and not which process it is: it has no use for that, and with it could end the application itself.
        Assert.True(given.ProcessId == null && given.StartedAt == null && !given.Owns(launch.ProcessId), "The driver of a service was told which process the application is.");
        Assert.Equal((AppListener.Owned, true, true, launch.ProcessId), (report.Readiness.Listener, report.Readiness.Loopback, report.Readiness.Echoed, report.Readiness.ReportedPid));
        Assert.Contains(launch.ProcessId, report.Readiness.ListenerProcesses);
        // What the go was, and what the host could not look at, said and not left to be guessed.
        Assert.Equal((CheckPurpose.Diagnostic, (string?)null, "a test", (string?)null), (report.Purpose, report.Reservation, report.Attended, report.Journal));
        Assert.Contains(report.Unverified, u => u.Contains("network", StringComparison.OrdinalIgnoreCase));
        if (OperatingSystem.IsWindows()) Assert.Contains(report.Unverified, u => u.Contains("working folder", StringComparison.OrdinalIgnoreCase));
        // Which build answered this go, in a form only the host makes: handed on unchanged it is vouched for, and changed in any part it is not.
        var go = report.Go!;
        Assert.Equal((request.InvocationId, report.SessionId, request.Commit, report.Observed.Build, report.Observed.Process), (go.InvocationId, go.SessionId, go.Commit, go.Build, go.Process));
        Assert.True(host.Vouches(go));
        Assert.False(host.Vouches(go with { Build = "sha256:" + new string('0', 64) }));
        Assert.False(host.Vouches(go with { InvocationId = "go-another" }));
        Assert.False(host.Vouches(go with { Check = "" }));
        Assert.False(new AppSessions(Sessions, Path.Combine(temp.Path, "another host")).Vouches(go));
        // What whoever judges goes is given of it: only by the host, only for a go it vouches for, and everything in it under the host's check value, how it was put away and what it was for included.
        var vouched = host.Vouched(go);
        Assert.NotNull(vouched);
        Assert.Equal((request.InvocationId, report.SessionId, request.Commit, report.Build.Tree, request.Pinned.Spec.Profile, request.Pinned.Identity, report.Observed.Build, report.Observed.Process),
            (vouched.InvocationId, vouched.SessionId, vouched.Commit, vouched.Tree, vouched.Profile, vouched.Identity, vouched.Build, vouched.Process));
        Assert.Equal((AppCleanup.Complete, CheckPurpose.Diagnostic, "", "", ""), (vouched.Cleanup, vouched.Purpose, vouched.RunId, vouched.TaskId, vouched.AttemptId));   // a person's own look is no run's
        Assert.True(vouched.Sequence > 0);
        foreach (var altered in new[]
        {
            go with { Cleanup = AppCleanup.Uncertain }, go with { Purpose = CheckPurpose.Candidate }, go with { RunId = "run-9" }, go with { TaskId = "task-9" }, go with { AttemptId = "attempt-9" }, go with { Sequence = go.Sequence + 1 },
            go with { Identity = Canonical.Digest("test", JsonValue.Create("another environment")) }, go with { Tree = new string('0', 40) }, go with { Profile = "another-profile" }, go with { Process = go.Build },
        })
            Assert.True(host.Vouched(altered) == null && !host.Vouches(altered));
        Assert.Null(host.Vouched(null));
        // The host's word about every go it started is, for a go that ended whole, that same go.
        var byHost = host.Started(report);
        Assert.Equal((go.InvocationId, go.Build, go.Process, (string?)null, AppCleanup.Complete, vouched.Sequence), (byHost?.InvocationId, byHost?.Build, byHost?.Process, byHost?.Trouble, byHost?.Cleanup, byHost?.Sequence ?? 0));
        Assert.Null(report.NotWhole);
        Assert.Null(host.Started(null));
        Assert.Null(new AppSessions(Sessions, Path.Combine(temp.Path, "another host")).Vouched(go));
        NothingLeft(host, report);
        // Nobody's working folder was built in: the repository's own has no build in it.
        Assert.False(Directory.Exists(Path.Combine(sample.Repo, "src", "Booking.Service", "bin")));

        // What each process was really started with: nothing an agent, Git or a cloud signs in with, nothing that isn't listed, and a home of the session's own.
        foreach (var role in new[] { AppSessionRole.Builder, AppSessionRole.Application })
        {
            var all = started[role];
            Assert.DoesNotContain(all, v => v.Value.StartsWith("planted-", StringComparison.Ordinal) || AppSessionEnvironment.Denied(v.Key) && v.Key != "NUGET_PACKAGES");
            Assert.True(OriginPaths.Inside(all["HOME"], report.Root) && OriginPaths.Inside(all["APPDATA"], report.Root) && OriginPaths.Inside(all["TEMP"], report.Root));
            Assert.Equal(AppSessionEnvironment.NoProxy, all["HTTPS_PROXY"]);
            // The builder writes packages into a folder of the session's own; the person's are named only as somewhere to read from. The application is told of neither.
            Assert.Equal(role == AppSessionRole.Builder, all.ContainsKey("NUGET_PACKAGES"));
            Assert.Equal(role == AppSessionRole.Builder ? theirs : null, all.GetValueOrDefault("RestoreFallbackFolders"));
            if (role == AppSessionRole.Builder) Assert.True(OriginPaths.Inside(all["NUGET_PACKAGES"], report.Root));
            Assert.DoesNotContain(all, v => v.Key != "RestoreFallbackFolders" && v.Value.Contains(theirs, StringComparison.OrdinalIgnoreCase));
        }
        // And the person's packages are as they were: nothing added, nothing changed, nothing written again.
        Assert.Equal(asItWas, Kept());
        Assert.DoesNotContain(given.Environment, v => v.Value.StartsWith("planted-", StringComparison.Ordinal));
        Assert.True(OriginPaths.Inside(given.Environment["HOME"], given.DriverFolder));
        // What recovery goes by is nowhere the application was given, nor above it.
        Assert.False(OriginPaths.Inside(host.Store.RecordOf(report.SessionId), host.Store.Folder));
        Assert.False(OriginPaths.Inside(host.Store.Folder, host.Store.Host));

        // And the service nobody here started is as it was.
        Assert.True(Running(decoy.ProcessId, AppProcessIdentity.Of(decoy.ProcessId)!.StartedAt));
        await AnswersAsync(decoy);
    }

    [BookingSampleFact]
    public async Task A_sessions_folder_named_by_a_second_spelling_is_named_to_its_processes_as_it_really_is()
    {
        var real = Path.Combine(temp.Path, "real sessions");
        Directory.CreateDirectory(real);
        string spelled;
        if (OperatingSystem.IsWindows()) spelled = @"\\.\" + real;   // the same folder, spelled as a device's: a spelling, not a link
        else
        {
            spelled = Path.Combine(temp.Path, "linked");
            Directory.CreateSymbolicLink(spelled, real);
        }
        var host = new AppSessions(spelled, HostData);
        Assert.Equal(real, host.Store.Folder);

        var session = await PrepareAsync(host, await RequestAsync());
        await session.BuildAsync();
        await session.StartAsync();
        await session.WaitReadyAsync();
        var ready = session.Collect();
        Assert.True(ready.Stage == AppSessionStage.Ready && ready.Outcome == AppSessionOutcome.Ok, ready.Why + ready.BuildOutput + ready.Error);
        Assert.StartsWith(real, ready.Root);
        Assert.StartsWith(real, ready.Launch!.Artifact);
        // Stopped before any driver was run: said as that, with no process vouched for, and nothing is left.
        await session.StopAsync();
        var report = session.Collect();
        Assert.Equal((AppSessionOutcome.Interrupted, AppSessionReason.Stopped, AppCompletion.Interrupted, AppCleanup.Complete), (report.Outcome, report.Reason, report.Completion, report.Cleanup));
        Assert.True(report.Observed.Process == null && report.Go == null);
        NothingLeft(host, report);
    }

    // ---------------------------------------------------------------- what is refused before anything is started

    private async Task<AppSessionReport> RefusedAsync(AppSessions host, AppSessionRequest request, string outcome = AppSessionOutcome.Refused)
    {
        var session = await PrepareAsync(host, request);
        await session.BuildAsync();
        await session.StartAsync();
        await session.StopAsync();
        var report = session.Collect();
        said.WriteLine($"{report.Reason}: {report.Why}");
        Assert.Equal(outcome, report.Outcome);
        Assert.True(report.Launch == null && report.Observed.Process == null && report.Go == null);
        Assert.False(string.IsNullOrWhiteSpace(report.Why));
        return report;
    }

    private static Action<JsonObject> Launch(Func<string, string> change) => p =>
    {
        var arguments = p["launch"]!["arguments"]!.AsArray();
        for (var i = 0; i < arguments.Count; i++) arguments[i] = change(arguments[i]!.GetValue<string>());
    };

    [BookingSampleFact]
    public async Task What_leaves_the_sessions_folder_or_brings_what_nobody_approved_is_refused_and_nothing_is_started()
    {
        var host = Host();
        var elsewhere = Path.Combine(temp.Path, "elsewhere");
        async Task<string?> ReasonAsync(Scenario? scenario = null, Func<AppSessionRequest, AppSessionRequest>? change = null, AppSessions? asked = null)
        {
            var request = await RequestAsync(scenario: scenario);
            return (await RefusedAsync(asked ?? host, change?.Invoke(request) ?? request)).Reason;
        }

        // A build that is somewhere else (someone's own working folder): nothing in the copy would be what answers.
        var theirs = Path.Combine(sample.Root, "checkouts", "base", "src", "Booking.Service", "bin", "Debug", "net10.0", "Booking.Service.dll");
        // Whoever reads the trusted profiles refuses a launch that names a file in another checkout; the session, given such a profile from
        // trusted profiles made without that reader, refuses it itself: nothing it starts is named in the copy.
        Assert.Equal(AppRefused.LaunchTarget, AppSpecs.Refused(AppTrusted.Read(Written(Launch(a => a.StartsWith("{copy}/", StringComparison.Ordinal) ? theirs : a)).ToJsonString())));
        Assert.Equal(AppSessionReason.NoTarget, await ReasonAsync(Unread(Approved(), p => p with { Launch = p.Launch with { Arguments = [.. p.Launch.Arguments.Select(a => a.StartsWith("{copy}/", StringComparison.Ordinal) ? theirs : a)] } })));
        // A store outside the session's folder, by its whole path, alone or behind a switch.
        Assert.Equal(AppSessionReason.OutputOutsideRoot, await ReasonAsync(Approved(Launch(a => a == "{store}" ? elsewhere : a))));
        // What a builder is told to write elsewhere, behind a switch. Whoever reads the trusted profiles now lets a runtime be given only the switches it
        // knows for it, and refuses each of these when the profiles are read. The session holds a profile to the same rules itself, so one from trusted
        // profiles made without that reader is refused by it under the same word; that such an argument leads out of the session's folder is the
        // session's own to see, and is seen below, where the arguments are looked at one by one (Outside).
        // A second forward slash makes this an absolute positional path to the SDK reader. Pin both
        // spellings everywhere, including the native temporary path the session actually uses.
        foreach (var (argument, word) in new[]
        {
            ("-p:OutDir=" + elsewhere, AppRefused.Shell), ("-o:" + elsewhere, AppRefused.LaunchTarget),
            (@"/out:C:\elsewhere\x", AppRefused.Shell), ("/out:/tmp/elsewhere/x", AppRefused.LaunchTarget),
            ("/out:" + elsewhere, OperatingSystem.IsWindows() ? AppRefused.Shell : AppRefused.LaunchTarget),
        })
        {
            Assert.Equal(word, AppSpecs.Refused(AppTrusted.Read(Written(p => p["build"]!["arguments"]!.AsArray().Add(argument)).ToJsonString())));
            Assert.Equal(word, await ReasonAsync(Unread(Approved(), p => p with { Build = p.Build! with { Arguments = [.. p.Build.Arguments, argument] } })));
        }
        // A file of more arguments, which nobody approved the contents of, is refused at every layer. Whoever reads the trusted
        // profiles refuses to read such a profile at all. The session holds every profile to the same rule itself, here one from
        // trusted profiles made without that reader, so nothing depends on a profile having come through it. And what the reader
        // refuses too (the same file named behind a switch) the session refuses under the same word; an argument that begins "@" only
        // once it is filled in is held to that by Outside, below.
        Assert.Equal(AppRefused.Shell, AppSpecs.Refused(AppTrusted.Read(Written(p => p["build"]!["arguments"]!.AsArray().Add("@{copy}/build.rsp")).ToJsonString())));
        Assert.Equal(AppRefused.Shell, await ReasonAsync(Unread(Approved(), p => p with { Build = p.Build! with { Arguments = [.. p.Build.Arguments, "@{copy}/build.rsp"] } })));
        Assert.Equal(AppRefused.Shell, AppSpecs.Refused(AppTrusted.Read(Written(p => p["build"]!["arguments"]!.AsArray().Add("-rsp:{copy}/build.rsp")).ToJsonString())));
        Assert.Equal(AppRefused.Shell, await ReasonAsync(Unread(Approved(), p => p with { Build = p.Build! with { Arguments = [.. p.Build.Arguments, "-rsp:{copy}/build.rsp"] } })));
        // Nothing to say where it listens in: a port that answers says nothing of who answers.
        Assert.Equal(AppSessionReason.NoPrivateChannel, await ReasonAsync(Approved(Launch(a => a == "{ready}" ? "{store}/said.json" : a))));

        // A scenario that is not what the run approved: another version's digest in the run's record, or a scenario changed after it was read.
        Assert.Equal(AppSessionReason.NotApproved, await ReasonAsync(change: r => r with { Approved = new ScenarioRef { Id = r.Approved.Id, Version = r.Approved.Version, Digest = "sha256:" + new string('1', 64), Required = true, Role = r.Approved.Role, Approval = r.Approved.Approval } }));
        Assert.Equal(AppSessionReason.NotApproved, await ReasonAsync(change: r => r with { Pinned = r.Pinned with { Spec = r.Pinned.Spec with { TimeoutSeconds = r.Pinned.Spec.TimeoutSeconds + 1 } } }));
        // A profile other than the trusted ones hold for it.
        Assert.Equal(AppSessionReason.NotApproved, await ReasonAsync(change: r => r with { Pinned = r.Pinned with { Profile = r.Pinned.Profile with { Launch = r.Pinned.Profile.Launch with { Arguments = [.. r.Pinned.Profile.Launch.Arguments, "--more"] } } } }));
        // A commit by a branch's name, one that isn't there, and a go for a candidate that nobody reserved.
        Assert.Equal(AppSessionReason.CommitUnknown, await ReasonAsync(change: r => r with { Commit = "main" }));
        Assert.Equal(AppSessionReason.CommitUnknown, await ReasonAsync(change: r => r with { Commit = new string('a', 40) }));
        Assert.Equal(AppSessionReason.NotReserved, await ReasonAsync(change: r => r with { Purpose = CheckPurpose.Candidate }));
        Assert.Equal(AppSessionReason.NotReserved, await ReasonAsync(change: r => r with { Purpose = null }));
        // Sessions kept inside the repository, and what recovery goes by kept where the application works or above it.
        Assert.Equal(AppSessionReason.Misplaced, await ReasonAsync(asked: new AppSessions(Path.Combine(sample.Repo, "sessions"), HostData)));
        Assert.False(Directory.Exists(Path.Combine(sample.Repo, "sessions")));
        Assert.Equal(AppSessionReason.Misplaced, await ReasonAsync(asked: new AppSessions(Sessions, Path.Combine(Sessions, "host"))));
        Assert.Equal(AppSessionReason.Misplaced, await ReasonAsync(asked: new AppSessions(Sessions, temp.Path)));
        Assert.Equal(AppSessionReason.Misplaced, await ReasonAsync(asked: new AppSessions(Sessions, Path.Combine(sample.Repo, "host"))));

        // Commits that bring something that isn't theirs: another repository, a link out (plain, and through another link), a filter for Git to run.
        await sample.MakeAsync();
        var main = await sample.CommitAsync("base");
        async Task<string?> OfCommitAsync(params (string, string, string)[] more)
        {
            var commit = await CommitWithAsync("base", more);
            return await ReasonAsync(change: r => r with { Commit = commit });
        }
        Assert.Equal(AppSessionReason.UnapprovedDependency, await OfCommitAsync(("160000", "vendor", main)));
        Assert.Equal(AppSessionReason.EscapingPath, await OfCommitAsync(("120000", "zz-out", "../../outside")));
        Assert.Equal(AppSessionReason.EscapingPath, await OfCommitAsync(("120000", "zz-top", "."), ("120000", "zz-out", "zz-top/..")));   // read as written it stays inside; followed, it is the folder above
        Assert.Equal(AppSessionReason.EscapingPath, await OfCommitAsync(("120000", "zz-a", "zz-b"), ("120000", "zz-b", "zz-a")));
        Assert.Equal(AppSessionReason.Filter, await OfCommitAsync(("100644", ".gitattributes", "*.cs filter=made-for-a-test\n")));

        Assert.False(Directory.Exists(elsewhere));
        Assert.Empty(host.Store.Records());
        // A link is followed as the system would follow it, through the commit's other links.
        var none = new Dictionary<string, string>();
        Assert.False(AppSession.LeadsOut("a/b/link", "../c", none));
        Assert.True(AppSession.LeadsOut("a/link", "../../c", none) && AppSession.LeadsOut("link", "/etc/passwd", none) && AppSession.LeadsOut("link", @"C:\Windows", none));
        Assert.True(AppSession.LeadsOut("out", "top/..", new Dictionary<string, string> { ["top"] = "." }));   // read as written it stays inside; followed, it is the folder above
        Assert.True(AppSession.LeadsOut("a", "b", new Dictionary<string, string> { ["a"] = "b", ["b"] = "a" }));   // leads nowhere: not a file of the commit
        Assert.False(AppSession.LeadsOut("in", "here/../..", new Dictionary<string, string> { ["here"] = "a/b" }));   // a/b/../.. is the top itself
        Assert.True(AppSession.LeadsOut("x", "y", new Dictionary<string, string> { ["y"] = "../z" }));
        // What a command names is looked at wherever a path can stand in it.
        var (root, copy) = (Path.Combine(temp.Path, "root"), Path.Combine(temp.Path, "root", "copy"));
        string? Of(params string[] arguments) => AppSession.Outside(new AppCommand(Dotnet.Value.Name, arguments, Dotnet.Value.Digest), "It", root, copy)?.Reason;
        Assert.Null(Of("build", Path.Combine(copy, "a.csproj"), "-nologo", "-v:q", "-m:1", "-p:OutDir=" + Path.Combine(root, "out"), "--port", "0"));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, Of("-o:" + elsewhere));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, Of("--output=" + elsewhere));
        Assert.Equal(AppSessionReason.OutputOutsideRoot, Of("-p:A=1;OutDir=" + elsewhere));
        Assert.Equal(AppSessionReason.ResponseFile, Of("@" + Path.Combine(copy, "x.rsp")));
    }

    [BookingSampleFact]
    public async Task Nobody_attending_is_refused_where_nothing_keeps_the_application_in()
    {
        var host = Host();
        // Nobody's word that they asked: there is no other way to say a person is there.
        var session = await PrepareAsync(host, (await RequestAsync()) with { Attended = null });
        await session.BuildAsync();
        await session.StartAsync();
        await session.DisposeAsync();
        var report = session.Collect();
        said.WriteLine(report.Why);
        Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.IsolationUnavailable, AppCleanup.NotRun), (report.Outcome, report.Reason, report.Cleanup));
        Assert.Contains("not a sandbox", report.Why);
        Assert.NotNull(AppSessionIsolation.Unavailable);
        Assert.Equal("", report.Root);
        Assert.Null(report.Attended);
        Assert.False(Directory.Exists(host.Store.Folder) && Directory.EnumerateFileSystemEntries(host.Store.Folder).Any());
    }

    [Fact]
    public void Nothing_an_agent_git_or_a_cloud_signs_in_with_reaches_the_builder_the_application_or_the_driver()
    {
        var folders = new AppSessionFolders(@"/s", "/s/copy", "/s/store", "/s/home", "/s/tmp", "/s/driver", "/s/packages");
        string[] secrets =
        [
            "GIT_DIR", "GIT_ASKPASS", "GH_TOKEN", "GH_HOST", "GITHUB_TOKEN", "GITHUB_ACTIONS", "ANTHROPIC_API_KEY", "CLAUDE_CODE_OAUTH_TOKEN", "OPENAI_API_KEY", "AWS_ACCESS_KEY_ID", "AWS_SESSION_TOKEN", "AZURE_CLIENT_SECRET",
            "GOOGLE_APPLICATION_CREDENTIALS", "GOOGLE_API_KEY", "NPM_TOKEN", "NUGET_API_KEY", "MY_SERVICE_TOKEN", "SIGNING_KEY", "DB_PASSWORD", "CLIENT_SECRET", "SSH_AUTH_SOCK", "SSH_AGENT_PID", "KUBECONFIG", "LLAMATREE_DATA", "DOCKER_HOST",
        ];
        var parent = secrets.ToDictionary(s => s, s => "secret-" + s);
        foreach (var (name, value) in new[] { ("PATH", "/usr/bin"), ("LANG", "en_GB.UTF-8"), ("HOME", "/home/me"), ("APPDATA", "/home/me/appdata"), ("USERPROFILE", "/home/me"), ("EDITOR", "vi"), ("ComSpec", "cmd"), ("DOTNET_ROOT", "/dotnet"), ("NUGET_PACKAGES", "/home/me/.nuget/packages") })
            parent[name] = value;

        Assert.All(secrets, s => Assert.True(AppSessionEnvironment.Denied(s), s));
        Assert.All(AppSessionEnvironment.Inherited, i => Assert.False(AppSessionEnvironment.Denied(i.Name) || string.IsNullOrWhiteSpace(i.Why), i.Name));
        foreach (var role in AppSessionRole.All)
        {
            var all = AppSessionEnvironment.For(role, folders, parent, packageCache: "/packages", extra: new Dictionary<string, string> { ["PLAYWRIGHT_BROWSERS_PATH"] = "/browsers", ["GITHUB_TOKEN"] = "secret-again" });
            Assert.DoesNotContain(all, v => v.Value.StartsWith("secret-", StringComparison.Ordinal));
            Assert.DoesNotContain(all, v => v.Value.Contains("/home/me", StringComparison.Ordinal));   // the person's own home, application data and packages
            Assert.False(all.ContainsKey("EDITOR"));   // not a secret, and not listed: left out all the same
            Assert.Equal(("/usr/bin", "en_GB.UTF-8", "/dotnet"), (all["PATH"], all["LANG"], all["DOTNET_ROOT"]));
            var home = role == AppSessionRole.Driver ? "/s/driver" : "/s/home";
            Assert.Equal((home, home, "/s/tmp", "/s/tmp"), (all["HOME"], all["USERPROFILE"], all["TEMP"], all["TMPDIR"]));
            Assert.StartsWith(home, all["APPDATA"]);
            Assert.Equal((AppSessionEnvironment.NoProxy, AppSessionEnvironment.NoProxy, "127.0.0.1,localhost,::1"), (all["HTTP_PROXY"], all["ALL_PROXY"], all["NO_PROXY"]));
            Assert.Equal(role == AppSessionRole.Builder, all.ContainsKey("ComSpec"));
            // The builder's packages are written in the session's own folder, never in the person's: theirs is somewhere to read from, and only the builder is told of it.
            Assert.Equal(role == AppSessionRole.Builder ? "/s/packages" : null, all.GetValueOrDefault("NUGET_PACKAGES"));
            Assert.Equal(role == AppSessionRole.Builder ? "/packages" : null, all.GetValueOrDefault("RestoreFallbackFolders"));
            Assert.Equal(role == AppSessionRole.Driver ? "/browsers" : null, all.GetValueOrDefault("PLAYWRIGHT_BROWSERS_PATH"));
            // Everything in it is listed with its reason, or set by the host: nothing came along unasked.
            string[] set = ["HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME", "TEMP", "TMP", "TMPDIR", "DOTNET_CLI_HOME", "DOTNET_NOLOGO", "DOTNET_CLI_TELEMETRY_OPTOUT",
                "DOTNET_GENERATE_ASPNET_CERTIFICATE", "DOTNET_CLI_UI_LANGUAGE", "VSLANG", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY", "MSBUILDDISABLENODEREUSE", "UseSharedCompilation", "DOTNET_CLI_USE_MSBUILD_SERVER", "NUGET_PACKAGES",
                "RestoreFallbackFolders", "PLAYWRIGHT_BROWSERS_PATH"];
            Assert.All(all.Keys, name => Assert.True(set.Contains(name, StringComparer.OrdinalIgnoreCase) || AppSessionEnvironment.Inherited.Any(i => i.Name == name), name));
        }
        // With no packages of the person's offered, the builder is told of none.
        Assert.False(AppSessionEnvironment.For(AppSessionRole.Builder, folders, parent).ContainsKey("RestoreFallbackFolders"));
        Assert.Throws<ArgumentException>(() => AppSessionEnvironment.For("writer", folders, parent));
    }

    [Fact]
    public void What_a_process_prints_is_kept_within_its_limit_whatever_it_prints()
    {
        var kept = new AppSessionOutput(head: 10, tail: 20);
        kept.Add("0123456");
        kept.Add("789abcdefghij");
        Assert.Equal((0L, "0123456789abcdefghij"), (kept.Dropped, kept.ToString()));
        for (var i = 0; i < 100_000; i++) kept.Add("0123456789");   // a line that never ends
        Assert.Equal(999_990L, kept.Dropped);
        var text = kept.ToString();
        Assert.StartsWith("0123456789\n[… ", text);
        Assert.EndsWith("left out here …]\n01234567890123456789", text);
        Assert.True(text.Length < 100);
        var ending = new AppSessionOutput(100, 100);
        ending.Add("first\nsecond line  \n");
        Assert.Equal(("first second line", "…line"), (ending.End(), ending.End(4)));
    }

    [Fact]
    public void A_listener_is_on_this_computer_alone_only_when_every_address_it_listens_on_is()
    {
        // Windows' table of listeners, as the system hands it over: a count, then a row for each. The port's high byte comes first.
        static byte[] V4(params (byte[] Address, int Port, int Pid)[] rows)
        {
            var table = new byte[4 + rows.Length * 24];
            BitConverter.GetBytes(rows.Length).CopyTo(table, 0);
            for (var i = 0; i < rows.Length; i++)
            {
                var at = 4 + i * 24;
                rows[i].Address.CopyTo(table, at + 4);
                (table[at + 8], table[at + 9]) = ((byte)(rows[i].Port >> 8), (byte)rows[i].Port);
                BitConverter.GetBytes(rows[i].Pid).CopyTo(table, at + 20);
            }
            return table;
        }
        static byte[] V6(byte[] address, int port, int pid)
        {
            var table = new byte[4 + 56];
            BitConverter.GetBytes(1).CopyTo(table, 0);
            address.CopyTo(table, 4);
            (table[4 + 20], table[4 + 21]) = ((byte)(port >> 8), (byte)port);
            BitConverter.GetBytes(pid).CopyTo(table, 4 + 52);
            return table;
        }
        Assert.Equal([(7, true)], AppSessionNative.Rows(V4(([127, 0, 0, 1], 5000, 7), ([0, 0, 0, 0], 5001, 8)), ipv6: false, 5000));
        Assert.Equal([(8, false)], AppSessionNative.Rows(V4(([127, 0, 0, 1], 5000, 7), ([0, 0, 0, 0], 5001, 8)), ipv6: false, 5001));
        Assert.Equal([(9, false)], AppSessionNative.Rows(V4(([192, 168, 1, 20], 5002, 9)), ipv6: false, 5002));
        Assert.Equal([(7, true)], AppSessionNative.Rows(V6(IPAddress.IPv6Loopback.GetAddressBytes(), 5000, 7), ipv6: true, 5000));
        Assert.Equal([(7, false)], AppSessionNative.Rows(V6(IPAddress.IPv6Any.GetAddressBytes(), 5000, 7), ipv6: true, 5000));
        Assert.Equal([(7, true)], AppSessionNative.Rows(V6(IPAddress.Loopback.MapToIPv6().GetAddressBytes(), 5000, 7), ipv6: true, 5000));
        // Linux writes the address in hexadecimal, as it lies in memory.
        Assert.True(AppSessionNative.LoopbackHex("0100007F") && AppSessionNative.LoopbackHex("00000000000000000000000001000000") && AppSessionNative.LoopbackHex("0000000000000000FFFF00000100007F"));
        Assert.False(AppSessionNative.LoopbackHex("00000000") || AppSessionNative.LoopbackHex("00000000000000000000000000000000") || AppSessionNative.LoopbackHex("1401A8C0"));
        // lsof writes it as a name.
        Assert.True(AppSessionNative.LoopbackName("127.0.0.1:5000") && AppSessionNative.LoopbackName("[::1]:5000") && AppSessionNative.LoopbackName("localhost:5000"));
        Assert.False(AppSessionNative.LoopbackName("*:5000") || AppSessionNative.LoopbackName("192.168.1.20:5000") || AppSessionNative.LoopbackName("[::]:5000"));

        // And asked of this computer for real: a listener of this very process on 127.0.0.1 is this process's, there alone.
        using var mine = new TcpListener(IPAddress.Loopback, 0);
        mine.Start();
        var seen = AppSessionNative.Listener(((IPEndPoint)mine.LocalEndpoint).Port, pid => pid == Environment.ProcessId, [Environment.ProcessId]);
        if (seen.State != AppListener.Unknown) Assert.Equal((AppListener.Owned, true), (seen.State, seen.Loopback));
        // Where the system's own library can't be found by one name, nothing throws: asked of a process's group, it says it doesn't know.
        if (!OperatingSystem.IsWindows()) Assert.True(AppSessionNative.GroupOf(Environment.ProcessId) != 0);
    }

    // ---------------------------------------------------------------- building

    [BookingSampleFact]
    public async Task A_build_that_runs_out_of_time_changes_its_sources_or_is_changed_before_the_start_is_never_started()
    {
        var host = Host();
        // Out of time: stopped, with nothing of it left running.
        var created = new ConcurrentDictionary<string, (int Pid, DateTime StartedAt)>();
        var timed = new AppSessions(Sessions, HostData) { Created = (_, role, pid) => created[role] = (pid, AppProcessIdentity.Of(pid)?.StartedAt ?? DateTime.MinValue) };
        var session = await PrepareAsync(timed, await RequestAsync(limits: Limits with { Build = TimeSpan.FromMilliseconds(250) }));
        await session.BuildAsync();
        var slow = session.Collect();
        Assert.Equal((AppSessionOutcome.BuildFailed, AppSessionReason.BuildTimeout, AppSessionStage.Prepared), (slow.Outcome, slow.Reason, slow.Stage));
        Assert.False(Running(created[AppSessionRole.Builder].Pid, created[AppSessionRole.Builder].StartedAt), "The build that ran out of time is still running.");
        await session.StartAsync();
        await session.StopAsync();
        Assert.Null(session.Collect().Launch);
        NothingLeft(timed, session.Collect());

        // A commit whose build rewrites a file of the commit: what it built is not that commit.
        var rewrites = await CommitWithAsync("correction", ("100644", "Directory.Build.targets", AfterBuild("""<WriteLinesToFile File="$(MSBuildThisFileDirectory)Booking.slnx" Lines="&lt;!-- rewritten by the build --&gt;" Overwrite="false" />""")));
        var report = await RunAsync(host, (await RequestAsync()) with { Commit = rewrites }, Nothing);
        Assert.True(report.Outcome == AppSessionOutcome.UnprovenTarget, report.Why + report.BuildOutput);
        Assert.Equal(AppSessionReason.BuildChangedSources, report.Reason);
        Assert.Contains("Booking.slnx", report.Why);
        Assert.Null(report.Launch);
        NothingLeft(host, report);

        // What was built is changed between the build and the start: not started.
        session = await PrepareAsync(host, await RequestAsync());
        await session.BuildAsync();
        Assert.True(session.Stage == AppSessionStage.Built, session.Collect().Why + session.Collect().BuildOutput);
        File.AppendAllText(Path.Combine(session.Folders!.Copy, "src", "Booking.Service", "bin", "Debug", "net10.0", "Booking.Service.runtimeconfig.json"), "\n");
        await session.StartAsync();
        await session.StopAsync();
        report = session.Collect();
        Assert.Equal((AppSessionOutcome.UnprovenTarget, AppSessionReason.TargetChanged), (report.Outcome, report.Reason));
        Assert.True(report.Launch == null && report.Observed.Process == null);
        NothingLeft(host, report);

        // A link put where a built file was: refused, not skipped over.
        var (root, copy) = (Path.Combine(temp.Path, "listed"), Path.Combine(temp.Path, "listed", "copy"));
        Directory.CreateDirectory(Path.Combine(copy, "bin"));
        File.WriteAllText(Path.Combine(copy, "bin", "app.dll"), "built");
        File.WriteAllText(Path.Combine(root, "outside.txt"), "not built");
        Assert.NotNull(AppBuildManifest.Of(copy, "bin/app.dll", out _));
        try
        {
            File.CreateSymbolicLink(Path.Combine(copy, "bin", "settings.json"), Path.Combine(root, "outside.txt"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // This account may not make a file link (Windows without developer mode): a folder link then, which needs no leave.
            Directory.CreateDirectory(Path.Combine(root, "outside"));
            FileSystemFixtures.Junction(Path.Combine(copy, "bin", "more"), Path.Combine(root, "outside"));
        }
        Assert.Null(AppBuildManifest.Of(copy, "bin/app.dll", out var why));
        Assert.Contains("link", why);
    }

    [BookingSampleFact]
    public async Task What_a_build_leaves_running_is_ended_with_the_build_and_is_nobody_elses()
    {
        var host = Host();
        // The commit's build starts a process that outlives it, and writes down which.
        var leaves = await CommitWithAsync("correction", ("100644", "Directory.Build.targets", AfterBuild(
            """<Exec Condition="'$(OS)' == 'Windows_NT'" Command="powershell -NoProfile -NonInteractive -Command &quot;(Start-Process -WindowStyle Hidden -PassThru ping -ArgumentList '-n','300','127.0.0.1').Id | Set-Content -Encoding ascii '$(MSBuildThisFileDirectory)..\left.pid'&quot;" />"""
            + """<Exec Condition="'$(OS)' != 'Windows_NT'" Command="sh -c 'sleep 300 &gt;/dev/null 2&gt;&amp;1 &amp; echo $! &gt; &quot;$(MSBuildThisFileDirectory)../left.pid&quot;'" />""")));
        var session = await PrepareAsync(host, (await RequestAsync()) with { Commit = leaves });
        await session.BuildAsync();
        var built = session.Collect();
        Assert.True(built.Stage == AppSessionStage.Built && built.Outcome == AppSessionOutcome.Ok, built.Why + built.BuildOutput);
        var left = int.Parse(File.ReadAllText(Path.Combine(built.Root, "left.pid")).Trim());
        // It was the session's (started by its build, in its group), so it was ended when the build was over: nothing of the build holds the copy while the application runs.
        for (var i = 0; i < 50 && AppProcessIdentity.Of(left) != null; i++) await Task.Delay(100);
        Assert.Null(AppProcessIdentity.Of(left));
        await session.StopAsync();
        NothingLeft(host, session.Collect());
    }

    [BookingSampleFact]
    public async Task One_build_is_started_from_by_several_goes_and_each_go_says_which_build_answered_it()
    {
        var host = Host();
        var first = await RequestAsync();
        await using var build = await host.BuildOnceAsync(Asked(first));
        Assert.True(build.Report.Outcome == AppSessionOutcome.Ok && build.Report.Stage == AppSessionStage.Built, build.Report.Why + build.Report.BuildOutput);
        Assert.Equal((first.Commit, build.Report.Observed.Build), (build.Commit, build.Digest));

        async Task<(AppSessionReport Report, int Count)> GoAsync()
        {
            var count = -1;
            var report = await RunAsync(host, (await RequestAsync()) with { Build = build }, async (bound, ct) =>
            {
                using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
                using var reply = await http.PostAsync(AppSpecs.Ok(AppPaths.Target(bound.Origin!, "/bookings")), new StringContent("""{"start":"2030-01-16T10:00:00Z","end":"2030-01-16T11:00:00Z"}""", Encoding.UTF8, "application/json"), ct);
                count = await CountAsync(http, bound.Origin!);
            });
            return (report, count);
        }
        // Two goes at once and one after them, all from the one build: each with a store, a port and a process of its own.
        var goes = (await Task.WhenAll(GoAsync(), GoAsync())).Append(await GoAsync()).ToList();
        foreach (var (report, count) in goes)
        {
            Assert.True(report.Outcome == AppSessionOutcome.Ok, report.Why + report.Error);
            Assert.Equal(2, count);   // its own store: the seed's booking and its own, and nobody else's
            Assert.Equal((build.Digest, true, first.Commit), (report.Observed.Build, report.Build!.Shared, report.Build.Commit));
            Assert.True(host.Vouches(report.Go) && report.Go!.Build == build.Digest);
            Assert.False(OriginPaths.Inside(report.Launch!.Folder, report.Root));   // started in the one build's copy, which is not the session's to remove
            NothingLeft(host, report);
        }
        Assert.Equal(3, goes.Select(g => g.Report.Go!.InvocationId).Distinct().Count());
        Assert.Equal(3, goes.Select(g => g.Report.Observed.Process).Distinct().Count());
        // Each is given to whoever judges it with where it comes among the host's goes: the one that was started after the other two comes after both.
        var order = goes.Select(g => host.Vouched(g.Report.Go)?.Sequence ?? 0).ToList();
        Assert.True(order.All(o => o > 0) && order.Distinct().Count() == 3 && order[2] > Math.Max(order[0], order[1]), string.Join(", ", order));
        Assert.True(Directory.Exists(build.Report.Root));

        // Another commit, or another approved profile, is not that build.
        var other = await RefusedAsync(host, (await RequestAsync("base")) with { Build = build });
        Assert.Equal(AppSessionReason.Invalid, other.Reason);
        var profile = await RefusedAsync(host, (await RequestAsync(scenario: Approved(resources: ["something-else"]))) with { Build = build });
        Assert.Equal(AppSessionReason.Invalid, profile.Reason);

        // A session that builds for itself, from the same commit with the same profile: what went into its build is the same, said without any path. Whether what came out is the same is not promised.
        var own = await PrepareAsync(host, await RequestAsync());
        await own.BuildAsync();
        var separate = own.Collect();
        Assert.True(separate.Stage == AppSessionStage.Built, separate.Why + separate.BuildOutput);
        Assert.Equal(build.Report.Build!.Inputs, separate.Build!.Inputs);
        Assert.False(separate.Build.Shared);
        said.WriteLine($"one commit, built in two folders: {build.Digest} and {separate.Observed.Build}");
        await own.StopAsync();

        // The one build changed after a go held it against what was built and before that go started anything: nothing is started, it is said as the one build having changed
        // (not as this go's own target), and the build says which go found it so.
        var between = await PrepareAsync(host, (await RequestAsync()) with { Build = build });
        await between.BuildAsync();
        Assert.Equal((AppSessionStage.Built, AppSessionOutcome.Ok, (string?)null), (between.Stage, between.Outcome, build.Changed));
        File.AppendAllText(Path.Combine(build.Report.Root, "copy", "src", "Booking.Service", "bin", "Debug", "net10.0", "Booking.Service.runtimeconfig.json"), "\n");
        await between.StartAsync();
        await between.StopAsync();
        var found = between.Collect();
        Say(found);
        Assert.Equal((AppSessionOutcome.UnprovenTarget, AppSessionReason.SharedBuildChanged), (found.Outcome, found.Reason));
        Assert.Null(found.Launch);
        Assert.Contains(found.InvocationId, build.Changed);
        // And no later go is started from it: said as the build being no good any more, with the go that found it, so that whoever asked builds again and doesn't try the same build once more.
        var changed = await RunAsync(host, (await RequestAsync()) with { Build = build }, Nothing);
        Say(changed);
        Assert.Equal((AppSessionOutcome.Unavailable, AppSessionReason.SharedBuildChanged), (changed.Outcome, changed.Reason));
        Assert.Contains(found.InvocationId, changed.Why);
        Assert.Null(changed.Launch);

        await build.DisposeAsync();
        Assert.False(Directory.Exists(build.Report.Root));
    }

    // ---------------------------------------------------------------- starting

    [BookingSampleFact]
    public async Task An_application_that_ends_before_it_is_ready_is_a_startup_failure_with_what_it_wrote()
    {
        await using var decoy = await DecoyAsync();
        var host = Host();
        // A fixture the profile offers and the service has no seed for: it says so and ends with 2.
        var called = false;
        var request = await RequestAsync(scenario: Approved(fixture: "empty"));
        var report = await RunAsync(host, request, (_, _) => { called = true; return Task.CompletedTask; });
        Assert.True(report.Outcome == AppSessionOutcome.StartupFailed, report.Why + report.BuildOutput);
        Assert.Equal((AppSessionReason.EarlyExit, AppCompletion.Unavailable, AppCleanup.Complete, 2), (report.Reason, report.Completion, report.Cleanup, report.ExitCode));
        Assert.Contains("booking-service:", report.Why);
        Assert.Contains("booking-service:", report.Error);
        Assert.False(called);
        Assert.Null(report.Observed.Process);
        Assert.NotNull(report.Observed.Build);   // what was built is known; that it ran is not
        // The host's own word about the go it started: the application never became ready.
        StartedAs(host, report, request, AppHostTrouble.NotReady);
        NothingLeft(host, report);
        await AnswersAsync(decoy);
    }

    [BookingSampleFact]
    public async Task An_application_that_never_says_who_it_is_is_stopped_when_its_time_is_up_and_a_build_that_prints_much_is_kept_bounded()
    {
        var host = Host();
        // The build says everything it does, and a few hundred characters of it are kept. The application is asked who it is where it has nothing to say (a 404, for as long as it is asked).
        var scenario = Approved(p => { var a = p["build"]!["arguments"]!.AsArray(); a[a.IndexOf(a.First(x => x!.GetValue<string>() == "-v:q"))] = "-v:n"; });
        var request = (await RequestAsync(scenario: scenario, limits: Limits with { Startup = TimeSpan.FromSeconds(4), KeepHead = 200, KeepTail = 300 })) with { ReadinessPath = "/nobody-answers-here" };
        var report = await RunAsync(host, request, Nothing);
        said.WriteLine(report.BuildOutput);
        Assert.True(report.Outcome == AppSessionOutcome.StartupFailed, report.Why + report.BuildOutput);
        Assert.Equal((AppSessionReason.StartupTimeout, AppCleanup.Complete), (report.Reason, report.Cleanup));
        Assert.Contains("404", report.Why);
        Assert.True(report.BuildOutputDropped > 0, "The build printed less than was kept.");
        Assert.True(report.BuildOutput.Length < 2 * (200 + 300) + 200, report.BuildOutput.Length.ToString());
        Assert.Equal(0, report.Build!.ExitCode);   // kept short, and not held up
        StartedAs(host, report, request, AppHostTrouble.NotReady);
        NothingLeft(host, report);
    }

    [BookingSampleFact]
    public async Task A_port_something_else_listens_on_is_never_taken_for_the_application()
    {
        await using var decoy = await DecoyAsync();
        var called = false;
        Task Driver(AppBound bound, CancellationToken ct) { called = true; return Task.CompletedTask; }

        // Asked for by number and looked at first: nothing is started.
        var host = Host();
        var report = await RunAsync(host, (await RequestAsync()) with { Port = decoy.Port }, Driver);
        Assert.True(report.Outcome == AppSessionOutcome.Unavailable, report.Why + report.BuildOutput);
        Assert.Equal((AppSessionReason.PortTaken, AppCompletion.Unavailable), (report.Reason, report.Completion));
        Assert.Null(report.Launch);
        if (OperatingSystem.IsWindows()) Assert.Contains($"process {decoy.ProcessId}", report.Why);
        NothingLeft(host, report);

        // Not looked at first, as when it is taken in the moment between: the application finds it taken and ends, and what listens there is said not to be it.
        host = new AppSessions(Sessions, HostData) { PortCheck = false };
        report = await RunAsync(host, (await RequestAsync()) with { Port = decoy.Port }, Driver);
        Assert.True(report.Outcome == AppSessionOutcome.StartupFailed, report.Why + report.BuildOutput);
        Assert.Equal(3, report.ExitCode);
        // Where the system lists listeners with their processes it is said to be another's; where it doesn't, the application's own ending is all there is.
        Assert.Contains(report.Reason, OperatingSystem.IsWindows() || OperatingSystem.IsLinux() ? new[] { AppSessionReason.WrongListener } : [AppSessionReason.WrongListener, AppSessionReason.EarlyExit]);
        Assert.Contains("address already in use", report.Why);   // all it wrote was read before this was said
        Assert.Null(report.Observed.Process);
        NothingLeft(host, report);

        Assert.False(called);
        await AnswersAsync(decoy);   // and it still listens there, untouched
        Assert.False(AppSessionNative.Free(decoy.Port));
    }

    [BookingSampleFact]
    public async Task An_earlier_build_that_answers_on_another_port_is_an_unproven_target_and_never_a_pass()
    {
        // The starting commit's service, left running: it answers 200 to anyone who asks.
        await using var stale = await DecoyAsync();
        var called = false;
        // What the new application wrote of where it listens is read as naming the earlier one's port: a driver sent there would be judging the old build.
        var host = new AppSessions(Sessions, HostData) { Reported = mine => mine with { Url = $"http://127.0.0.1:{stale.Port}", Port = stale.Port } };
        var report = await RunAsync(host, await RequestAsync(), (_, _) => { called = true; return Task.CompletedTask; });
        Assert.True(report.Outcome == AppSessionOutcome.UnprovenTarget, report.Why + report.BuildOutput + report.Error);
        Assert.Equal((AppSessionReason.ChallengeFailed, AppCompletion.Unreliable, AppCleanup.Complete), (report.Reason, report.Completion, report.Cleanup));
        Assert.False(called);
        Assert.True(report.Observed.Process == null && report.Go == null);
        Assert.False(report.Readiness!.Echoed);
        Assert.Contains(stale.Instance, report.Why);   // what it said instead: the other one's own id
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) Assert.Equal(AppListener.Foreign, report.Readiness.Listener);
        if (OperatingSystem.IsWindows()) Assert.Equal([stale.ProcessId], report.Readiness.ListenerProcesses);
        NothingLeft(host, report);
        await AnswersAsync(stale);

        // Said to be another process than the one started, and one the session didn't start: the same, before anything is asked of it.
        host = new AppSessions(Sessions, HostData) { Reported = mine => mine with { Pid = stale.ProcessId } };
        report = await RunAsync(host, await RequestAsync(), (_, _) => { called = true; return Task.CompletedTask; });
        Assert.Equal((AppSessionOutcome.UnprovenTarget, AppSessionReason.ProcessChanged), (report.Outcome, report.Reason));
        Assert.False(called);
        NothingLeft(host, report);
        await AnswersAsync(stale);
    }

    [BookingSampleFact]
    public async Task What_listens_has_to_be_the_sessions_own_process_even_when_it_says_the_gos_id_back()
    {
        var called = false;
        Task Driver(AppBound bound, CancellationToken ct) { called = true; return Task.CompletedTask; }

        // Something that is not the application knows the go's id and the application's process number, and says both back: everything the application itself could say.
        var (go, pid) = ("", 0);
        await using (var knowing = new Stranger(() => Stranger.Json($$"""{"status":"ok","instance":"{{go}}","pid":{{pid}}}""")))
        {
            var host = new AppSessions(Sessions, HostData) { Reported = mine => { (go, pid) = (mine.Instance, mine.Pid); return mine with { Url = $"http://127.0.0.1:{knowing.Port}", Port = knowing.Port }; } };
            var report = await RunAsync(host, await RequestAsync(), Driver);
            Assert.True(knowing.Asked > 0);
            Assert.True(report.Outcome == AppSessionOutcome.UnprovenTarget, report.Outcome + ": " + report.Why + report.BuildOutput + report.Error);
            Assert.Equal((AppSessionReason.WrongListener, true), (report.Reason, report.Readiness!.Echoed));
            if (OperatingSystem.IsWindows()) Assert.Equal(AppListener.Foreign, report.Readiness.Listener);
            if (OperatingSystem.IsWindows()) Assert.Equal([Environment.ProcessId], report.Readiness.ListenerProcesses);
            Assert.True(report.Observed.Process == null && report.Go == null);
            NothingLeft(host, report);

            // The same answer where this computer won't say who listens: not taken for the session's own, and said as not known.
            host = new AppSessions(Sessions, HostData)
            {
                Reported = mine => { (go, pid) = (mine.Instance, mine.Pid); return mine with { Url = $"http://127.0.0.1:{knowing.Port}", Port = knowing.Port }; },
                Listeners = (_, _) => new AppListenerSeen(AppListener.Unknown, [], "The test says the system gave no list."),
            };
            report = await RunAsync(host, await RequestAsync(), Driver);
            Assert.Equal((AppSessionOutcome.Inconclusive, AppSessionReason.ListenerUnknown, AppCompletion.Unreliable), (report.Outcome, report.Reason, report.Completion));
            Assert.Contains("The test says the system gave no list.", report.Why);
            Assert.Null(report.Observed.Process);
            NothingLeft(host, report);
        }

        // Something else that answers with a redirect is something else: said as that at once, and nothing is followed.
        await using (var redirecting = new Stranger(() => Stranger.Redirect))
        {
            var host = new AppSessions(Sessions, HostData) { Reported = mine => mine with { Url = $"http://127.0.0.1:{redirecting.Port}", Port = redirecting.Port } };
            var report = await RunAsync(host, await RequestAsync(), Driver);
            Assert.True(report.Outcome == AppSessionOutcome.UnprovenTarget, report.Outcome + ": " + report.Why + report.BuildOutput + report.Error);
            Assert.Equal(AppSessionReason.WrongListener, report.Reason);
            Assert.Equal(1, redirecting.Asked);
            NothingLeft(host, report);
        }
        // The session's own listener answering with redirects (said to be its own by the test) is asked three times, and never anywhere else.
        await using (var redirecting = new Stranger(() => Stranger.Redirect))
        {
            var host = new AppSessions(Sessions, HostData)
            {
                Reported = mine => mine with { Url = $"http://127.0.0.1:{redirecting.Port}", Port = redirecting.Port },
                Listeners = (_, seen) => seen with { State = AppListener.Owned },
            };
            var report = await RunAsync(host, await RequestAsync(), Driver);
            Assert.Equal((AppSessionOutcome.StartupFailed, AppSessionReason.Redirected), (report.Outcome, report.Reason));
            Assert.Equal(3, redirecting.Asked);
            Assert.Contains("example.invalid", report.Why);
            NothingLeft(host, report, itsPort: false);   // the port is the stranger's, said to be the session's only by this test
        }
        Assert.False(called);
    }

    [BookingSampleFact]
    public async Task What_the_application_wrote_of_where_it_listens_has_to_name_this_go_on_this_computer()
    {
        var called = false;
        async Task<AppSessionReport> WithAsync(Func<AppSessionReported, AppSessionReported> change)
        {
            var host = new AppSessions(Sessions, HostData) { Reported = change };
            var report = await RunAsync(host, await RequestAsync(), (_, _) => { called = true; return Task.CompletedTask; });
            Assert.True(report.Observed.Process == null && report.Go == null);
            NothingLeft(host, report);
            return report;
        }
        // Another go's id in the file: it wasn't written by what was started for this go.
        var report = await WithAsync(mine => mine with { Instance = "go-of-yesterday" });
        Assert.Equal((AppSessionOutcome.UnprovenTarget, AppSessionReason.ChallengeFailed), (report.Outcome, report.Reason));
        // An address that is not this computer's own, or that is reached by a name: a driver is sent nowhere else.
        foreach (var url in new Func<int, string>[] { p => $"http://192.0.2.10:{p}", p => $"http://0.0.0.0:{p}", p => $"http://localhost:{p}", p => $"https://127.0.0.1:{p}", p => $"http://127.0.0.1:{p}/elsewhere", p => $"http://127.0.0.1:{p + 1}" })
        {
            report = await WithAsync(mine => mine with { Url = url(mine.Port) });
            Assert.Equal((url(0), AppSessionOutcome.StartupFailed, AppSessionReason.NotLoopback), (url(0), report.Outcome, report.Reason));
        }
        Assert.False(called);
    }

    [BookingSampleFact]
    public async Task An_application_said_by_a_hook_to_work_in_another_folder_is_unproven()
    {
        // Where a process works is seen on Linux only; here the test says it, as Linux would. (On Windows it is not seen at all, which the report says.)
        var called = false;
        var host = new AppSessions(Sessions, HostData) { WorkingFolderOf = _ => sample.Repo };
        var report = await RunAsync(host, await RequestAsync(), (_, _) => { called = true; return Task.CompletedTask; });
        Assert.Equal((AppSessionOutcome.UnprovenTarget, AppSessionReason.WrongWorkingFolder), (report.Outcome, report.Reason));
        Assert.Contains(sample.Repo, report.Why);
        Assert.False(called);
        Assert.Null(report.Observed.Process);
        NothingLeft(host, report);
    }

    // ---------------------------------------------------------------- side by side, and stopping

    [BookingSampleFact]
    public async Task Two_sessions_run_side_by_side_each_with_its_own_port_store_and_process()
    {
        await using var decoy = await DecoyAsync();
        var host = Host();
        using var here = new CountdownEvent(2);
        async Task<(AppSessionReport Report, int Count, int Status)> GoAsync(string variant)
        {
            var (count, status) = (-1, 0);
            var report = await RunAsync(host, await RequestAsync(variant, limits: Limits with { Interaction = TimeSpan.FromSeconds(240) }), async (bound, ct) =>
            {
                using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
                using var reply = await http.PostAsync(AppSpecs.Ok(AppPaths.Target(bound.Origin!, "/bookings")), new StringContent("""{"start":"2030-01-15T10:00:00Z","end":"2030-01-15T11:00:00Z"}""", Encoding.UTF8, "application/json"), ct);
                status = (int)reply.StatusCode;
                // Both are up at the same time: each says it is here and waits for the other to have said so.
                here.Signal();
                Assert.True(await Task.Run(() => here.Wait(TimeSpan.FromSeconds(200), ct), ct), "The other session's application was never up beside this one.");
                count = await CountAsync(http, bound.Origin!);
            });
            return (report, count, status);
        }
        var both = await Task.WhenAll(GoAsync("correction"), GoAsync("base"));
        var (fixedOne, startingOne) = (both[0], both[1]);
        Assert.True(fixedOne.Report.Outcome == AppSessionOutcome.Ok, fixedOne.Report.Why + fixedOne.Report.BuildOutput);
        Assert.True(startingOne.Report.Outcome == AppSessionOutcome.Ok, startingOne.Report.Why + startingOne.Report.BuildOutput);
        // Each drove its own build: the corrected one refused the booking, the starting one took it. Neither saw the other's store.
        Assert.Equal((409, 1, 201, 2), (fixedOne.Status, fixedOne.Count, startingOne.Status, startingOne.Count));
        Assert.NotEqual(fixedOne.Report.Readiness!.Port, startingOne.Report.Readiness!.Port);
        Assert.NotEqual(fixedOne.Report.Launch!.ProcessId, startingOne.Report.Launch!.ProcessId);
        Assert.NotEqual(fixedOne.Report.Root, startingOne.Report.Root);
        Assert.NotEqual(fixedOne.Report.Observed.Build, startingOne.Report.Observed.Build);
        Assert.NotEqual(fixedOne.Report.Build!.Inputs, startingOne.Report.Build!.Inputs);
        Assert.NotEqual(fixedOne.Report.Observed.Process, startingOne.Report.Observed.Process);
        // The times were kept apart.
        Assert.All(new[] { "prepareMs", "buildMs", "startMs", "startupMs", "interactionMs", "cleanupMs" }, t => Assert.True(fixedOne.Report.Timings.ContainsKey(t), t));
        NothingLeft(host, fixedOne.Report);
        NothingLeft(host, startingOne.Report);
        await AnswersAsync(decoy);
    }

    [BookingSampleFact]
    public async Task Sessions_that_need_the_same_thing_to_themselves_take_turns_and_take_it_once()
    {
        var name = "Booking-Desk-" + Guid.NewGuid().ToString("N")[..8];
        var waiting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = Host();
        host.Waiting = waited => waiting.TrySetResult(waited);
        // Two things, named in the person's spelling: held as they are compared, in one order.
        var first = await PrepareAsync(host, await RequestAsync(scenario: Approved(resources: [name, "a-" + name])));
        Assert.Equal(["a-" + name.ToLowerInvariant(), name.ToLowerInvariant()], first.Collect().Leased);
        var needsIt = Approved(resources: [name]);
        var second = PrepareAsync(host, await RequestAsync(scenario: needsIt));
        // It said what it waits for, and it is waiting: told by the session itself, not guessed from how long it has been.
        Assert.Equal(name.ToLowerInvariant(), await waiting.Task.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.False(second.IsCompleted);
        // What the asker holds already isn't taken again, which would wait for itself.
        var nested = await PrepareAsync(host, (await RequestAsync(scenario: needsIt)) with { Held = [name.ToUpperInvariant()] });
        Assert.Equal((AppSessionStage.Prepared, 0), (nested.Stage, nested.Collect().Leased.Count));
        await nested.StopAsync();

        await first.StopAsync();
        var then = await second.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(AppSessionStage.Prepared, then.Stage);
        await then.StopAsync();
        foreach (var session in new[] { first, then, nested })
        {
            var report = session.Collect();
            Assert.Equal((AppSessionOutcome.Interrupted, AppCleanup.Complete), (report.Outcome, report.Cleanup));
            NothingLeft(host, report);
        }

        // A wait for something that is never given back ends when the time for preparing is up, and holds nothing.
        var holder = await PrepareAsync(host, await RequestAsync(scenario: needsIt));
        // The prepare budget includes Git and profile validation. Start the test's 500 ms clock
        // only once CheckLeases has actually encountered the held resource.
        var limit = TimeSpan.FromMilliseconds(500);
        var blocked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action? startTimer = null;
        var contender = new AppSessions(Sessions, HostData, null, GitOptions())
        {
            AboveTop = temp.Path,
            Waiting = key => blocked.SetResult(key),
            SchedulePreparationTimeout = (source, delay) =>
            {
                Assert.Equal(limit, delay);
                startTimer = () => source.CancelAfter(delay);
            },
        };
        var lateRequest = await RequestAsync(scenario: needsIt, limits: Limits with { Prepare = limit });
        using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var pending = PrepareAsync(contender, lateRequest);
        Assert.Equal(name.ToLowerInvariant(), await blocked.Task.WaitAsync(watchdog.Token));
        Assert.False(pending.IsCompleted);
        Assert.NotNull(startTimer);
        startTimer();
        var late = await pending.WaitAsync(watchdog.Token);
        Assert.Equal((AppSessionOutcome.Unavailable, AppSessionReason.LeaseTimeout), (late.Collect().Outcome, late.Collect().Reason));
        await late.StopAsync();
        await holder.StopAsync();
        var free = await PrepareAsync(host, await RequestAsync(scenario: needsIt));   // and it didn't keep a place in the line
        Assert.Equal(AppSessionStage.Prepared, free.Stage);
        await free.StopAsync();
    }

    [BookingSampleFact]
    public async Task A_session_that_cant_be_put_away_sets_aside_what_it_used_before_anyone_else_is_given_it()
    {
        var (name, held) = ("booking-desk-" + Guid.NewGuid().ToString("N")[..8], "booking-till-" + Guid.NewGuid().ToString("N")[..8]);
        var waiting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Its folder can't be removed: on Windows because a file in it is held open (as a process left behind would hold it), elsewhere because the test says so.
        var host = new AppSessions(Sessions, HostData) { Removing = OperatingSystem.IsWindows() ? null : _ => false };
        host.Waiting = waited => waiting.TrySetResult(waited);
        var scenario = Approved(resources: [name, held]);
        var session = await PrepareAsync(host, (await RequestAsync(scenario: scenario, limits: Limits with { Cleanup = TimeSpan.FromSeconds(2) })) with { Held = [held] });
        Assert.Equal([name], session.Collect().Leased);
        var root = session.Folders!.Root;
        var open = OperatingSystem.IsWindows() ? new FileStream(Path.Combine(session.Folders.Store, "held-open.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None) : null;
        try
        {
            // Someone else is already waiting for what it holds.
            var next = PrepareAsync(host, await RequestAsync(scenario: Approved(resources: [name])));
            await waiting.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var watch = Stopwatch.StartNew();
            await session.StopAsync();
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2) + TimeSpan.FromSeconds(3), $"Putting it away took {watch.Elapsed.TotalSeconds:N1} s against a limit of 2 s.");
            var report = session.Collect();
            Say(report);
            Assert.Equal((AppCleanup.Uncertain, AppSessionStage.Stopped), (report.Cleanup, report.Stage));
            // What it held, what its asker held for it, itself, and the scenario it ran (so that no later go of it is started, whatever that go names): all set aside, in the host's own folder.
            Assert.Equal(new[] { held, name, "session:" + report.SessionId, "scenario:" + scenario.Pinned.Spec.Id }.Order(StringComparer.Ordinal), report.Quarantined.Order(StringComparer.Ordinal));
            Assert.Equal(report.Quarantined.Order(StringComparer.Ordinal), host.Store.Quarantined().Select(q => q.Resource).Order(StringComparer.Ordinal));
            Assert.False(Directory.EnumerateFiles(host.Store.Folder, "*.json", SearchOption.AllDirectories).Any(f => !OriginPaths.Inside(f, root)), "Something recovery goes by is kept where applications work.");
            Assert.Contains(host.Store.Records(), r => r.SessionId == report.SessionId);   // and its record stays, for the person and the next start
            // The one who waited is given the lease only now, and finds it set aside: nothing is started on it.
            var after = await next.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.Quarantined), (after.Collect().Outcome, after.Collect().Reason));
            await after.StopAsync();
            // Until a person says it may be used again.
            Assert.True(host.Store.Release(name) && host.Store.Release("scenario:" + scenario.Pinned.Spec.Id));
            var allowed = await PrepareAsync(host, await RequestAsync(scenario: Approved(resources: [name])));
            Assert.Equal(AppSessionStage.Prepared, allowed.Stage);
            await allowed.StopAsync();
        }
        finally
        {
            open?.Dispose();
            FileSystemFixtures.DeleteTree(root);
        }
    }

    [BookingSampleFact]
    public async Task Stopping_while_the_application_starts_leaves_nothing_running()
    {
        await using var decoy = await DecoyAsync();
        var host = Host();
        var session = await PrepareAsync(host, await RequestAsync());
        await session.BuildAsync();
        await session.StartAsync();
        var launch = session.Collect().Launch!;
        Assert.True(Running(launch.ProcessId, launch.StartedAt));
        // Asked to stop from elsewhere while it waits for the application: the wait ends, and so does the process.
        var waiting = session.WaitReadyAsync();
        var stopping = session.StopAsync();
        await Task.WhenAll(waiting, stopping).WaitAsync(TimeSpan.FromSeconds(40));
        var report = session.Collect();
        Assert.Equal((AppSessionOutcome.Interrupted, AppCompletion.Interrupted, AppCleanup.Complete), (report.Outcome, report.Completion, report.Cleanup));
        Assert.Contains(report.Reason, new[] { AppSessionReason.Stopped, AppSessionReason.Cancelled });
        Assert.Null(report.Observed.Process);
        NothingLeft(host, report);
        // Nothing asked of it afterwards does anything, and stopping again is nothing.
        await session.WaitReadyAsync();
        await session.DriveAsync((_, _) => throw new InvalidOperationException("driven after it was stopped"));
        await session.StopAsync();
        Assert.Equal(report.Outcome, session.Collect().Outcome);

        // Cancelled by whoever asked, while it starts: the same.
        using var cancel = new CancellationTokenSource();
        session = await PrepareAsync(host, await RequestAsync());
        await session.BuildAsync(cancel.Token);
        await session.StartAsync(cancel.Token);
        cancel.Cancel();
        await session.WaitReadyAsync(cancel.Token);
        Assert.Equal((AppSessionOutcome.Interrupted, AppSessionReason.Cancelled), (session.Collect().Outcome, session.Collect().Reason));
        await session.DisposeAsync();
        NothingLeft(host, session.Collect());
        await AnswersAsync(decoy);
    }

    [BookingSampleFact]
    public async Task A_stop_that_comes_while_a_process_is_being_started_ends_that_process_too()
    {
        // The stop is asked for at the one moment a process exists and the session has not yet kept it: by the build's, and by the application's.
        foreach (var at in new[] { AppSessionRole.Builder, AppSessionRole.Application })
        {
            Task<AppSession>? stop = null;
            var (inside, early) = (false, false);
            var (pid, startedAt) = (0, DateTime.MinValue);
            var host = new AppSessions(Sessions, HostData)
            {
                StopTurn = _ => early |= inside,
                Created = (session, role, created) =>
                {
                    if (role != at) return;
                    (pid, startedAt) = (created, AppProcessIdentity.Of(created)?.StartedAt ?? DateTime.MinValue);
                    // The stop is asked for here, by this very thread, while the start has its turn: it runs as far as it can without waiting. One that waits for the
                    // start comes back unfinished from where it waits, and has its turn only after this has returned; one that doesn't wait has its turn now, and says so.
                    inside = true;
                    stop = session.StopAsync();
                    early |= stop.IsCompleted;
                    inside = false;
                },
            };
            var limits = Limits with { Cleanup = TimeSpan.FromSeconds(6) };
            var session = await PrepareAsync(host, await RequestAsync(limits: limits));
            try
            {
                await session.BuildAsync();
                await session.StartAsync();
                Assert.NotNull(stop);
                await stop!.WaitAsync(Within(limits.Cleanup));   // what it waits for is being put away, which has its limit
                Assert.False(early, "The stop had its turn while the process was still being started.");
                Assert.True(pid > 0);
                Assert.False(Running(pid, startedAt), $"The {at}'s process {pid}, created as the stop came, is still running.");
                var report = session.Collect();
                Assert.Equal((AppSessionOutcome.Interrupted, AppCleanup.Complete), (report.Outcome, report.Cleanup));
                NothingLeft(host, report);
            }
            finally
            {
                if (pid > 0 && Running(pid, startedAt)) EndOwn(pid, startedAt);
            }
        }

        // And a stop in the middle of a build that is running: the build is ended, and the session says it was interrupted.
        var building = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var plain = new AppSessions(Sessions, HostData) { Created = (_, role, created) => { if (role == AppSessionRole.Builder) building.TrySetResult(created); } };
        var built = await PrepareAsync(plain, await RequestAsync());
        var build = built.BuildAsync();
        var builder = await building.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var began = AppProcessIdentity.Of(builder)?.StartedAt ?? DateTime.MinValue;
        await built.StopAsync();
        await build.WaitAsync(TimeSpan.FromSeconds(40));
        Assert.False(Running(builder, began));
        Assert.Equal((AppSessionOutcome.Interrupted, AppCleanup.Complete), (built.Collect().Outcome, built.Collect().Cleanup));
        NothingLeft(plain, built.Collect());
    }

    [BookingSampleFact]
    public async Task An_application_that_ends_under_its_driver_and_a_driver_out_of_time_are_each_said_as_that()
    {
        // Which process the application is, the test learns from the host as it is made. A driver of a service is not told; one that goes looking can still find it, as this one does.
        var (pid, startedAt) = (0, DateTime.MinValue);
        var host = new AppSessions(Sessions, HostData, null, GitOptions()) { Created = (_, role, created) => { if (role == AppSessionRole.Application) (pid, startedAt) = (created, AppProcessIdentity.Of(created)?.StartedAt ?? DateTime.MinValue); } };
        // The driver ends the application's process and goes on waiting; and one that ends it and returns at once, as if all were well.
        foreach (var waits in new[] { true, false })
        {
            var request = await RequestAsync();
            var report = await RunAsync(host, request, async (bound, ct) =>
            {
                Assert.True(bound.ProcessId == null && !bound.Owns(pid) && !bound.Owns(Environment.ProcessId));
                EndOwn(pid, startedAt);
                if (waits) await Task.Delay(TimeSpan.FromSeconds(60), ct);
            });
            Assert.True(report.Outcome == AppSessionOutcome.Incomplete, report.Why + report.BuildOutput);
            Assert.Equal((AppSessionReason.ExitedDuringExercise, AppCompletion.Incomplete, AppCleanup.Complete), (report.Reason, report.Completion, report.Cleanup));
            // The host's own word about the go: the application ended while its driver was running, or was found ended when the driver had. That is not said as the
            // application having ended by itself: the driver runs as the person, and could have ended it, as this one did.
            StartedAs(host, report, request, AppHostTrouble.EndedUnderDriver);
            // It was the one application before the driver began, and was not looked at again after: so it is not vouched for.
            Assert.True(report.Observed.Process == null && report.Go == null);
            NothingLeft(host, report);
        }

        // An application that ended when it was ready and before any driver was started: the driver is never run, and the host says the application ended.
        {
            var request = await RequestAsync();
            var session = await PrepareAsync(host, request);
            await session.BuildAsync();
            await session.StartAsync();
            await session.WaitReadyAsync();
            Assert.True(session.Stage == AppSessionStage.Ready, session.Collect().Why + session.Collect().BuildOutput);
            EndOwn(pid, startedAt);
            for (var i = 0; i < 300 && Running(pid, startedAt); i++) await Task.Delay(50);
            var ran = false;
            await session.DriveAsync((_, _) => { ran = true; return Task.CompletedTask; });
            await session.StopAsync();
            var report = session.Collect();
            Assert.False(ran);
            Assert.Equal((AppSessionOutcome.Incomplete, AppSessionReason.ExitedDuringExercise), (report.Outcome, report.Reason));
            StartedAs(host, report, request, AppHostTrouble.Ended);
            NothingLeft(host, report);
        }

        {
            var request = await RequestAsync(limits: Limits with { Interaction = TimeSpan.FromMilliseconds(300) });
            var report = await RunAsync(host, request, (_, ct) => Task.Delay(TimeSpan.FromSeconds(60), ct));
            Assert.Equal((AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout, AppCleanup.Complete), (report.Outcome, report.Reason, report.Cleanup));
            Assert.True(report.Observed.Process == null && report.Go == null);
            NothingLeft(host, report);
            // A driver out of time with the application still answering who it is: a go the host started and did not see end whole, with nothing it saw of the application to name.
            StartedAs(host, report, request, AppSession.OtherTrouble);
        }

        // A driver out of time, and the application, asked who it is then and twice more over the next seconds, never answers: the host says that of it.
        // One that did not answer the first time and answers the next was slow for a moment, and nothing is said of it.
        foreach (var answersAgain in new[] { false, true })
        {
            var (silent, asked) = (false, 0);
            var deaf = new AppSessions(Sessions, HostData, null, GitOptions()) { Challenged = answer => silent && (Interlocked.Increment(ref asked) == 1 || !answersAgain) ? "notYet" : answer };
            var request = await RequestAsync(limits: Limits with { Interaction = TimeSpan.FromMilliseconds(300) });
            var report = await RunAsync(deaf, request, (_, ct) => { silent = true; return Task.Delay(TimeSpan.FromSeconds(60), ct); });
            Assert.Equal((AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout, AppCleanup.Complete), (report.Outcome, report.Reason, report.Cleanup));
            StartedAs(deaf, report, request, answersAgain ? AppSession.OtherTrouble : AppHostTrouble.Unresponsive);
            Assert.Equal(answersAgain ? 2 : 3, asked);
            NothingLeft(deaf, report);
        }
    }

    [BookingSampleFact]
    public async Task A_limit_that_has_passed_counts_whatever_ended_just_as_it_did()
    {
        // The session's own clock says the limit has passed, and what was waited for ends well in that very moment, before any timer has said anything: the limit counts.
        AppSessions Late(string limit) => new(Sessions, HostData) { Clock = (what, really) => what == limit ? TimeSpan.FromHours(30) : really };

        // A driver that returns as if all were well.
        var host = Late("interaction");
        var report = await RunAsync(host, await RequestAsync(), Nothing);
        Assert.Equal((AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout, AppCompletion.Interrupted, AppCleanup.Complete), (report.Outcome, report.Reason, report.Completion, report.Cleanup));
        Assert.True(report.Observed.Process == null && report.Go == null);
        Assert.False(host.Vouches(report.Go));
        NothingLeft(host, report);
        // One that returns well the moment it is told its time is up, and one that ends as cancelled then: each an overrun, every time.
        foreach (var driver in new Func<AppBound, CancellationToken, Task>[] { (_, ct) => { ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(30)); return Task.CompletedTask; }, (_, ct) => Task.Delay(TimeSpan.FromSeconds(30), ct) })
            for (var i = 0; i < 3; i++)
            {
                host = Host();
                report = await RunAsync(host, await RequestAsync(limits: Limits with { Interaction = TimeSpan.FromMilliseconds(200) }), driver);
                Assert.Equal((AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout), (report.Outcome, report.Reason));
                Assert.True(report.Go == null && !host.Vouches(report.Go));
                NothingLeft(host, report);
            }

        // A build that ends well as its time is up was not built in time.
        host = Late("build");
        report = await RunAsync(host, await RequestAsync(), Nothing);
        Assert.Equal((AppSessionOutcome.BuildFailed, AppSessionReason.BuildTimeout), (report.Outcome, report.Reason));
        Assert.Null(report.Launch);
        Assert.Null(host.Started(report));   // a build that failed started no application: no go of the host's
        NothingLeft(host, report);
        // An application that says who it is as its time is up was not ready in time.
        host = Late("startup");
        var called = false;
        report = await RunAsync(host, await RequestAsync(), (_, _) => { called = true; return Task.CompletedTask; });
        Assert.Equal((AppSessionOutcome.StartupFailed, AppSessionReason.StartupTimeout), (report.Outcome, report.Reason));
        Assert.False(called);
        NothingLeft(host, report);
        // A session that is prepared as its time is up was not prepared in time, and holds nothing.
        host = Late("prepare");
        report = await RunAsync(host, await RequestAsync(), Nothing);
        Assert.Equal((AppSessionOutcome.Unavailable, AppSessionReason.PrepareTimeout), (report.Outcome, report.Reason));
        Assert.Null(report.Build);
        NothingLeft(host, report);
    }

    [BookingSampleFact]
    public async Task A_driver_that_does_not_stop_when_told_is_left_behind_and_everything_else_is_put_away()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (pid, startedAt, port) = (0, DateTime.MinValue, 0);
        // Which process the application is, the test learns from the host as it is made: a driver of a service is not told.
        var host = new AppSessions(Sessions, HostData, null, GitOptions()) { Created = (_, role, created) => { if (role == AppSessionRole.Application) (pid, startedAt) = (created, AppProcessIdentity.Of(created)?.StartedAt ?? DateTime.MinValue); } };
        var name = "booking-desk-" + Guid.NewGuid().ToString("N")[..8];
        var scenario = Approved(resources: [name]);
        // The driver is told to stop (its time is up) and takes no notice.
        var limits = Limits with { Interaction = TimeSpan.FromMilliseconds(300), Cleanup = TimeSpan.FromSeconds(4), Prepare = TimeSpan.FromSeconds(120) };
        // Everything the go may take: each part has its limit, and the driver that takes no notice is waited for only so long.
        var whole = Within(limits.Preparing, limits.Build, limits.Startup, limits.Interaction, limits.DriverStop, limits.Cleanup);
        var running = RunAsync(host, await RequestAsync(scenario: scenario, limits: limits), async (bound, _) =>
        {
            port = bound.Origin!.Port;
            await release.Task;
            throw new InvalidOperationException("thrown long after anyone was waiting");
        });
        try
        {
            var report = await running.WaitAsync(whole);
            Say(report);
            Assert.Equal((AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout, AppCompletion.Interrupted), (report.Outcome, report.Reason, report.Completion));
            Assert.Contains("did not stop", report.Why);
            // The application and its folder are put away all the same; what the driver may still hold is not known, so the session and what it used are set aside.
            Assert.False(Running(pid, startedAt));
            Assert.False(Directory.Exists(report.Root));
            Assert.Equal(AppCleanup.Uncertain, report.Cleanup);
            // With them the scenario, so that no later go of it is started beside a driver that may still be at work, and the port that driver was given.
            Assert.Equal(new[] { name, "session:" + report.SessionId, "scenario:" + scenario.Pinned.Spec.Id, "port:" + port }.Order(StringComparer.Ordinal), report.Quarantined.Order(StringComparer.Ordinal));
            Assert.True(report.Observed.Process == null && report.Go == null);
        }
        finally
        {
            release.TrySetResult();   // and what it throws afterwards is nobody's to catch, and brings nothing down
            if (pid > 0 && Running(pid, startedAt)) EndOwn(pid, startedAt);
            try { await running.WaitAsync(whole); } catch (TimeoutException) { }
        }
    }

    [BookingSampleFact]
    public async Task What_a_driver_has_to_close_is_its_word_or_what_the_host_can_see_for_itself()
    {
        // The driver that is installed says it leaves a browser's own state to close.
        var scenario = Approved(catalog: all => all["drivers"]![0]!["cleanup"] = Texts(AppCleanupDuty.CloseBrowserContext));
        var host = Host();
        // It says it closed it.
        var report = await RunAsync(host, await RequestAsync(scenario: scenario), (bound, _) => { bound.Done(AppCleanupDuty.CloseBrowserContext); return Task.CompletedTask; });
        Assert.True(report.Outcome == AppSessionOutcome.Ok, report.Why + report.BuildOutput + report.Error);
        Assert.Equal(AppCleanup.Complete, report.Cleanup);
        NothingLeft(host, report);

        // It fails before it says anything, having left a file in its folder.
        report = await RunAsync(host, await RequestAsync(scenario: scenario), (bound, _) =>
        {
            File.WriteAllText(Path.Combine(bound.DriverFolder, "profile.lock"), "left");
            throw new InvalidOperationException("failed before it closed anything");
        });
        Say(report);
        Assert.Equal((AppSessionOutcome.Incomplete, AppSessionReason.DriverFailed), (report.Outcome, report.Reason));
        Assert.False(Directory.Exists(report.Root));
        if (OperatingSystem.IsWindows())
        {
            // On Windows a browser that still ran would hold its profile open and its folder could not have been removed: the folder is gone, so the duty is seen done.
            Assert.Equal(AppCleanup.Complete, report.Cleanup);
            Assert.Empty(report.Quarantined);
        }
        else
        {
            // Elsewhere a folder is removed from under a running program, so that shows nothing: only the driver's word would, and it gave none.
            Assert.Equal(AppCleanup.Uncertain, report.Cleanup);
            Assert.Contains("session:" + report.SessionId, report.Quarantined);
        }
    }

    [BookingSampleFact]
    public async Task A_build_that_changes_under_its_driver_is_unproven_and_a_driver_that_fails_says_nothing_of_the_application()
    {
        var host = Host();
        // Something writes into the copy while the application is driven, away from the program itself (a page it would serve, a source file): what answered afterwards can't be said to be that build.
        var report = await RunAsync(host, await RequestAsync(), (bound, _) =>
        {
            var copy = Directory.EnumerateDirectories(host.Store.Folder, "copy", SearchOption.AllDirectories).Single();
            Directory.CreateDirectory(Path.Combine(copy, "src", "Booking.Service", "wwwroot"));
            File.WriteAllText(Path.Combine(copy, "src", "Booking.Service", "wwwroot", "index.html"), "<p>put there while it ran</p>");
            return Task.CompletedTask;
        });
        Assert.True(report.Outcome == AppSessionOutcome.UnprovenTarget, report.Why + report.BuildOutput + report.Error);
        Assert.Equal((AppSessionReason.TargetChanged, AppCompletion.Unreliable, AppCleanup.Complete), (report.Reason, report.Completion, report.Cleanup));
        Assert.True(report.Observed.Process == null && report.Go == null);
        NothingLeft(host, report);

        report = await RunAsync(host, await RequestAsync(), (_, _) => throw new InvalidOperationException("the driver's own fault"));
        Assert.Equal((AppSessionOutcome.Incomplete, AppSessionReason.DriverFailed, AppCompletion.Incomplete, AppCleanup.Complete), (report.Outcome, report.Reason, report.Completion, report.Cleanup));
        Assert.Contains("the driver's own fault", report.Why);
        Assert.True(report.Observed.Process == null && report.Go == null);
        NothingLeft(host, report);
    }

    // ---------------------------------------------------------------- the journal's leave

    private static AppInvocation Reserved(AppSessionRequest request, string reservation) => new(reservation, request.InvocationId, request.RunId!, request.TaskId!, request.AttemptId!, request.Purpose!, request.Commit,
        request.Pinned.Spec.Id, request.Pinned.Spec.Version, request.Pinned.Spec.Digest, null, 1, InvocationState.Reserved, null, null, null);

    private JournalWrite? lease;

    /// <summary>
    /// The lease whoever asks for these goes holds in the tests' journal, taken once through a window of its own on
    /// the same folder (so nothing a test does to its own window, files made to fail included, is in its way).
    /// </summary>
    private JournalWrite Lease() => lease ??= new JournalWrite(Under: new EngineeringJournal(Path.Combine(temp.Path, "data"), "sessions-test")
        .Acquire(JournalLeases.Run("run-1"), "a-test-host", TimeSpan.FromSeconds(EngineeringJournal.MaxLeaseSeconds), LeaseSecret).Lease ?? throw new InvalidOperationException("The test's journal gave no lease."));

    /// <summary>What the test's host holds its lease by: long enough, and of enough different characters, for the journal to take.</summary>
    private const string LeaseSecret = "a-test-host keeps this: 0123456789 ABCDEFGHIJKLMNOP";

    /// <summary>A go for a candidate, under a reservation and the lease of whoever asks. Each reservation is for a go of its own: the journal keeps one for one need.</summary>
    private async Task<AppSessionRequest> CandidateAsync(string reservation, string variant = "correction") =>
        (await RequestAsync(variant)) with { Reservation = reservation, Purpose = CheckPurpose.Candidate, RunId = "run-1", TaskId = "task-1", AttemptId = "attempt-of-" + reservation, Under = Lease() };

    /// <summary>Files that can be made to refuse every write: a journal on a disk that has gone away.</summary>
    private sealed class Refusing : JournalFiles
    {
        public volatile bool Refuse;
        public override void Write(string path, byte[] bytes) { if (Refuse) throw new UnauthorizedAccessException("The test's disk has gone away."); base.Write(path, bytes); }
        public override void Replace(string temp, string path, string? backup) { if (Refuse) throw new UnauthorizedAccessException("The test's disk has gone away."); base.Replace(temp, path, backup); }
    }

    [BookingSampleFact]
    public async Task The_journals_leave_is_for_the_go_it_was_reserved_for_and_what_it_answers_at_the_end_is_said()
    {
        var files = new Refusing();
        var journal = new EngineeringJournal(Path.Combine(temp.Path, "data"), "sessions-test", files: files);
        var host = Host(journal);
        var reserved = await CandidateAsync("reservation-1");
        Assert.True(journal.ReserveInvocation(Reserved(reserved, "reservation-1")).Ok);

        // Another go names that reservation: with another id, another commit, another task, another purpose, another scenario. None is given leave, and the reservation is as it was.
        var other = await CandidateAsync("reservation-1", "base");
        foreach (var request in new[]
        {
            reserved with { InvocationId = NewGo() }, other with { InvocationId = reserved.InvocationId }, reserved with { TaskId = "task-2" }, reserved with { RunId = "run-2" }, reserved with { AttemptId = "attempt-2" },
            reserved with { Purpose = CheckPurpose.Landing }, reserved with { RunId = null }, reserved with { Reservation = "reservation-nobody-made" },
        })
        {
            var refused = await RefusedAsync(host, request);
            Assert.Equal(AppSessionReason.NotReserved, refused.Reason);
            Assert.Equal(InvocationState.Reserved, journal.Read().State.Invocation("reservation-1")!.State);
        }
        var changed = Approved(resources: ["another-scenario"]);
        var swapped = await RefusedAsync(host, reserved with { Pinned = changed.Pinned, Trusted = changed.Trusted, Approved = changed.Approved });
        Assert.Equal((AppSessionReason.NotReserved, InvocationState.Reserved), (swapped.Reason, journal.Read().State.Invocation("reservation-1")!.State));
        // No journal to ask: not started either.
        Assert.Equal(AppSessionReason.NotReserved, (await RefusedAsync(Host(), reserved)).Reason);

        // A go that ends before its driver finished, with the journal there: told, and nothing to report.
        var second = await CandidateAsync("reservation-2");
        Assert.True(journal.ReserveInvocation(Reserved(second, "reservation-2")).Ok);
        var report = await RunAsync(host, second, (_, _) => throw new InvalidOperationException("the driver failed"));
        Assert.Null(report.Journal);
        Assert.Equal(InvocationState.Interrupted, journal.Read().State.Invocation("reservation-2")!.State);
        // A go its driver finished is left for whoever has its evidence to end.
        var third = await CandidateAsync("reservation-3");
        Assert.True(journal.ReserveInvocation(Reserved(third, "reservation-3")).Ok);
        report = await RunAsync(host, third, Nothing);
        Assert.Equal((AppSessionOutcome.Ok, (string?)null), (report.Outcome, report.Journal));
        Assert.Equal(InvocationState.Started, journal.Read().State.Invocation("reservation-3")!.State);
        // And whoever judges it is given whose go it was, under the host's check value: the run, the task, the go at it and what it was for.
        var judged = host.Vouched(report.Go);
        Assert.Equal((CheckPurpose.Candidate, third.RunId, third.TaskId, third.AttemptId, AppCleanup.Complete), (judged?.Purpose, judged?.RunId, judged?.TaskId, judged?.AttemptId, judged?.Cleanup));

        // The go it was reserved for is given leave, once; and when the journal can't be told how it ended, the report says so.
        report = await RunAsync(host, reserved, (_, _) =>
        {
            Assert.Equal(InvocationState.Started, journal.Read().State.Invocation("reservation-1")!.State);
            files.Refuse = true;
            throw new InvalidOperationException("the driver failed");
        });
        files.Refuse = false;
        Say(report);
        Assert.Equal((AppSessionOutcome.Incomplete, AppSessionReason.DriverFailed, "reservation-1", CheckPurpose.Candidate), (report.Outcome, report.Reason, report.Reservation, report.Purpose));
        Assert.NotNull(report.Journal);
        Assert.Contains("reservation-1", report.Journal);
        Assert.Equal(InvocationState.Started, journal.Read().State.Invocation("reservation-1")!.State);   // as the journal has it: nothing here pretends otherwise
        // What the journal itself does after a write it couldn't make is the journal's own to say. What is held to here: what it answers is what it then has, and a go is started under the
        // new reservation only with the journal's leave, which is then what the journal has; without it nothing is built or started.
        var later = await CandidateAsync("reservation-4");
        var answered = journal.ReserveInvocation(Reserved(later, "reservation-4"));
        Assert.Equal(answered.Ok, journal.Read().State.Invocation("reservation-4") != null);
        var last = await RunAsync(host, later, Nothing);
        var kept = journal.Read().State.Invocation("reservation-4")?.State;
        if (last.Outcome == AppSessionOutcome.Ok) Assert.Equal((true, InvocationState.Started), (answered.Ok, kept));
        else
        {
            Assert.Equal((AppSessionReason.NotReserved, (AppSessionLaunch?)null, (AppSessionBuild?)null), (last.Reason, last.Launch, last.Build));
            Assert.NotEqual(InvocationState.Started, kept);
        }
        said.WriteLine($"After the refused write: the go under it came to {last.Outcome}{(last.Reason != null ? "/" + last.Reason : "")}; a new reservation answered {(answered.Ok ? "ok" : answered.Code)}, and the journal {(journal.Read().State.Invocation("reservation-4") == null ? "does not have it" : "has it")}.");
    }

    // ---------------------------------------------------------------- after a restart

    private const string FolderReport = "p321\0\nfcwd\0n/private/var/tmp/host-only/copy\0\n";

    [Theory]
    [InlineData("exit", "exit code 1")]
    [InlineData("denied", "permission denied")]
    [InlineData("empty", "empty")]
    [InlineData("partial", "framing")]
    [InlineData("multiple", "framing")]
    [InlineData("pid", "PID")]
    [InlineData("descriptor", "descriptor")]
    [InlineData("relative", "absolute")]
    [InlineData("escaped", "unsafe")]
    [InlineData("read error", "IOException")]
    public async Task Recovery_explains_unusable_lsof_evidence_without_logging_its_contents(string fault, string reason)
    {
        var output = fault switch
        {
            "empty" => "",
            "partial" => FolderReport[..^2],
            "multiple" => FolderReport + FolderReport,
            "pid" => FolderReport.Replace("p321", "p32"),
            "descriptor" => FolderReport.Replace("fcwd", "ftxt"),
            "relative" => FolderReport.Replace("n/", "n"),
            "escaped" => FolderReport.Replace("copy", @"copy\012"),
            _ => FolderReport
        };
        var read = fault == "read error" ? Task.FromException<string>(new IOException("host-only")) : Task.FromResult(output);
        var errors = fault == "denied" ? "lsof: host-only: Permission denied" : "host-only";
        var result = await AppSessionNative.ReadCwdAsync(321, Task.FromResult(fault is "exit" or "denied" ? 1 : 0),
            read, Task.FromResult(errors), default);
        Assert.Null(result.Path);
        Assert.Contains(reason, result.Problem);
        Assert.DoesNotContain("host-only", result.Problem);
    }

    [Theory]
    [InlineData("process")]
    [InlineData("stdout")]
    [InlineData("stderr")]
    [InlineData("complete")]
    public async Task Recovery_waits_asynchronously_for_exit_and_both_lsof_streams_or_reports_the_missing_one(string delayed)
    {
        using var deadline = new CancellationTokenSource();
        var exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var output = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var errors = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (delayed != "process") exit.SetResult(0);
        if (delayed != "stderr") errors.SetResult("");
        if (delayed is "process" or "stderr") output.SetResult(FolderReport);
        var reading = AppSessionNative.ReadCwdAsync(321, exit.Task, output.Task, errors.Task, deadline.Token);
        Assert.False(reading.IsCompleted);
        if (delayed == "complete") output.SetResult(FolderReport);
        else deadline.Cancel();
        var result = await reading.WaitAsync(TimeSpan.FromSeconds(5));
        if (delayed == "complete")
        {
            Assert.Equal("/private/var/tmp/host-only/copy", result.Path);
            Assert.Null(result.Problem);
        }
        else
        {
            Assert.Null(result.Path);
            Assert.Contains("timed out", result.Problem);
            Assert.Contains(delayed, result.Problem);
        }
    }

    [Fact]
    public void Recovery_requires_one_complete_working_directory_of_the_requested_process()
    {
        const string good = "p321\0\nfcwd\0n/private/var/tmp/session with spaces/copy\0\n";
        var folder = AppSessionNative.ReadWorkingDirectory(321, good);
        Assert.Equal("/private/var/tmp/session with spaces/copy", folder);
        Assert.True(OriginPaths.Inside(folder!, "/var/tmp/session with spaces", windows: false));
        Assert.False(OriginPaths.Inside(folder!, "/var/tmp/session", windows: false));
        Assert.Null(AppSessionNative.ReadWorkingDirectory(32, good));
        Assert.Null(AppSessionNative.ReadWorkingDirectory(321, good.Replace("fcwd", "ftxt")));
        Assert.Null(AppSessionNative.ReadWorkingDirectory(321, good.Replace("n/", "n")));
        Assert.Null(AppSessionNative.ReadWorkingDirectory(321, good.Replace("copy", "copy\nn/other")));
        Assert.Null(AppSessionNative.ReadWorkingDirectory(321, good[..^2]));
        Assert.Null(AppSessionNative.ReadWorkingDirectory(321, good + good));
        Assert.Null(AppSessionNative.ReadWorkingDirectory(321, ""));
    }

    [BookingSampleFact]
    public async Task A_new_supervisor_in_this_same_process_finds_the_go_an_abandoned_session_left_started()
    {
        // One process stands for two here: the first supervisor's session is let go of without being put away (Abandon), which keeps the job's handle open, so on Windows the
        // application outlives it as it never would outlive a LlamaTree that had really ended. A new LlamaTree is not started by this test.
        await using var decoy = await DecoyAsync();
        var data = Path.Combine(temp.Path, "data");
        var journal = new EngineeringJournal(data, "sessions-test");
        var request = await CandidateAsync("reservation-1");
        var reserved = journal.ReserveInvocation(Reserved(request, "reservation-1"));
        Assert.True(reserved.Ok, reserved.Message);

        var before = Host(journal);
        var session = await before.PrepareAsync(Asked(request));
        await session.BuildAsync();
        await session.StartAsync();
        await session.WaitReadyAsync();
        var running = session.Collect();
        Assert.True(running.Stage == AppSessionStage.Ready, running.Why + running.BuildOutput + running.Error);
        Assert.Equal(InvocationState.Started, journal.Read().State.Invocation("reservation-1")!.State);
        var (pid, startedAt, port) = (running.Launch!.ProcessId, running.Launch.StartedAt, running.Readiness!.Port!.Value);
        var abandoned = false;
        try
        {
            session.Abandon();
            abandoned = true;
            Assert.True(Running(pid, startedAt));

            // A go that is started is started once: asked again, by a session of the same reservation, the journal gives no leave and nothing is started.
            var again = await PrepareAsync(Host(journal), request);
            await again.BuildAsync();
            await again.StartAsync();
            Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.NotReserved), (again.Collect().Outcome, again.Collect().Reason));
            Assert.Null(again.Collect().Launch);
            await again.StopAsync();

            // Another supervisor, reading the same journal from disk.
            var after = Host(new EngineeringJournal(data, "sessions-test"));
            var found = await after.RecoverAsync();
            said.WriteLine(string.Join("\n", found.Select(f => $"{f.SessionId}: {f.Action}. {f.Why}")));
            var one = Assert.Single(found);
            Assert.Equal((session.SessionId, request.InvocationId, "reservation-1"), (one.SessionId, one.InvocationId, one.Reservation));
            // The go is over in the journal whatever becomes of the process, and is never started again.
            var kept = after.Journal!.Read().State.Invocation("reservation-1")!;
            Assert.Equal(InvocationState.Interrupted, kept.State);
            Assert.False(string.IsNullOrWhiteSpace(kept.Why));
            Assert.Equal(JournalCode.WrongState, after.Journal.BeginInvocation("reservation-1").Code);
            if (OperatingSystem.IsWindows())
            {
                // On Windows a session's processes end with the LlamaTree that started them, so one still running with that number, start and program is something recovery
                // has no business ending: it is left alone, and the person is told.
                Assert.Equal(AppRecovery.Quarantined, one.Action);
                Assert.True(Running(pid, startedAt));
                Assert.True(Directory.Exists(running.Root));
                Assert.Contains("session:" + session.SessionId, after.Store.Quarantined().Select(q => q.Resource));
            }
            else
            {
                // Elsewhere a group outlives its LlamaTree: this one is shown to be the session's (its leader by number, start and program, working in the session's own copy) and is ended.
                Assert.Equal(AppRecovery.Terminated, one.Action);
                Assert.False(Running(pid, startedAt));
                Assert.True(AppSessionNative.Free(port));
                Assert.False(Directory.Exists(running.Root));
                Assert.Empty(after.Store.Records());
                Assert.Empty(after.Store.Quarantined());
                Assert.Empty(await after.RecoverAsync());   // and nothing more to find
            }
            await AnswersAsync(decoy);
        }
        finally
        {
            // The process this test's own session started: ended here by the session where it still has it, else by the number and the start this test saw.
            if (!abandoned) await session.DisposeAsync();
            else if (Running(pid, startedAt)) EndOwn(pid, startedAt);
        }
    }

    [BookingSampleFact]
    public async Task Nothing_is_ended_or_noted_on_the_word_of_a_record_the_host_did_not_write()
    {
        // A process nobody here may end, running the same program a session's application runs; and a go the journal has as started.
        await using var decoy = await DecoyAsync();
        var theirs = AppProcessIdentity.Of(decoy.ProcessId)!;
        Assert.True(theirs.Executable.Length > 0);
        var journal = new EngineeringJournal(Path.Combine(temp.Path, "data"), "sessions-test");
        var request = await CandidateAsync("reservation-1");
        Assert.True(journal.ReserveInvocation(Reserved(request, "reservation-1")).Ok);
        Assert.True(journal.BeginInvocation("reservation-1", request.Under).Ok);
        var host = Host(journal);
        var gone = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;   // a LlamaTree long gone: this process's number now, started at another moment
        AppSessionRecord Exact(string id, string? root = null, string? reservation = "reservation-1", string? invocation = null) =>
            new(id, invocation ?? request.InvocationId, reservation, root ?? host.Store.RootOf(id), AppSessionRecorded.Running, Environment.ProcessId, gone, decoy.ProcessId, theirs.StartedAt.Ticks, theirs.Executable,
                OperatingSystem.IsWindows() ? AppProcessGroup.Job : AppProcessGroup.ProcessGroup, decoy.Port, [], DateTime.UtcNow);
        void Forge(AppSessionRecord record)
        {
            host.Store.Key();   // the host has made its own folder, for this account alone, as it does when it is first used: what follows is put into it by hand
            Directory.CreateDirectory(Path.GetDirectoryName(host.Store.RecordOf(record.SessionId))!);
            File.WriteAllText(host.Store.RecordOf(record.SessionId), record.ToText());
        }
        async Task UntouchedAsync(string what)
        {
            Assert.True(Running(decoy.ProcessId, theirs.StartedAt), $"{what}: the process it named was ended.");
            await AnswersAsync(decoy);
            Assert.True(InvocationState.Started == journal.Read().State.Invocation("reservation-1")!.State, $"{what}: the go it named was ended in the journal.");
        }

        // Written by something else, with everything right: the number, the very moment it started, its program, a folder where a session's would be, a go that is started.
        Directory.CreateDirectory(Path.Combine(host.Store.RootOf("s-00000000000000aa"), "store"));
        Forge(Exact("s-00000000000000aa"));
        // The same, with its folder said to be somewhere else, as written by something that could not make one here.
        Forge(Exact("s-00000000000000ab", root: Path.Combine(temp.Path, "elsewhere")));
        var found = await host.RecoverAsync();
        said.WriteLine(string.Join("\n", found.Select(f => $"{f.SessionId}: {f.Action}. {f.Why}")));
        await UntouchedAsync("A record the host didn't write");
        Assert.All(found, f => Assert.Equal(AppRecovery.Quarantined, f.Action));
        Assert.True(Directory.Exists(host.Store.RootOf("s-00000000000000aa")));

        // Written by the host itself (or by something that got at the host's own key), and still wrong in one thing each: nothing is done on any of them.
        host = Host(journal);
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(host.Store.RecordOf("s-x"))!, "s-*.json")) File.Delete(file);
        Directory.CreateDirectory(Path.Combine(host.Store.RootOf("s-00000000000000b1"), "store"));
        host.Store.Write(Exact("s-00000000000000b1", root: Path.Combine(temp.Path, "elsewhere")));          // a folder that is not that session's
        host.Store.Write(Exact("s-00000000000000b2", invocation: "go-somebody-elses"));                        // a reservation made for another go
        host.Store.Write(Exact("s-00000000000000b3"));                                                         // a process whose program is nothing of the session's and that works somewhere else
        found = await host.RecoverAsync();
        said.WriteLine(string.Join("\n", found.Select(f => $"{f.SessionId}: {f.Action}. {f.Why}")));
        Assert.Equal(3, found.Count);
        Assert.All(found, f => Assert.Equal(AppRecovery.Quarantined, f.Action));
        Assert.True(Running(decoy.ProcessId, theirs.StartedAt));
        await AnswersAsync(decoy);
        // The first two say nothing to the journal. The third is the go's own record, so the go is over; its process is still not ended, because nothing shows it to be the session's.
        Assert.Contains("folder", found[0].Why);
        Assert.Contains("reservation", found[1].Why);
        Assert.Equal(InvocationState.Interrupted, journal.Read().State.Invocation("reservation-1")!.State);
    }

    [BookingSampleFact]
    public async Task Records_that_cant_be_read_are_counted_once_and_what_names_nothing_is_removed()
    {
        var host = Host();
        var records = Path.GetDirectoryName(host.Store.RecordOf("s-x"))!;
        host.Store.Key();   // the host has made its own folder, for this account alone, as it does when it is first used: what follows is put into it by hand
        Directory.CreateDirectory(records);
        for (var i = 0; i < 50; i++) File.WriteAllText(Path.Combine(records, $"s-{i:x16}.json"), i % 2 == 0 ? "junk" : $$"""{"schema":1,"session":"s-{{i:x16}}","pid":{{Environment.ProcessId}}}""");
        // One of them has a folder where a session's would be: something may be in it, so it stays for a person to look at.
        Directory.CreateDirectory(Path.Combine(host.Store.RootOf($"s-{7:x16}"), "store"));

        var found = await host.RecoverAsync();
        said.WriteLine(string.Join("\n", found.Select(f => $"{f.SessionId}: {f.Action}. {f.Why}")));
        var one = Assert.Single(found);
        Assert.Equal(AppRecovery.Quarantined, one.Action);
        Assert.Contains("50", one.Why);
        var aside = Assert.Single(host.Store.Quarantined());
        Assert.Contains("50", aside.Why);
        Assert.Equal([$"s-{7:x16}.json"], Directory.EnumerateFiles(records, "s-*.json").Select(Path.GetFileName));
        Assert.True(Directory.Exists(host.Store.RootOf($"s-{7:x16}")));
        // Asked again, and again with more: still one thing set aside, saying how many there are now.
        for (var i = 100; i < 130; i++) File.WriteAllText(Path.Combine(records, $"s-{i:x16}.json"), "junk");
        found = await host.RecoverAsync();
        Assert.Single(found);
        aside = Assert.Single(host.Store.Quarantined());
        Assert.Contains("31", aside.Why);
        Assert.Single(Directory.EnumerateFiles(records, "s-*.json"));
        // What is set aside that can't be read is one thing too, however many files there are.
        var asideFolder = Directory.EnumerateDirectories(host.Store.Host, "quarantine", SearchOption.AllDirectories).Single();
        for (var i = 0; i < 40; i++) File.WriteAllText(Path.Combine(asideFolder, $"junk-{i}.json"), "junk");
        Assert.Equal(2, host.Store.Quarantined().Count);

        // Records the host wrote, of sessions with nothing left running.
        var other = new AppSessions(Path.Combine(temp.Path, "other sessions"), Path.Combine(temp.Path, "other host"));
        var gone = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
        int ended;
        using (var brief = Process.Start(new ProcessStartInfo(Dotnet.Value.Name, "--version") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!)
        {
            ended = brief.Id;
            brief.WaitForExit();
        }
        // One whose process has ended, one that had started nothing, and one that was about to start its application when LlamaTree closed.
        foreach (var id in new[] { "s-00000000000000c1", "s-00000000000000c2", "s-00000000000000c3" }) Directory.CreateDirectory(Path.Combine(other.Store.RootOf(id), "store"));
        other.Store.Write(new AppSessionRecord("s-00000000000000c1", "go-earlier", null, other.Store.RootOf("s-00000000000000c1"), AppSessionRecorded.Running, Environment.ProcessId, gone, ended, DateTime.UtcNow.Ticks, Dotnet.Value.Name, AppProcessGroup.Job, null, [], DateTime.UtcNow));
        other.Store.Write(new AppSessionRecord("s-00000000000000c2", "go-earlier", null, other.Store.RootOf("s-00000000000000c2"), AppSessionRecorded.Prepared, Environment.ProcessId, gone, null, null, null, null, null, [], DateTime.UtcNow));
        other.Store.Write(new AppSessionRecord("s-00000000000000c3", "go-earlier", null, other.Store.RootOf("s-00000000000000c3"), AppSessionRecorded.Launching, Environment.ProcessId, gone, null, null, null, null, null, ["booking-desk-of-the-launching-one"], DateTime.UtcNow));
        if (AppProcessIdentity.Of(ended) != null) return;   // the system gave the number out again this very moment: nothing to learn from this go
        var put = (await other.RecoverAsync()).ToDictionary(f => f.SessionId, f => f.Action);
        Assert.Equal((AppRecovery.Cleaned, AppRecovery.Cleaned), (put["s-00000000000000c1"], put["s-00000000000000c2"]));
        Assert.False(Directory.Exists(other.Store.RootOf("s-00000000000000c1")) || Directory.Exists(other.Store.RootOf("s-00000000000000c2")));
        // On Windows whatever it started ended with the LlamaTree that held its job. Elsewhere nothing says whether a process was started, or which: set aside, with what it held.
        Assert.Equal(OperatingSystem.IsWindows() ? AppRecovery.Cleaned : AppRecovery.Quarantined, put["s-00000000000000c3"]);
        Assert.Equal(OperatingSystem.IsWindows() ? Array.Empty<string>() : ["booking-desk-of-the-launching-one", "session:s-00000000000000c3"], other.Store.Quarantined().Select(q => q.Resource).Order(StringComparer.Ordinal));
    }
}
