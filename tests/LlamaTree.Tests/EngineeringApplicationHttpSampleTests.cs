using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit.Abstractions;
using static LlamaTree.Tests.AppHttpGoes;

namespace LlamaTree.Tests;

/// <summary>
/// The HTTP driver against the booking sample itself: the service of a commit, built by the SDK and started as a
/// process of its own on 127.0.0.1, with a new store holding the seed for every go. What the driver reports for each
/// case is held against the sample's expected answers (tests/fixtures/booking/expected/truth-table.json), which
/// nothing in the sample reads. In the last test the driver is given to a session as its driver, for the starting
/// commit and for the correction, and what the judge makes of the two is held. Every process here is one the
/// sample's fixture or a session started, and each puts its own away.
/// </summary>
public class EngineeringApplicationHttpSampleTests(BookingSample sample, ITestOutputHelper said) : IClassFixture<BookingSample>, IDisposable
{
    private static readonly BookingTruth Truth = BookingTruth.Read();

    private const string BookStatus = "book/status", BookCode = "book/json.code", OneStatus = "one/status", OneId = "one/json.id", OneStart = "one/json.start", OneEnd = "one/json.end",
        AfterCount = "after/json.count", AfterFound = "after/json.bookings", Length = "length/json.bookings", Ids = "ids/json.bookings";

    private readonly TempFolder temp = new();

    public void Dispose() => temp.Dispose();

    /// <summary>
    /// The scenario for one case of the table, as a person writes it: the booking is asked for, and the bookings are
    /// read again. Where the booking is to be made, it is written with everything a scenario can say
    /// (<see cref="AppHttpGoes.TightSteps"/>): its id is kept, the booking read by that id has the times asked for,
    /// the bookings read again are as many as the table says by the list's own length, exactly as many of them as
    /// the table says have that id and those times, and the seed's booking is still there once.
    /// </summary>
    internal static JsonObject Case(string id)
    {
        var c = Truth.Of(id);
        var body = new JsonObject { ["start"] = c.Start, ["end"] = c.End };
        var read = new JsonObject { ["count"] = c.Expect.Count };
        if (c.Expect.Found is not { } found)
            return Written("booking." + id, id == "contained" ? AppIntent.BugFix : AppIntent.Refactor,
                Post("book", "/bookings", body, c.Expect.Status, c.Expect.Code == null ? null : new JsonObject { ["code"] = c.Expect.Code }), Get("after", "/bookings", 200, read));
        Assert.Equal(201, c.Expect.Status);
        return Written("booking." + id, AppIntent.Refactor, TightSteps(c.Start, c.End, c.Expect.Count, found));
    }

    /// <summary>What the table says fails for a case answered as <paramref name="seen"/>, by the names evidence uses, worked out without the driver.</summary>
    private static IReadOnlyList<string> Wrong(string id, BookingSeen seen)
    {
        var want = Truth.Of(id).Expect;
        var wrong = new List<string>();
        if (seen.Status != want.Status) wrong.Add(BookStatus);
        if (want.Found != null && seen.Status != 201) wrong.Add("book/capture.id");
        if (want.Code != null && seen.Code != want.Code) wrong.Add(BookCode);
        // A booking that was answered as made and is not there: reading it by its id finds nothing.
        if (want.Found != null && seen.Found == 0) wrong.AddRange([OneStatus, OneId, OneStart, OneEnd]);
        if (want.Found != null && seen.Found != want.Found) wrong.AddRange([AfterFound, Ids]);
        if (seen.Count != want.Count) wrong.Add(AfterCount);
        // The sample's service says as its count how many it holds: the list's own length is wrong where that is.
        if (want.Found != null && seen.Count != want.Count) wrong.Add(Length);
        return wrong;
    }

    /// <summary>One go at a case: a service of the variant started for it alone, from a store of its own holding the seed, and stopped after it.</summary>
    private async Task<AppHttpDelivery> GoAsync(string variant, AppPinned pinned)
    {
        await using var service = await sample.StartAsync(variant);
        var go = await DriveAsync(pinned, service.Address, AppHttpPolicy.Default);
        said.WriteLine($"{variant} {pinned.Spec.Id}: {go.Completion}; {string.Join(", ", go.Exchanges.Select(e => $"{e.Method} {e.Route} {e.Status} in {e.DurationMs} ms"))}");
        return go;
    }

