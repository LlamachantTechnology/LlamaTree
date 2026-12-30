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
using Xunit.Abstractions;

namespace LlamaTree.Tests;

/// <summary>
/// The host's supervisor of a running application, tried on the booking sample for real: a commit of the sample's
/// repository is copied out, built by the SDK and started as a process on 127.0.0.1, and what the session says of it
/// is held against what is there (processes by number and start, listeners, folders). Beside every session a
/// service of the same program is left running that no session started (<see cref="DecoyAsync"/>): whatever a
/// session does, that one has to be answering afterwards.
/// </summary>
public class EngineeringApplicationSessionTests(BookingSample sample, ITestOutputHelper said) : IClassFixture<BookingSample>, IDisposable
{
    private readonly TempFolder temp = new();
    private readonly List<AppSession> made = [];

    /// <summary>The packages already on this computer: what a session's builder may take its dependencies from.</summary>
    private static string Packages => Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } set ? set
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    private static readonly AppSessionLimits Limits = new(TimeSpan.FromSeconds(240), TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(20));

    public void Dispose()
    {
        // Whatever a test left: only ever sessions made here, each putting away what it started itself.
        foreach (var session in made) session.DisposeAsync().AsTask().GetAwaiter().GetResult();
        temp.Dispose();
    }

    private static JsonArray Texts(params string[] texts) => new([.. texts.Select(t => (JsonNode?)t)]);

    /// <summary>
    /// The approved booking scenario, resolved against trusted profiles whose first is the booking service as a
    /// session starts it: built in the copy, told the file to answer in and this go's id, stopped by ending its input.
    /// </summary>
    private static AppPinned Pinned(Action<JsonObject>? profile = null, string fixture = BookingSample.Seed, params string[] resources)
    {
        var trusted = AppSpecs.Trusted(catalog =>
        {
            var p = catalog["profiles"]![0]!.AsObject();
            p["build"] = new JsonObject { ["executable"] = "dotnet", ["arguments"] = Texts("build", "{copy}/src/Booking.Service/Booking.Service.csproj", "-nologo", "-v:q", "-m:1", "-nodeReuse:false") };
            p["launch"] = new JsonObject
            {
                ["executable"] = "dotnet",
                ["arguments"] = Texts("{copy}/src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll", "--store", "{store}", "--seed", "{fixture}", "--port", "{port}", "--port-file", "{ready}", "--instance", "{invocation}", "--stop-on-stdin-close"),
            };
            p["resources"] = Texts(resources);
            profile?.Invoke(p);
        });
        var spec = AppSpecs.Ok(AppActions.Read(AppSpecs.Booking(s => s["fixture"] = fixture)));
        var pinned = AppSpecs.Ok(trusted.Pin(spec));
        return pinned with { Spec = pinned.Spec.Approve(AppAuthorityRole.Owner, "approval-1") };
    }

    private static string NewGo() => "go-" + Guid.NewGuid().ToString("N")[..12];

    private async Task<AppSessionRequest> RequestAsync(string variant = "correction", AppPinned? pinned = null, AppSessionLimits? limits = null) =>
        new(sample.Repo, await sample.CommitAsync(variant), pinned ?? Pinned(), NewGo(), AppSessionMode.Attended, limits ?? Limits) { PackageCache = Packages };

    private AppSessions Host(string? folder = null, EngineeringJournal? journal = null) => new(folder ?? Path.Combine(temp.Path, "sessions"), journal);

    private async Task<AppSession> PrepareAsync(AppSessions host, AppSessionRequest request)
    {
        var session = await host.PrepareAsync(request);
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

    private static async Task AnswersAsync(BookingService decoy)
    {
        using var health = await decoy.Http.GetAsync("/health");
        using var body = JsonDocument.Parse(await health.Content.ReadAsStringAsync());
        Assert.Equal(decoy.Instance, body.RootElement.GetProperty("instance").GetString());
        Assert.Equal(decoy.ProcessId, body.RootElement.GetProperty("pid").GetInt32());
    }

    /// <summary>What a session has to have left: no process of its own, nothing listening where it listened, no folder, no record.</summary>
    private void NothingLeft(AppSessions host, AppSessionReport report)
    {
        said.WriteLine($"{report.SessionId}: {report.Stage}, {report.Outcome}{(report.Reason != null ? "/" + report.Reason : "")}, cleanup {report.Cleanup}. {report.Why}");
        Assert.Equal(AppSessionStage.Stopped, report.Stage);
        if (report.Launch is { } launch) Assert.False(Running(launch.ProcessId, launch.StartedAt), $"Process {launch.ProcessId} of {report.SessionId} is still running.");
        if (report.Readiness?.Port is { } port && report.Readiness.Listener == AppListener.Owned) Assert.True(AppSessionNative.Free(port), $"Something still listens on {port}.");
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
        var host = new AppSessions(Path.Combine(temp.Path, "my sessions", "of today")) { Parent = planted, Environments = (role, all) => started[role] = all };
        var request = await RequestAsync();

        AppBound? given = null;
        var (count, refused) = (-1, 0);
        var report = await host.RunAsync(request, async (bound, ct) =>
        {
            given = bound;
            using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
            using var reply = await http.PostAsync(new Uri(bound.Origin!, "bookings"), new StringContent("""{"start":"2030-01-15T10:00:00Z","end":"2030-01-15T11:00:00Z"}""", Encoding.UTF8, "application/json"), ct);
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
        Assert.True(Canonical.IsDigest(report.Build.CommandIdentity));
        Assert.Equal("src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll", report.Build.Manifest.Entry);
        Assert.Contains(report.Build.Manifest.Files, f => f.Path.EndsWith("/Booking.Core.dll", StringComparison.Ordinal));
        // What was started: the program by its whole path, in the copy, in a group of the session's own, and the built file inside the session's folder.
        var launch = report.Launch!;
        Assert.True(Path.IsPathFullyQualified(launch.Executable) && File.Exists(launch.Executable));
        Assert.Equal(Path.Combine(report.Root, "copy"), launch.Folder);
        Assert.True(OriginPaths.Inside(launch.Artifact, report.Root));
        Assert.Contains(" ", report.Root);
        Assert.Equal(OperatingSystem.IsWindows() ? AppProcessGroup.Job : AppProcessGroup.ProcessGroup, launch.Group);
        Assert.Equal(launch.ProcessId, given.ProcessId);
        Assert.Equal((AppListener.Owned, true, launch.ProcessId), (report.Readiness.Listener, report.Readiness.Echoed, report.Readiness.ReportedPid));
        Assert.Contains(launch.ProcessId, report.Readiness.ListenerProcesses);
        NothingLeft(host, report);
        // Nobody's working folder was built in: the repository's own has no build in it.
        Assert.False(Directory.Exists(Path.Combine(sample.Repo, "src", "Booking.Service", "bin")));

        // What each process was really started with: nothing an agent, Git or a cloud signs in with, nothing that isn't listed, and a home of the session's own.
        foreach (var role in new[] { AppSessionRole.Builder, AppSessionRole.Application })
        {
            var all = started[role];
            Assert.DoesNotContain(all, v => v.Value.StartsWith("planted-", StringComparison.Ordinal) || AppSessionEnvironment.Denied(v.Key) && v.Key != "NUGET_PACKAGES");
            Assert.True(OriginPaths.Inside(all["HOME"], report.Root) && OriginPaths.Inside(all["APPDATA"], report.Root) && OriginPaths.Inside(all["TEMP"], report.Root));
            Assert.Equal(role == AppSessionRole.Builder, all.ContainsKey("NUGET_PACKAGES"));
            Assert.Equal(AppSessionEnvironment.NoProxy, all["HTTPS_PROXY"]);
        }
        Assert.DoesNotContain(given.Environment, v => v.Value.StartsWith("planted-", StringComparison.Ordinal));
        Assert.True(OriginPaths.Inside(given.Environment["HOME"], given.DriverFolder));

        // And the service nobody here started is as it was.
        Assert.True(Running(decoy.ProcessId, AppProcessIdentity.Of(decoy.ProcessId)!.StartedAt));
        await AnswersAsync(decoy);
    }

    [BookingSampleFact]
    public async Task A_sessions_folder_reached_through_a_second_spelling_is_named_as_its_processes_name_it()
    {
        var real = Path.Combine(temp.Path, "real sessions");
        Directory.CreateDirectory(real);
        string spelled;
        if (OperatingSystem.IsWindows()) spelled = @"\\.\" + real;   // the same folder, as a device's
        else
        {
            spelled = Path.Combine(temp.Path, "linked");
            Directory.CreateSymbolicLink(spelled, real);
        }
        var host = new AppSessions(spelled);
        Assert.Equal(real, host.Store.Folder);

        var session = await PrepareAsync(host, await RequestAsync());
        await session.BuildAsync();
        await session.StartAsync();
        await session.WaitReadyAsync();
        var ready = session.Collect();
        Assert.True(ready.Stage == AppSessionStage.Ready && ready.Outcome == AppSessionOutcome.Ok, ready.Why + ready.BuildOutput + ready.Error);
        Assert.StartsWith(real, ready.Root);
        Assert.StartsWith(real, ready.Launch!.Artifact);
        // Stopped before any driver was run: said as that, and nothing is left.
        await session.StopAsync();
        var report = session.Collect();
        Assert.Equal((AppSessionOutcome.Interrupted, AppSessionReason.Stopped, AppCompletion.Interrupted, AppCleanup.Complete), (report.Outcome, report.Reason, report.Completion, report.Cleanup));
        NothingLeft(host, report);
    }

    // ---------------------------------------------------------------- what is refused before anything is started

    [BookingSampleFact]
    public async Task What_leaves_the_sessions_folder_or_brings_what_nobody_approved_is_refused_and_nothing_is_started()
    {
        var host = Host();
        var elsewhere = Path.Combine(temp.Path, "elsewhere");
        async Task<AppSessionReport> RefusedAsync(AppSessionRequest request)
        {
            var session = await PrepareAsync(host, request);
            await session.BuildAsync();
            await session.StartAsync();
            await session.StopAsync();
            var report = session.Collect();
            said.WriteLine($"{report.Reason}: {report.Why}");
            Assert.Equal((AppSessionOutcome.Refused, AppCompletion.Unavailable), (report.Outcome, report.Completion));
            Assert.True(report.Launch == null && report.Build == null && report.Observed is { Process: null, Build: null });
            Assert.False(string.IsNullOrWhiteSpace(report.Why));
            return report;
        }
        static Action<JsonObject> Launch(Func<string, string> change) => p =>
        {
            var arguments = p["launch"]!["arguments"]!.AsArray();
            for (var i = 0; i < arguments.Count; i++) arguments[i] = change(arguments[i]!.GetValue<string>());
        };

        // A build that is somewhere else (someone's own working folder): nothing in the copy would be what answers.
        var theirs = Path.Combine(sample.Root, "checkouts", "base", "src", "Booking.Service", "bin", "Debug", "net10.0", "Booking.Service.dll");
        Assert.Equal(AppSessionReason.NoTarget, (await RefusedAsync(await RequestAsync(pinned: Pinned(Launch(a => a.StartsWith("{copy}/", StringComparison.Ordinal) ? theirs : a))))).Reason);
        // A store outside the session's folder, by its whole path and by going up.
        Assert.Equal(AppSessionReason.OutputOutsideRoot, (await RefusedAsync(await RequestAsync(pinned: Pinned(Launch(a => a == "{store}" ? elsewhere : a))))).Reason);
        Assert.Equal(AppSessionReason.OutputOutsideRoot, (await RefusedAsync(await RequestAsync(pinned: Pinned(Launch(a => a == "{store}" ? "{copy}/../../elsewhere" : a))))).Reason);
        Assert.Equal(AppSessionReason.EscapingPath, (await RefusedAsync(await RequestAsync(pinned: Pinned(Launch(a => a == "{store}" ? "../../../elsewhere" : a))))).Reason);
        Assert.Equal(AppSessionReason.OutputOutsideRoot, (await RefusedAsync(await RequestAsync(pinned: Pinned(p => p["build"]!["arguments"]!.AsArray().Add("-p:OutDir=" + elsewhere))))).Reason);
        // Nothing to say where it listens in: a port that answers says nothing of who answers.
        Assert.Equal(AppSessionReason.NoPrivateChannel, (await RefusedAsync(await RequestAsync(pinned: Pinned(Launch(a => a == "{ready}" ? "{store}/said.json" : a))))).Reason);
        // A scenario nobody approved, a commit by a branch's name, and sessions kept inside the repository.
        var unapproved = Pinned();
        Assert.Equal(AppSessionReason.NotPinned, (await RefusedAsync(await RequestAsync(pinned: unapproved with { Spec = unapproved.Spec with { Authority = null } }))).Reason);
        Assert.Equal(AppSessionReason.CommitUnknown, (await RefusedAsync((await RequestAsync()) with { Commit = "main" })).Reason);
        Assert.Equal(AppSessionReason.CommitUnknown, (await RefusedAsync((await RequestAsync()) with { Commit = new string('a', 40) })).Reason);
        host = Host(Path.Combine(sample.Repo, "sessions"));
        Assert.Equal(AppSessionReason.Misplaced, (await RefusedAsync(await RequestAsync())).Reason);
        Assert.False(Directory.Exists(Path.Combine(sample.Repo, "sessions")));
        host = Host();

        // A commit that points to another repository, and one with a link out of itself: made without touching the repository's folder.
        await sample.MakeAsync();
        string Git(string? input, params string[] arguments)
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
        var main = await sample.CommitAsync("base");
        var files = Git(null, "ls-tree", "main").Replace("\r", "");
        var link = Git("../../outside", "hash-object", "-w", "--stdin");
        var withSubmodule = Git("with another repository", "commit-tree", Git($"{files}\n160000 commit {main}\tvendor\n", "mktree"), "-p", main);
        var withLink = Git("with a link out", "commit-tree", Git($"{files}\n120000 blob {link}\tzz-out\n", "mktree"), "-p", main);
        Assert.Equal(AppSessionReason.UnapprovedDependency, (await RefusedAsync((await RequestAsync()) with { Commit = withSubmodule })).Reason);
        Assert.Equal(AppSessionReason.EscapingPath, (await RefusedAsync((await RequestAsync()) with { Commit = withLink })).Reason);

        Assert.False(Directory.Exists(elsewhere));
        Assert.Empty(host.Store.Records());
        Assert.False(AppSession.LeadsOut("a/b/link", "../c"));
        Assert.True(AppSession.LeadsOut("a/link", "../../c") && AppSession.LeadsOut("link", "/etc/passwd") && AppSession.LeadsOut("link", @"C:\Windows"));
    }

    [BookingSampleFact]
    public async Task Nobody_attending_is_refused_where_nothing_keeps_the_application_in()
    {
        var host = Host();
        var session = await PrepareAsync(host, (await RequestAsync()) with { Mode = AppSessionMode.Unattended });
        await session.BuildAsync();
        await session.StartAsync();
        await session.DisposeAsync();
        var report = session.Collect();
        said.WriteLine(report.Why);
        Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.IsolationUnavailable, AppCleanup.NotRun), (report.Outcome, report.Reason, report.Cleanup));
        Assert.Contains("not a sandbox", report.Why);
        Assert.NotNull(AppSessionIsolation.Unavailable);
        Assert.Equal("", report.Root);
        Assert.False(Directory.Exists(host.Store.Folder) && Directory.EnumerateFileSystemEntries(host.Store.Folder).Any());
    }

    [Fact]
    public void Nothing_an_agent_git_or_a_cloud_signs_in_with_reaches_the_builder_the_application_or_the_driver()
    {
        var folders = new AppSessionFolders(@"/s", "/s/copy", "/s/store", "/s/home", "/s/tmp", "/s/driver");
        string[] secrets =
        [
            "GIT_DIR", "GIT_ASKPASS", "GH_TOKEN", "GH_HOST", "GITHUB_TOKEN", "GITHUB_ACTIONS", "ANTHROPIC_API_KEY", "CLAUDE_CODE_OAUTH_TOKEN", "OPENAI_API_KEY", "AWS_ACCESS_KEY_ID", "AWS_SESSION_TOKEN", "AZURE_CLIENT_SECRET",
            "GOOGLE_APPLICATION_CREDENTIALS", "GOOGLE_API_KEY", "NPM_TOKEN", "NUGET_API_KEY", "MY_SERVICE_TOKEN", "SIGNING_KEY", "DB_PASSWORD", "CLIENT_SECRET", "SSH_AUTH_SOCK", "SSH_AGENT_PID", "KUBECONFIG", "LLAMATREE_DATA", "DOCKER_HOST",
        ];
        var parent = secrets.ToDictionary(s => s, s => "secret-" + s);
        foreach (var (name, value) in new[] { ("PATH", "/usr/bin"), ("LANG", "en_GB.UTF-8"), ("HOME", "/home/me"), ("APPDATA", "/home/me/appdata"), ("USERPROFILE", "/home/me"), ("EDITOR", "vi"), ("ComSpec", "cmd"), ("DOTNET_ROOT", "/dotnet") })
            parent[name] = value;

        Assert.All(secrets, s => Assert.True(AppSessionEnvironment.Denied(s), s));
        Assert.All(AppSessionEnvironment.Inherited, i => Assert.False(AppSessionEnvironment.Denied(i.Name) || string.IsNullOrWhiteSpace(i.Why), i.Name));
        foreach (var role in AppSessionRole.All)
        {
            var all = AppSessionEnvironment.For(role, folders, parent, packageCache: "/packages", extra: new Dictionary<string, string> { ["PLAYWRIGHT_BROWSERS_PATH"] = "/browsers", ["GITHUB_TOKEN"] = "secret-again" });
            Assert.DoesNotContain(all, v => v.Value.StartsWith("secret-", StringComparison.Ordinal));
            Assert.DoesNotContain(all, v => v.Value.Contains("/home/me", StringComparison.Ordinal));   // the person's own home and application data
            Assert.False(all.ContainsKey("EDITOR"));   // not a secret, and not listed: left out all the same
            Assert.Equal(("/usr/bin", "en_GB.UTF-8", "/dotnet"), (all["PATH"], all["LANG"], all["DOTNET_ROOT"]));
            var home = role == AppSessionRole.Driver ? "/s/driver" : "/s/home";
            Assert.Equal((home, home, "/s/tmp", "/s/tmp"), (all["HOME"], all["USERPROFILE"], all["TEMP"], all["TMPDIR"]));
            Assert.StartsWith(home, all["APPDATA"]);
            Assert.Equal((AppSessionEnvironment.NoProxy, AppSessionEnvironment.NoProxy, "127.0.0.1,localhost,::1"), (all["HTTP_PROXY"], all["ALL_PROXY"], all["NO_PROXY"]));
            Assert.Equal(role == AppSessionRole.Builder, all.ContainsKey("ComSpec"));
            Assert.Equal(role == AppSessionRole.Builder ? "/packages" : null, all.GetValueOrDefault("NUGET_PACKAGES"));
            Assert.Equal(role == AppSessionRole.Driver ? "/browsers" : null, all.GetValueOrDefault("PLAYWRIGHT_BROWSERS_PATH"));
            // Everything in it is listed with its reason, or set by the host: nothing came along unasked.
            string[] set = ["HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME", "TEMP", "TMP", "TMPDIR", "DOTNET_CLI_HOME", "DOTNET_NOLOGO", "DOTNET_CLI_TELEMETRY_OPTOUT",
                "DOTNET_GENERATE_ASPNET_CERTIFICATE", "DOTNET_CLI_UI_LANGUAGE", "VSLANG", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY", "MSBUILDDISABLENODEREUSE", "UseSharedCompilation", "DOTNET_CLI_USE_MSBUILD_SERVER", "NUGET_PACKAGES", "PLAYWRIGHT_BROWSERS_PATH"];
            Assert.All(all.Keys, name => Assert.True(set.Contains(name, StringComparer.OrdinalIgnoreCase) || AppSessionEnvironment.Inherited.Any(i => i.Name == name), name));
        }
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

    // ---------------------------------------------------------------- starting

    [BookingSampleFact]
    public async Task An_application_that_ends_before_it_is_ready_is_a_startup_failure_with_what_it_wrote()
    {
        await using var decoy = await DecoyAsync();
        var host = Host();
        // A fixture the profile offers and the service has no seed for: it says so and ends with 2.
        var called = false;
        var report = await host.RunAsync(await RequestAsync(pinned: Pinned(fixture: "empty")), (_, _) => { called = true; return Task.CompletedTask; });
        Assert.True(report.Outcome == AppSessionOutcome.StartupFailed, report.Why + report.BuildOutput);
        Assert.Equal((AppSessionReason.EarlyExit, AppCompletion.Unavailable, AppCleanup.Complete, 2), (report.Reason, report.Completion, report.Cleanup, report.ExitCode));
        Assert.Contains("booking-service:", report.Why);
        Assert.Contains("booking-service:", report.Error);
        Assert.False(called);
        Assert.Null(report.Observed.Process);
        Assert.NotNull(report.Observed.Build);   // what was built is known; that it ran is not
        NothingLeft(host, report);
        await AnswersAsync(decoy);
    }

    [BookingSampleFact]
    public async Task An_application_that_is_not_ready_in_its_time_is_stopped_and_a_build_that_prints_much_is_kept_bounded()
    {
        var host = Host();
        // The build says everything it does, and a few hundred characters of it are kept; the application gets no time to start.
        var pinned = Pinned(p => { var a = p["build"]!["arguments"]!.AsArray(); a[a.IndexOf(a.First(x => x!.GetValue<string>() == "-v:q"))] = "-v:n"; });
        var report = await host.RunAsync(await RequestAsync(pinned: pinned, limits: Limits with { Startup = TimeSpan.FromMilliseconds(30), KeepHead = 200, KeepTail = 300 }), (_, _) => Task.CompletedTask);
        said.WriteLine(report.BuildOutput);
        Assert.True(report.Outcome == AppSessionOutcome.StartupFailed, report.Why + report.BuildOutput);
        Assert.Equal((AppSessionReason.StartupTimeout, AppCleanup.Complete), (report.Reason, report.Cleanup));
        Assert.True(report.BuildOutputDropped > 0, "The build printed less than was kept.");
        Assert.True(report.BuildOutput.Length < 2 * (200 + 300) + 200, report.BuildOutput.Length.ToString());
        Assert.Equal(0, report.Build!.ExitCode);   // kept short, and not held up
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
        var report = await host.RunAsync((await RequestAsync()) with { Port = decoy.Port }, Driver);
        Assert.True(report.Outcome == AppSessionOutcome.Unavailable, report.Why + report.BuildOutput);
        Assert.Equal((AppSessionReason.PortTaken, AppCompletion.Unavailable), (report.Reason, report.Completion));
        Assert.Null(report.Launch);
        if (OperatingSystem.IsWindows()) Assert.Contains($"process {decoy.ProcessId}", report.Why);
        NothingLeft(host, report);

        // Not looked at first, as when it is taken in the moment between: the application finds it taken and ends, and what listens there is said not to be it.
        host = new AppSessions(Path.Combine(temp.Path, "sessions")) { PortCheck = false };
        report = await host.RunAsync((await RequestAsync()) with { Port = decoy.Port }, Driver);
        Assert.True(report.Outcome == AppSessionOutcome.StartupFailed, report.Why + report.BuildOutput);
        Assert.Equal(3, report.ExitCode);
        // Where the system lists listeners with their processes it is said to be another's; where it doesn't, the application's own ending is all there is.
        Assert.Contains(report.Reason, OperatingSystem.IsWindows() || OperatingSystem.IsLinux() ? new[] { AppSessionReason.WrongListener } : [AppSessionReason.WrongListener, AppSessionReason.EarlyExit]);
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
        var host = new AppSessions(Path.Combine(temp.Path, "sessions")) { Reported = mine => mine with { Url = $"http://127.0.0.1:{stale.Port}", Port = stale.Port } };
        var report = await host.RunAsync(await RequestAsync(), (_, _) => { called = true; return Task.CompletedTask; });
        Assert.True(report.Outcome == AppSessionOutcome.UnprovenTarget, report.Why + report.BuildOutput + report.Error);
        Assert.Equal((AppSessionReason.ChallengeFailed, AppCompletion.Unreliable, AppCleanup.Complete), (report.Reason, report.Completion, report.Cleanup));
        Assert.False(called);
        Assert.Null(report.Observed.Process);
        Assert.False(report.Readiness!.Echoed);
        Assert.Contains(stale.Instance, report.Why);   // what it said instead: the other one's own id
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux()) Assert.Equal(AppListener.Foreign, report.Readiness.Listener);
        if (OperatingSystem.IsWindows()) Assert.Equal([stale.ProcessId], report.Readiness.ListenerProcesses);
        NothingLeft(host, report);
        await AnswersAsync(stale);

        // Said to be another process than the one started, and one the session didn't start: the same, before anything is asked of it.
        host = new AppSessions(Path.Combine(temp.Path, "sessions")) { Reported = mine => mine with { Pid = stale.ProcessId } };
        report = await host.RunAsync(await RequestAsync(), (_, _) => { called = true; return Task.CompletedTask; });
        Assert.Equal((AppSessionOutcome.UnprovenTarget, AppSessionReason.ProcessChanged), (report.Outcome, report.Reason));
        Assert.False(called);
        NothingLeft(host, report);
        await AnswersAsync(stale);
    }

    [BookingSampleFact]
    public async Task A_redirect_is_not_followed_and_an_application_working_in_another_folder_is_unproven()
    {
        // Something on this computer that answers every request with a redirect to somewhere else.
        using var redirecting = new TcpListener(IPAddress.Loopback, 0);
        redirecting.Start();
        var port = ((IPEndPoint)redirecting.LocalEndpoint).Port;
        using var stop = new CancellationTokenSource();
        var asked = 0;
        var serving = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
                try
                {
                    using var client = await redirecting.AcceptTcpClientAsync(stop.Token);
                    var stream = client.GetStream();
                    await stream.ReadAsync(new byte[4096], stop.Token);
                    Interlocked.Increment(ref asked);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 302 Found\r\nLocation: http://example.invalid/health\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), stop.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException) { }
        });
        try
        {
            var called = false;
            var host = new AppSessions(Path.Combine(temp.Path, "sessions")) { Reported = mine => mine with { Url = $"http://127.0.0.1:{port}", Port = port } };
            var report = await host.RunAsync(await RequestAsync(), (_, _) => { called = true; return Task.CompletedTask; });
            Assert.True(report.Outcome == AppSessionOutcome.StartupFailed, report.Why + report.BuildOutput + report.Error);
            Assert.Equal(AppSessionReason.Redirected, report.Reason);
            Assert.Equal(3, asked);   // asked three times, and never anywhere else
            Assert.False(called);
            NothingLeft(host, report);

            // The process is seen to work somewhere that isn't the copy (said here by the test, as Linux says it of itself).
            host = new AppSessions(Path.Combine(temp.Path, "sessions")) { WorkingFolderOf = _ => sample.Repo };
            report = await host.RunAsync(await RequestAsync(), (_, _) => { called = true; return Task.CompletedTask; });
            Assert.Equal((AppSessionOutcome.UnprovenTarget, AppSessionReason.WrongWorkingFolder), (report.Outcome, report.Reason));
            Assert.Contains(sample.Repo, report.Why);
            Assert.False(called);
            Assert.Null(report.Observed.Process);
            NothingLeft(host, report);
        }
        finally
        {
            stop.Cancel();
            redirecting.Stop();
            await serving;
        }
    }

    // ---------------------------------------------------------------- side by side, and stopping

    [BookingSampleFact]
    public async Task Two_sessions_run_side_by_side_each_with_its_own_port_store_and_process()
    {
        await using var decoy = await DecoyAsync();
        var host = Host();
        async Task<(AppSessionReport Report, int Count, int Status)> GoAsync(string variant)
        {
            var (count, status) = (-1, 0);
            var report = await host.RunAsync(await RequestAsync(variant), async (bound, ct) =>
            {
                using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
                using var reply = await http.PostAsync(new Uri(bound.Origin!, "bookings"), new StringContent("""{"start":"2030-01-15T10:00:00Z","end":"2030-01-15T11:00:00Z"}""", Encoding.UTF8, "application/json"), ct);
                status = (int)reply.StatusCode;
                await Task.Delay(300, ct);   // both are up at the same time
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
        var host = Host();
        var name = "Booking-Desk-" + Guid.NewGuid().ToString("N")[..8];
        var waited = new ConcurrentQueue<string>();
        host.Waiting = waited.Enqueue;
        // Two things, named in the person's spelling: held as they are compared, in one order.
        var first = await PrepareAsync(host, await RequestAsync(pinned: Pinned(null, BookingSample.Seed, name, "a-" + name)));
        Assert.Equal(["a-" + name.ToLowerInvariant(), name.ToLowerInvariant()], first.Collect().Leased);
        var second = PrepareAsync(host, await RequestAsync(pinned: Pinned(null, BookingSample.Seed, name)));
        await Task.Delay(400);
        Assert.False(second.IsCompleted);
        Assert.Equal([name.ToLowerInvariant()], waited);
        // What the asker holds already isn't taken again, which would wait for itself.
        var nested = await PrepareAsync(host, (await RequestAsync(pinned: Pinned(null, BookingSample.Seed, name))) with { Held = [name.ToUpperInvariant()] });
        Assert.Equal((AppSessionStage.Prepared, 0), (nested.Stage, nested.Collect().Leased.Count));
        await nested.StopAsync();

        await first.StopAsync();
        var then = await second.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(AppSessionStage.Prepared, then.Stage);
        await then.StopAsync();
        foreach (var session in new[] { first, then, nested })
        {
            var report = session.Collect();
            Assert.Equal((AppSessionOutcome.Interrupted, AppCleanup.Complete), (report.Outcome, report.Cleanup));
            NothingLeft(host, report);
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
    public async Task An_application_that_ends_under_its_driver_and_a_driver_out_of_time_are_each_said_as_that()
    {
        var host = Host();
        // The driver ends the application's process (its own session's, by the number it was given) and goes on waiting.
        var report = await host.RunAsync(await RequestAsync(), async (bound, ct) =>
        {
            using var p = Process.GetProcessById(bound.ProcessId);
            Assert.True(bound.Owns(bound.ProcessId) && !bound.Owns(Environment.ProcessId));
            p.Kill();
            await Task.Delay(TimeSpan.FromSeconds(60), ct);
        });
        Assert.True(report.Outcome == AppSessionOutcome.Incomplete, report.Why + report.BuildOutput);
        Assert.Equal((AppSessionReason.ExitedDuringExercise, AppCompletion.Incomplete, AppCleanup.Complete), (report.Reason, report.Completion, report.Cleanup));
        NothingLeft(host, report);

        report = await host.RunAsync(await RequestAsync(limits: Limits with { Interaction = TimeSpan.FromMilliseconds(300) }), (_, ct) => Task.Delay(TimeSpan.FromSeconds(60), ct));
        Assert.Equal((AppSessionOutcome.Interrupted, AppSessionReason.InteractionTimeout, AppCleanup.Complete), (report.Outcome, report.Reason, report.Cleanup));
        NothingLeft(host, report);
    }

    [BookingSampleFact]
    public async Task A_build_that_changes_under_its_driver_is_unproven_and_a_driver_that_fails_says_nothing_of_the_application()
    {
        var host = Host();
        // Something writes into what was built while the application is driven: what answered afterwards can't be said to be that build.
        var report = await host.RunAsync(await RequestAsync(), (bound, _) =>
        {
            var built = Directory.EnumerateFiles(host.Store.Folder, "Booking.Service.runtimeconfig.json", SearchOption.AllDirectories).First(f => f.Contains(Path.Combine("bin", "Debug"), StringComparison.Ordinal));
            File.AppendAllText(built, "\n");
            return Task.CompletedTask;
        });
        Assert.True(report.Outcome == AppSessionOutcome.UnprovenTarget, report.Why + report.BuildOutput + report.Error);
        Assert.Equal((AppSessionReason.TargetChanged, AppCompletion.Unreliable, AppCleanup.Complete), (report.Reason, report.Completion, report.Cleanup));
        Assert.Null(report.Observed.Process);
        NothingLeft(host, report);

        report = await host.RunAsync(await RequestAsync(), (_, _) => throw new InvalidOperationException("the driver's own fault"));
        Assert.Equal((AppSessionOutcome.Incomplete, AppSessionReason.DriverFailed, AppCompletion.Incomplete, AppCleanup.Complete), (report.Outcome, report.Reason, report.Completion, report.Cleanup));
        Assert.Contains("the driver's own fault", report.Why);
        NothingLeft(host, report);
    }

    // ---------------------------------------------------------------- after a restart

    private AppInvocation Reserved(AppSessionRequest request, string reservation) => new(reservation, request.InvocationId, "run-1", "task-1", "attempt-1", CheckPurpose.Candidate, request.Commit,
        request.Pinned.Spec.Id, request.Pinned.Spec.Version, request.Pinned.Spec.Digest, null, 1, InvocationState.Reserved, null, null, null);

    [BookingSampleFact]
    public async Task A_new_start_ends_the_go_the_journal_has_as_started_and_the_application_it_left_running()
    {
        await using var decoy = await DecoyAsync();
        var (data, folder) = (Path.Combine(temp.Path, "data"), Path.Combine(temp.Path, "sessions"));
        var journal = new EngineeringJournal(data, "sessions-test");
        var request = (await RequestAsync()) with { Reservation = "reservation-1" };
        var reserved = journal.ReserveInvocation(Reserved(request, "reservation-1"));
        Assert.True(reserved.Ok, reserved.Message);

        var before = new AppSessions(folder, journal);
        var session = await before.PrepareAsync(request);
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
            // LlamaTree ends here without putting anything away, and its processes outlive it (as they do where no job ends them).
            session.Abandon();
            abandoned = true;
            Assert.True(Running(pid, startedAt));

            // A go that is started is started once: asked again, by a session of the same reservation, the journal gives no leave and nothing is started.
            var again = await PrepareAsync(new AppSessions(folder, journal), request);
            await again.BuildAsync();
            await again.StartAsync();
            Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.NotReserved), (again.Collect().Outcome, again.Collect().Reason));
            Assert.Null(again.Collect().Launch);
            await again.StopAsync();

            // The next start: another supervisor, reading the same journal from disk.
            var after = new AppSessions(folder, new EngineeringJournal(data, "sessions-test"));
            var found = await after.RecoverAsync();
            said.WriteLine(string.Join("\n", found.Select(f => $"{f.SessionId}: {f.Action}. {f.Why}")));
            var one = Assert.Single(found);
            Assert.Equal((session.SessionId, request.InvocationId, "reservation-1", AppRecovery.Terminated), (one.SessionId, one.InvocationId, one.Reservation, one.Action));
            var kept = after.Journal!.Read().State.Invocation("reservation-1")!;
            Assert.Equal(InvocationState.Interrupted, kept.State);
            Assert.False(string.IsNullOrWhiteSpace(kept.Why));
            Assert.Equal(JournalCode.WrongState, after.Journal.BeginInvocation("reservation-1").Code);   // never started again
            Assert.False(Running(pid, startedAt));
            Assert.True(AppSessionNative.Free(port));
            Assert.False(Directory.Exists(running.Root));
            Assert.Empty(after.Store.Records());
            Assert.Empty(after.Store.Quarantined());
            Assert.Empty(await after.RecoverAsync());   // and nothing more to find
            await AnswersAsync(decoy);
        }
        finally
        {
            // Should the test have failed before the process was ended: it is ended here, by the session or by the number and the start this test saw it started with.
            if (!abandoned) await session.DisposeAsync();
            else if (Running(pid, startedAt))
            {
                using var left = Process.GetProcessById(pid);
                if (left.StartTime.ToUniversalTime() == startedAt) left.Kill();
            }
        }
    }

    [BookingSampleFact]
    public async Task A_process_that_has_the_number_of_a_sessions_application_is_left_alone_and_the_session_set_aside()
    {
        // A process nobody here may end, running the same program a session's application runs.
        await using var decoy = await DecoyAsync();
        var theirs = AppProcessIdentity.Of(decoy.ProcessId)!;
        Assert.True(theirs.Executable.Length > 0);
        var host = Host();
        var name = "booking-desk-" + Guid.NewGuid().ToString("N")[..8];
        var gone = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;   // a LlamaTree long gone

        // What an earlier LlamaTree kept of a session whose application had this number. The process that has the number now was started at another moment…
        AppSessionRecord Kept(string id, long started, string executable) =>
            new(id, "go-earlier", null, host.Store.RootOf(id), AppSessionRecorded.Running, 4, gone, decoy.ProcessId, started, executable, AppProcessGroup.Job, decoy.Port, [name], DateTime.UtcNow);
        host.Store.Write(Kept("s-0000000000000001", theirs.StartedAt.Ticks - TimeSpan.FromMinutes(5).Ticks, theirs.Executable));
        // …or runs another program, at the very same moment…
        host.Store.Write(Kept("s-0000000000000002", theirs.StartedAt.Ticks, Path.Combine(temp.Path, "another", "program.exe")));
        // …and one whose record is the number alone.
        Directory.CreateDirectory(host.Store.RootOf("s-0000000000000003"));
        File.WriteAllText(host.Store.RecordOf("s-0000000000000003"), $$"""{"schema":1,"session":"s-0000000000000003","pid":{{decoy.ProcessId}}}""");
        foreach (var id in new[] { "s-0000000000000001", "s-0000000000000002" }) Directory.CreateDirectory(Path.Combine(host.Store.RootOf(id), "store"));

        var found = await host.RecoverAsync();
        said.WriteLine(string.Join("\n", found.Select(f => $"{f.SessionId}: {f.Action}. {f.Why}")));
        Assert.Equal(3, found.Count);
        Assert.All(found, f => Assert.Equal(AppRecovery.Quarantined, f.Action));
        Assert.Contains("another moment", found[0].Why);
        Assert.Contains("another program", found[1].Why);
        Assert.Contains("can't be read", found[2].Why);
        // Nothing was ended and nothing removed.
        Assert.True(Running(decoy.ProcessId, theirs.StartedAt));
        await AnswersAsync(decoy);
        Assert.All(new[] { "s-0000000000000001", "s-0000000000000002", "s-0000000000000003" }, id => Assert.True(Directory.Exists(host.Store.RootOf(id))));
        Assert.Equal(3, host.Store.Records().Count);
        var aside = host.Store.Quarantined().Select(q => q.Resource).ToList();
        Assert.Contains(name, aside);
        Assert.Contains("session:s-0000000000000001", aside);
        Assert.Contains("session:s-0000000000000003", aside);

        // What that session held is not used again by itself…
        var refused = await PrepareAsync(host, await RequestAsync(pinned: Pinned(null, BookingSample.Seed, name)));
        Assert.Equal((AppSessionOutcome.Refused, AppSessionReason.Quarantined), (refused.Collect().Outcome, refused.Collect().Reason));
        await refused.StopAsync();
        // …until a person says it may be.
        Assert.True(host.Store.Release(name));
        var allowed = await PrepareAsync(host, await RequestAsync(pinned: Pinned(null, BookingSample.Seed, name)));
        Assert.Equal(AppSessionStage.Prepared, allowed.Stage);
        await allowed.StopAsync();

        // A record of a process that is no longer there at all is simply put away.
        var other = Host(Path.Combine(temp.Path, "other sessions"));
        int ended;
        using (var brief = Process.Start(new ProcessStartInfo("dotnet", "--version") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!)
        {
            ended = brief.Id;
            brief.WaitForExit();
        }
        Directory.CreateDirectory(Path.Combine(other.Store.RootOf("s-0000000000000004"), "store"));
        other.Store.Write(new AppSessionRecord("s-0000000000000004", "go-earlier", null, other.Store.RootOf("s-0000000000000004"), AppSessionRecorded.Running, 4, gone, ended, DateTime.UtcNow.Ticks, theirs.Executable, AppProcessGroup.Job, null, [], DateTime.UtcNow));
        if (AppProcessIdentity.Of(ended) == null)   // unless the system gave the number out again this very moment
        {
            Assert.Equal(AppRecovery.Cleaned, Assert.Single(await other.RecoverAsync()).Action);
            Assert.False(Directory.Exists(other.Store.RootOf("s-0000000000000004")));
            Assert.Empty(other.Store.Records());
        }
        await AnswersAsync(decoy);
    }
}