    [BookingSampleTheory]
    [InlineData("base")]
    [InlineData("correction")]
    [InlineData("message-only")]
    [InlineData("stored-twice")]
    [InlineData("stored-nothing")]
    public async Task Every_case_of_the_table_driven_against_the_real_service_comes_to_what_the_table_says(string variant)
    {
        foreach (var c in Truth.Cases)
        {
            var pinned = AppJudging.Pinned(Case(c.Id));

            var go = await GoAsync(variant, pinned);

            Assert.Equal(AppCompletion.Complete, go.Completion);
            Assert.DoesNotContain(go.Assertions, a => a.Outcome == AssertionOutcome.NotObserved);
            Assert.Equal(Wrong(c.Id, Truth.Known(variant, c.Id)).Order(), Failed(go).Order());
            Assert.Equal(Truth.Known(variant, c.Id).Count.ToString(), Of(go, AfterCount).Actual);
            Assert.All(go.Exchanges, e => Assert.Equal((AppHttpResult.Answered, 1), (e.Result, e.Tries)));
            Assert.Null(Evidence(go, AppJudging.Candidate(), "go-1").Problem);

            // And the judge, with the starting commit's service seen first: failed exactly where the table says something is wrong, and passed where it says nothing is.
            var wrong = Wrong(c.Id, Truth.Known(variant, c.Id));
            var before = variant == "base" ? go : await GoAsync("base", pinned);
            var result = Judged(pinned, [go, go], [before, before]);
            Assert.True(result.State == (wrong.Count > 0 ? AppFact.Failed : AppFact.Passed), $"{variant} {c.Id}: {result.State}. {result.Explanation}");
            if (wrong.Count > 0) Assert.Equal(wrong.Order(), result.Findings.Where(f => f.Kind != AppFindingKind.Corrected).Select(f => f.Name).Order());
        }
    }

    [BookingSampleFact]
    public async Task The_contained_booking_fails_on_the_starting_commit_and_holds_on_the_correction()
    {
        var pinned = AppJudging.Pinned(Case("contained"));

        var before = new[] { await GoAsync("base", pinned), await GoAsync("base", pinned) };
        var after = new[] { await GoAsync("correction", pinned), await GoAsync("correction", pinned) };

        // The starting commit accepts the booking, says nothing of an overlap, and keeps it.
        Assert.All(before, go => Assert.Equal([BookStatus, BookCode, AfterCount], Failed(go)));
        Assert.Equal(("201", "null", true, "2"), (Of(before[0], BookStatus).Actual, Of(before[0], BookCode).Actual, Of(before[0], BookCode).Absent, Of(before[0], AfterCount).Actual));
        Assert.All(after, go => Assert.Empty(Failed(go)));
        // Asked about the correction, with the starting commit seen first: a pass, and the three things it put right.
        var corrected = Judged(pinned, after, before);
        Assert.True(corrected.State == AppFact.Passed, corrected.Explanation);
        Assert.Equal([BookStatus, BookCode, AfterCount], corrected.Findings.Where(f => f.Kind == AppFindingKind.Corrected).Select(f => f.Name));
        // Asked about a result that is the starting commit's service: failed, on the status first.
        var unchanged = Judged(pinned, before, before);
        Assert.Equal((AppFact.Failed, BookStatus, "409", "201"), (unchanged.State, unchanged.Fact.Assertion, unchanged.Fact.Expected, unchanged.Fact.Actual));
    }

    [BookingSampleFact]
    public async Task A_booking_answered_as_made_and_stored_twice_is_found_by_its_id_and_fails_on_the_list()
    {
        var pinned = AppJudging.Pinned(Case("adjacent"));

        var before = new[] { await GoAsync("base", pinned), await GoAsync("base", pinned) };
        var twice = new[] { await GoAsync("stored-twice", pinned), await GoAsync("stored-twice", pinned) };

        Assert.All(before, go => Assert.Empty(Failed(go)));
        Assert.All(twice, go =>
        {
            // The reply is the right one, and reading by the id it gave finds the booking: only the list shows it is there twice.
            Assert.Equal([AfterFound, AfterCount, Length, Ids], Failed(go));
            Assert.Equal("3", Of(go, AfterCount).Actual);
            Assert.Equal(3, JsonNode.Parse(Of(go, Length).Actual)!.AsArray().Count);
            var id = JsonNode.Parse(Of(go, "book/capture.id").Actual)!.GetValue<string>();
            Assert.Equal(2, JsonNode.Parse(Of(go, AfterFound).Actual)!.AsArray().Count(b => (string)b!["id"]! == id));
        });
        var result = Judged(pinned, twice, before);
        Assert.Equal(AppFact.Failed, result.State);
        Assert.Equal([AfterFound, AfterCount, Length, Ids], result.Findings.Select(f => f.Name));
        Assert.All(result.Findings, f => Assert.Equal(AppFindingKind.New, f.Kind));
    }

    // ---------------------------------------------------------------- through a session

    private static readonly AppSessionLimits Limits = new(TimeSpan.FromSeconds(240), TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(20));

    private static string Packages => Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } set ? set
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    private const string RunId = "run-1", LeaseSecret = "a-test-host keeps this: 0123456789 ABCDEFGHIJKLMNOP";

    /// <summary>The trusted profiles with the booking service as a session starts it: built in the copy by dotnet, told the file to answer in and the go's id, stopped by ending its input.</summary>
    internal static AppTrusted Trusted()
    {
        var dotnet = AppSpecs.Ok(AppExecutables.Resolve("dotnet", []));
        var all = AppSpecs.Catalog();
        var p = all["profiles"]![0]!.AsObject();
        JsonArray Texts(params string[] texts) => new([.. texts.Select(t => (JsonNode?)t)]);
        p["build"] = new JsonObject { ["executable"] = dotnet.Name, ["digest"] = dotnet.Digest, ["arguments"] = Texts("build", "{copy}/src/Booking.Service/Booking.Service.csproj", "-nologo", "-v:q", "-m:1", "-nodeReuse:false") };
        p["launch"] = new JsonObject
        {
            ["executable"] = dotnet.Name, ["digest"] = dotnet.Digest,
            ["arguments"] = Texts("{copy}/src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll", "--store", "{store}", "--seed", "{fixture}", "--port", "{port}", "--port-file", "{ready}", "--instance", "{invocation}", "--stop-on-stdin-close"),
        };
        p["resources"] = new JsonArray();
        return AppSpecs.Ok(AppTrusted.Read(all.ToJsonString()));
    }

    [BookingSampleFact]
    public async Task Given_to_a_session_the_driver_delivers_evidence_of_both_commits_that_the_judge_takes()
    {
        // The contained case, approved for a run and read back for running.
        var trusted = Trusted();
        var store = new AppScenarioStore(Path.Combine(temp.Path, "run"), AppSpecs.RunId, AppCollection.Disclosed, [sample.Repo]);
        var run = new AppSpecs.RunRecord();
        var given = AppSpecs.Ok(store.Define(AppSpecs.Owner, Case("contained").ToJsonString(), "approval-1", trusted, run.At(AppStage.Planning)));
        AppSpecs.Ok(AppSpecs.Recording(store, run, given, AppSpecs.Owner));
        var pinned = AppSpecs.Ok(store.Use(AppSpecs.Host, given.Kept.Spec.Id, trusted, run.Now));
        var approved = run.Approved.Single();
        approved.Identity = pinned.Identity;

        // A host with a journal, and the lease whoever asks for these goes holds in it.
        var data = Path.Combine(temp.Path, "data");
        var journal = new EngineeringJournal(data, "http-driver-test");
        var lease = new JournalWrite(Under: new EngineeringJournal(data, "http-driver-test").Acquire(JournalLeases.Run(RunId), "a-test-host", TimeSpan.FromSeconds(EngineeringJournal.MaxLeaseSeconds), LeaseSecret).Lease
            ?? throw new InvalidOperationException("The test's journal gave no lease."));
        var global = Path.Combine(temp.Path, "git-global.config");
        File.WriteAllText(global, "[llamatree]\n\ttest = isolated\n");
        var git = new PullRequestHeadsOptions { Isolation = new Dictionary<string, string?> { ["GIT_CONFIG_GLOBAL"] = global, ["GIT_CONFIG_NOSYSTEM"] = "1" }, SafeRoot = Path.Combine(temp.Path, "git-nothing") };
        var host = new AppSessions(Path.Combine(temp.Path, "sessions"), Path.Combine(temp.Path, "host data"), journal, git) { AboveTop = temp.Path };
        var starts = await sample.CommitAsync("base");

        // One go of a session for one commit: reserved in the journal, built, started, driven by the HTTP driver and put away.
        async Task<(AppSessionReport Report, AppHttpDelivery Delivery, AppTarget Target, AppEvidence Evidence)> GoAsync(string variant, string purpose, string task, string attempt)
        {
            var (go, commit) = ("go-" + Guid.NewGuid().ToString("N")[..12], await sample.CommitAsync(variant));
            var request = new AppSessionRequest(sample.Repo, commit, pinned, trusted, approved, go, Limits)
            {
                Reservation = "reservation-" + variant, Purpose = purpose, RunId = RunId, TaskId = task, AttemptId = attempt, Under = lease, PackageCache = Packages,
                Attended = AppAttendance.ByPerson("a test", go, commit, pinned.Identity),   // a person is there to have asked for it: unattended, nothing is started on this computer
            };
            var reserved = journal.ReserveInvocation(new AppInvocation(request.Reservation, go, RunId, task, attempt, purpose, commit, pinned.Spec.Id, pinned.Spec.Version, pinned.Spec.Digest, null, 1, InvocationState.Reserved, null, null, null));
            Assert.True(reserved.Ok, reserved.Message);
            var driver = new AppHttpDriver(pinned);

            var report = await host.RunAsync(request, driver.DriveAsync);

            said.WriteLine($"{variant}: {report.Stage}, {report.Outcome}{(report.Reason != null ? "/" + report.Reason : "")}, {report.Completion}, cleanup {report.Cleanup}. {report.Why}{report.BuildOutput}{report.Error}");
            if (report.BuildOutput.Contains("NU1301", StringComparison.Ordinal)) throw new BookingSampleUnavailableException(report.BuildOutput.Split('\n').First(l => l.Contains("NU1301")).Trim());
            Assert.Equal((AppSessionStage.Stopped, AppCompletion.Complete, AppCleanup.Complete), (report.Stage, report.Completion, report.Cleanup));
            var delivery = driver.Delivery ?? throw new InvalidOperationException("The session ended and its driver delivered nothing.");
            // The driver went where the session bound the application, and nowhere else; and nothing of the session is left.
            Assert.Equal($"http://127.0.0.1:{report.Readiness!.Port}", delivery.Target);
            Assert.False(Directory.Exists(report.Root), $"{report.Root} is still there.");
            Assert.True(AppSessionNative.Free(report.Readiness.Port!.Value), $"Something still listens on {report.Readiness.Port}.");
            Assert.DoesNotContain(host.Store.Records(), r => r.SessionId == report.SessionId);
            var target = new AppTarget(RunId, task, attempt, purpose, commit, report.Build!.Tree, starts, null, null) { Goes = [AppHostGo.Of(host.Vouched(report.Go))!] };
            var evidence = delivery.Evidence(target, "evidence-" + go, report, DateTime.UtcNow);
            Assert.Null(evidence.Problem);
            Assert.Equal((go, report.Observed, AppCompletion.Complete, AppCleanup.Complete), (evidence.InvocationId, evidence.Observed, evidence.Completion, evidence.Cleanup));
            return (report, delivery, target, evidence);
        }

        var before = await GoAsync("base", CheckPurpose.Baseline, "baseline", "b1");
        var after = await GoAsync("correction", CheckPurpose.Candidate, "task-1", "attempt-1");

        // Two sessions: two applications, each from a store of its own holding the seed.
        Assert.NotEqual(before.Report.Observed.Process, after.Report.Observed.Process);
        Assert.NotEqual(before.Report.Observed.Build, after.Report.Observed.Build);
        Assert.Equal([BookStatus, BookCode, AfterCount], Failed(before.Delivery));
        Assert.Equal("2", Of(before.Delivery, AfterCount).Actual);
        Assert.Empty(Failed(after.Delivery));
        Assert.Equal("1", Of(after.Delivery, AfterCount).Actual);

        // What the judge makes of them, with the host's own word for each go.
        var judgment = AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(pinned)], after.Target, [AppObservation.Of(after.Evidence, after.Evidence.InvocationId)],
            before.Target, [AppObservation.Of(before.Evidence, before.Evidence.InvocationId)], Approved: AppJudging.Approving(pinned)));
        var result = AppJudging.Only(judgment);
        said.WriteLine(result.Explanation);
        Assert.True(result.State == AppFact.Passed, result.Explanation);
        Assert.Empty(result.Rejected);
        Assert.Equal([BookStatus, BookCode, AfterCount], result.Findings.Where(f => f.Kind == AppFindingKind.Corrected).Select(f => f.Name));
        // And the starting commit asked about by itself: the same evidence is a failure, of the booking's status first.
        var unchanged = AppJudging.Only(AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(pinned)], before.Target, [AppObservation.Of(before.Evidence, before.Evidence.InvocationId)], Approved: AppJudging.Approving(pinned))));
        said.WriteLine(unchanged.Explanation);
        Assert.Equal((AppFact.Failed, BookStatus, "409", "201"), (unchanged.State, unchanged.Fact.Assertion, unchanged.Fact.Expected, unchanged.Fact.Actual));
    }
}
