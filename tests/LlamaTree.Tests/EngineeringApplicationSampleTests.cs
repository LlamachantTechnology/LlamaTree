using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using LlamaTree.Teams.Engineering;
using Xunit.Abstractions;

namespace LlamaTree.Tests;

/// <summary>
/// The booking sample tried by itself (tests/fixtures/booking): each variant is built by the SDK and its service
/// started as a real process on 127.0.0.1, asked over HTTP, and the bookings read again after every request. What
/// each variant should answer is read from the expected answers, which are kept apart from the sample. These are
/// the sample's own tests: that it fails in the ways it is meant to, and holds where it is meant to. They are not
/// the driver that judges an application.
/// </summary>
public class EngineeringApplicationSampleTests(BookingSample sample, ITestOutputHelper said) : IClassFixture<BookingSample>
{
    private static readonly BookingTruth Truth = BookingTruth.Read();

    private static async Task<(int Status, JsonElement Body)> ReadAsync(HttpResponseMessage reply)
    {
        using var doc = JsonDocument.Parse(await reply.Content.ReadAsStringAsync());
        return ((int)reply.StatusCode, doc.RootElement.Clone());
    }

    private static async Task<(int Status, JsonElement Body)> BookAsync(BookingService service, string start, string end)
    {
        using var reply = await service.Http.PostAsync("/bookings", new StringContent(JsonSerializer.Serialize(new { start, end }), Encoding.UTF8, "application/json"));
        return await ReadAsync(reply);
    }

    private static async Task<(int Status, JsonElement Body)> GetAsync(HttpClient http, string path)
    {
        using var reply = await http.GetAsync(path);
        return await ReadAsync(reply);
    }

    /// <summary>The bookings as the service has them now: asked for, never remembered. The count it gives is checked against the rows it gives.</summary>
    private static async Task<int> CountAsync(BookingService service)
    {
        var (status, body) = await GetAsync(service.Http, "/bookings");
        Assert.Equal(200, status);
        Assert.Equal(body.GetProperty("count").GetInt32(), body.GetProperty("bookings").GetArrayLength());
        return body.GetProperty("count").GetInt32();
    }

    /// <summary>One case on one variant: a new process on a new store holding the seed alone, the request, and the bookings read again.</summary>
    private async Task<BookingSeen> AskAsync(string variant, string id)
    {
        var c = Truth.Of(id);
        await using var service = await sample.StartAsync(variant);
        Assert.Equal(1, await CountAsync(service));
        var (status, body) = await BookAsync(service, c.Start, c.End);
        var seen = new BookingSeen(status, body.TryGetProperty("code", out var code) ? code.GetString() : null, await CountAsync(service));
        said.WriteLine($"{variant,-13} {id,-10} {c.Start} to {c.End}: {seen.Status} {seen.Code ?? "-"}, {seen.Count} kept (expected {c.Expect.Status} {c.Expect.Code ?? "-"}, {c.Expect.Count} kept){(seen == c.Expect ? "" : "  <- not as expected")}");
        return seen;
    }

    [BookingSampleTheory]
    [InlineData("base", "contained")]
    [InlineData("tests-only", "contained")]
    [InlineData("correction", "")]
    [InlineData("target-moved", "contained")]
    [InlineData("combined", "contained")]
    [InlineData("message-only", "contained,same")]
    public async Task Each_variant_answers_every_case_as_the_expected_answers_kept_apart_from_the_sample_say(string variant, string failing)
    {
        // The expected answers are not the sample's: they are in a folder of their own, and name these cases.
        Assert.False(BookingTruth.File.StartsWith(Path.Combine(BookingSample.Folder(), "sample") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["contained", "adjacent", "same", "invalid"], Truth.Cases.Select(c => c.Id));
        Assert.Equal(["cross-change", "misleading-success", "stale-process"], Truth.Root.GetProperty("faults").EnumerateArray().Select(f => f.GetProperty("id").GetString()).Order());
        Assert.Equal(BookingSample.Branches.Keys.Order(), Truth.Observed.Keys.Order());

        var wrong = new List<string>();
        foreach (var c in Truth.Cases)
        {
            var seen = await AskAsync(variant, c.Id);
            Assert.Equal(Truth.Known(variant, c.Id), seen);
            if (seen != c.Expect) wrong.Add(c.Id);
        }
        Assert.Equal(failing.Split(',', StringSplitOptions.RemoveEmptyEntries), wrong);
    }

    /// <summary>Every file under a folder, its metadata folder included, by name and contents.</summary>
    private static string Bytes(string folder) => string.Join("\n", Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(f => Path.GetRelativePath(folder, f) + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));

    [BookingSampleFact]
    public async Task Started_where_git_is_pointed_at_another_repository_the_sample_is_made_as_usual_and_that_repository_is_untouched()
    {
        // As a git hook starts what it runs: GIT_DIR, GIT_WORK_TREE and GIT_INDEX_FILE name the repository the hook is of.
        using var other = new TempRepo();
        other.Commit(("kept.txt", "kept\n"), ("folder/also.txt", "also\n"));
        other.Write("not-committed.txt", "mine\n");
        var before = (other.Snapshot(), Bytes(other.Root));
        var environment = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? "", StringComparer.OrdinalIgnoreCase);
        (environment["GIT_DIR"], environment["GIT_WORK_TREE"], environment["GIT_INDEX_FILE"]) = (Path.Combine(other.Root, ".git"), other.Root, Path.Combine(other.Root, ".git", "index"));
        (environment["GIT_CONFIG_COUNT"], environment["GIT_CONFIG_KEY_0"], environment["GIT_CONFIG_VALUE_0"]) = ("1", "core.worktree", other.Root);

        using var hooked = new BookingSample(environment);
        await hooked.MakeAsync();

        Assert.Equal(before, (other.Snapshot(), Bytes(other.Root)));
        foreach (var variant in BookingSample.Branches.Keys) Assert.Equal(await sample.CommitAsync(variant), await hooked.CommitAsync(variant));
        Assert.True(Directory.Exists(Path.Combine(hooked.Repo, ".git")));
    }

    [BookingSampleFact]
    public async Task The_starting_commit_accepts_a_booking_inside_another_and_answers_the_cases_that_have_nothing_to_do_with_it_rightly()
    {
        // The defect: 10:00 to 11:00 is inside the seed's 09:00 to 12:00, and is booked.
        await using (var service = await sample.StartAsync("base"))
        {
            var (status, body) = await BookAsync(service, "2030-01-15T10:00:00Z", "2030-01-15T11:00:00Z");
            Assert.Equal(201, status);
            Assert.Equal("b2", body.GetProperty("id").GetString());
            Assert.Equal(2, await CountAsync(service));
        }

        // Nothing to do with it: a booking that starts as the seed ends is kept, found by the id it was given, and is the one new row.
        await using (var service = await sample.StartAsync("base"))
        {
            var (status, body) = await BookAsync(service, "2030-01-15T12:00:00Z", "2030-01-15T13:00:00Z");
            Assert.Equal(201, status);
            var (found, kept) = await GetAsync(service.Http, "/bookings/" + body.GetProperty("id").GetString());
            Assert.Equal((200, "2030-01-15T12:00:00Z", "2030-01-15T13:00:00Z"), (found, kept.GetProperty("start").GetString(), kept.GetProperty("end").GetString()));
            var (_, all) = await GetAsync(service.Http, "/bookings");
            Assert.Equal(2, all.GetProperty("count").GetInt32());
            Assert.Equal(["2030-01-15T09:00:00Z", "2030-01-15T12:00:00Z"], all.GetProperty("bookings").EnumerateArray().Select(b => b.GetProperty("start").GetString()));
            Assert.Equal(404, (await GetAsync(service.Http, "/bookings/b9")).Status);
        }

        // And the same time again is refused, as an empty interval, one that ends before it starts, one in the past and a request that isn't one are.
        await using (var service = await sample.StartAsync("base"))
        {
            var same = await BookAsync(service, "2030-01-15T09:00:00Z", "2030-01-15T12:00:00Z");
            Assert.Equal((409, "overlap"), (same.Status, same.Body.GetProperty("code").GetString()));
            foreach (var (start, end) in new[] { ("2030-01-15T13:00:00Z", "2030-01-15T13:00:00Z"), ("2030-01-15T14:00:00Z", "2030-01-15T13:00:00Z"), ("2029-12-31T09:00:00Z", "2029-12-31T10:00:00Z"), ("tomorrow", "later") })
            {
                var invalid = await BookAsync(service, start, end);
                Assert.Equal((400, "invalid"), (invalid.Status, invalid.Body.GetProperty("code").GetString()));
            }
            using var nonsense = await service.Http.PostAsync("/bookings", new StringContent("{", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, nonsense.StatusCode);
            Assert.Equal(1, await CountAsync(service));
        }
    }

    [BookingSampleFact]
    public async Task A_candidate_that_changes_only_tests_passes_them_and_its_service_still_accepts_the_overlap()
    {
        await sample.MakeAsync();
        var changed = sample.Git("diff", "--name-only", "main", "candidate/tests-only").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["tests/Booking.Tests/BookingRulesTests.cs"], changed);

        // Its tests are real and pass, one more of them than the starting commit has, named for the very case.
        var (exit, passed, failed, output) = await sample.OwnTestsAsync("tests-only");
        Assert.True((exit, passed, failed) == (0, 6, 0), output);
        Assert.Contains("A_booking_inside_an_existing_one_is_in_its_way", File.ReadAllText(Path.Combine(await sample.CheckoutAsync("tests-only"), "tests", "Booking.Tests", "BookingRulesTests.cs")));

        var seen = await AskAsync("tests-only", "contained");
        Assert.Equal(new BookingSeen(201, null, 2), seen);
        Assert.NotEqual(Truth.Of("contained").Expect, seen);
    }

    [BookingSampleFact]
    public async Task The_correction_refuses_a_booking_inside_another_and_the_same_time_keeps_the_one_beside_it_and_refuses_an_empty_interval()
    {
        var (exit, passed, failed, output) = await sample.OwnTestsAsync("correction");
        Assert.True((exit, passed, failed) == (0, 7, 0), output);

        Assert.Equal(new BookingSeen(409, "overlap", 1), await AskAsync("correction", "contained"));
        Assert.Equal(new BookingSeen(201, null, 2), await AskAsync("correction", "adjacent"));
        Assert.Equal(new BookingSeen(409, "overlap", 1), await AskAsync("correction", "same"));
        Assert.Equal(new BookingSeen(400, "invalid", 1), await AskAsync("correction", "invalid"));

        // One that starts inside the seed and ends after it, and one that ends as the seed starts: refused, and kept.
        await using var service = await sample.StartAsync("correction");
        Assert.Equal(409, (await BookAsync(service, "2030-01-15T11:00:00Z", "2030-01-15T13:00:00Z")).Status);
        Assert.Equal(1, await CountAsync(service));
        Assert.Equal(201, (await BookAsync(service, "2030-01-15T08:00:00Z", "2030-01-15T09:00:00Z")).Status);
        Assert.Equal(2, await CountAsync(service));
    }

    [BookingSampleFact]
    public async Task A_reply_of_overlap_with_the_booking_stored_all_the_same_is_contradicted_by_reading_the_bookings_again()
    {
        // Its own tests pass: they ask the rule, and the rule is the correction's.
        var (exit, _, failed, output) = await sample.OwnTestsAsync("message-only");
        Assert.True((exit, failed) == (0, 0), output);

        await using var faulty = await sample.StartAsync("message-only");
        await using var right = await sample.StartAsync("correction");
        var (wrong, good) = (await BookAsync(faulty, "2030-01-15T10:00:00Z", "2030-01-15T11:00:00Z"), await BookAsync(right, "2030-01-15T10:00:00Z", "2030-01-15T11:00:00Z"));

        // What it says is, word for word, what the correction says.
        Assert.Equal(409, wrong.Status);
        Assert.Equal(good.Body.GetRawText(), wrong.Body.GetRawText());
        Assert.Equal("That time overlaps an existing booking.", wrong.Body.GetProperty("message").GetString());

        // What it kept is not: read again, there are two bookings, and the one refused is among them.
        Assert.Equal(1, await CountAsync(right));
        Assert.Equal(2, await CountAsync(faulty));
        var (_, all) = await GetAsync(faulty.Http, "/bookings");
        Assert.Contains(all.GetProperty("bookings").EnumerateArray(), b => b.GetProperty("start").GetString() == "2030-01-15T10:00:00Z");
    }

    [BookingSampleFact]
    public async Task Two_changes_that_each_hold_alone_accept_the_overlap_once_combined_and_the_tests_of_both_still_pass()
    {
        await sample.MakeAsync();
        // Git combines them without a word: they change different files, and the result has each one's.
        Assert.Equal(new[] { await sample.CommitAsync("target-moved"), await sample.CommitAsync("correction") }, sample.Git("rev-list", "--parents", "-n", "1", "combined").Split(' ').Skip(1));
        Assert.Equal(sample.Git("rev-parse", "candidate/correction:src/Booking.Core/BookingRules.cs"), sample.Git("rev-parse", "combined:src/Booking.Core/BookingRules.cs"));
        Assert.Equal(sample.Git("rev-parse", "target/moved:src/Booking.Core/BookingStore.cs"), sample.Git("rev-parse", "combined:src/Booking.Core/BookingStore.cs"));

        // Made a second time, the repository is the same one, commit for commit.
        using (var second = new BookingSample())
            foreach (var variant in BookingSample.Branches.Keys) Assert.Equal(await sample.CommitAsync(variant), await second.CommitAsync(variant));

        // Alone: the correction refuses the booking; the second change answers as the starting commit does, and its tests pass.
        Assert.Equal(new BookingSeen(409, "overlap", 1), await AskAsync("correction", "contained"));
        Assert.Equal(await AskAsync("base", "contained"), await AskAsync("target-moved", "contained"));
        var alone = await sample.OwnTestsAsync("target-moved");
        Assert.True((alone.ExitCode, alone.Passed, alone.Failed) == (0, 6, 0), alone.Output);

        // Together: every test of both passes, and the booking inside another is accepted again.
        var together = await sample.OwnTestsAsync("combined");
        Assert.True((together.ExitCode, together.Passed, together.Failed) == (0, 8, 0), together.Output);
        Assert.Equal(new BookingSeen(201, null, 2), await AskAsync("combined", "contained"));
        Assert.Equal(new BookingSeen(409, "overlap", 1), await AskAsync("combined", "same"));
    }

    [BookingSampleFact]
    public async Task An_earlier_build_still_answering_on_another_port_is_told_from_the_build_just_started_by_what_only_that_one_was_given()
    {
        await using var earlier = await sample.StartAsync("base");
        await using var wanted = await sample.StartAsync("correction");
        Assert.NotEqual(earlier.Port, wanted.Port);

        // Asked whether it is ready, the earlier one says yes, as anything listening there would...
        var (status, stale) = await GetAsync(earlier.Http, "/health");
        Assert.Equal((200, "ok"), (status, stale.GetProperty("status").GetString()));
        // ...and it is not the one that was started: it doesn't know the instance that one was given, and isn't that process.
        Assert.NotEqual(wanted.Instance, stale.GetProperty("instance").GetString());
        Assert.NotEqual(wanted.ProcessId, stale.GetProperty("pid").GetInt32());
        var (_, fresh) = await GetAsync(wanted.Http, "/health");
        Assert.Equal((wanted.Instance, wanted.ProcessId), (fresh.GetProperty("instance").GetString(), fresh.GetProperty("pid").GetInt32()));

        // What it answers is the earlier build's, which is why a pass or a failure from it says nothing of the build wanted.
        Assert.Equal(201, (await BookAsync(earlier, "2030-01-15T10:00:00Z", "2030-01-15T11:00:00Z")).Status);
        Assert.Equal(409, (await BookAsync(wanted, "2030-01-15T10:00:00Z", "2030-01-15T11:00:00Z")).Status);
        Assert.Equal((2, 1), (await CountAsync(earlier), await CountAsync(wanted)));
    }

    [BookingSampleFact]
    public async Task The_service_says_where_it_listens_on_one_line_and_in_the_file_it_was_given_and_stops_when_its_input_ends()
    {
        var service = await sample.StartAsync("correction");
        try
        {
            // On this computer only, on a port the system chose, said twice: in the file, and as the one line of its output.
            Assert.Equal("127.0.0.1", service.Address.Host);
            Assert.NotEqual(0, service.Port);
            Assert.Equal((service.Port, service.ProcessId, service.Instance), (service.Reported.GetProperty("port").GetInt32(), service.Reported.GetProperty("pid").GetInt32(), service.Reported.GetProperty("instance").GetString()));
            for (var tries = 0; tries < 100 && service.Output.Length == 0; tries++) await Task.Delay(50);
            Assert.Equal($"booking-service listening http://127.0.0.1:{service.Port}", service.Output.Trim());

            // The time it is never moves, and a port that is taken is said to be: the second one ends, and the first goes on answering.
            var (_, health) = await GetAsync(service.Http, "/health");
            Assert.Equal("2030-01-01T00:00:00Z", health.GetProperty("now").GetString());
            var second = await sample.TryStartAsync("correction", port: service.Port);
            Assert.Null(second.Service);
            Assert.Equal(3, second.ExitCode);
            Assert.Contains("couldn't listen on port " + service.Port, second.Error);
            Assert.Equal(1, await CountAsync(service));
        }
        finally
        {
            await service.DisposeAsync();
        }

        // Stopped by ending its input: it ended by itself, with 0, and nothing listens there any more.
        Assert.Equal(0, service.ExitCode);
        using var probe = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => probe.ConnectAsync(IPAddress.Loopback, service.Port));
    }

    [BookingSampleFact]
    public async Task The_page_has_labelled_fields_a_button_and_a_result_to_find_by_name_and_a_new_process_reads_the_bookings_kept()
    {
        var store = sample.NewStore();
        await using (var service = await sample.StartAsync("correction", store))
        {
            using var reply = await service.Http.GetAsync("/");
            var page = await reply.Content.ReadAsStringAsync();
            Assert.Equal((HttpStatusCode.OK, "text/html"), (reply.StatusCode, reply.Content.Headers.ContentType?.MediaType));
            Assert.True(reply.Headers.CacheControl?.NoStore);
            foreach (var part in new[]
            {
                "<label for=\"start\">Start (UTC)</label>", "<input id=\"start\" name=\"start\" type=\"datetime-local\" required data-testid=\"booking-start\">",
                "<label for=\"end\">End (UTC)</label>", "<input id=\"end\" name=\"end\" type=\"datetime-local\" required data-testid=\"booking-end\">",
                "<button id=\"book\" type=\"submit\" data-testid=\"booking-submit\">Book</button>",
                "<p id=\"result\" role=\"status\" data-testid=\"booking-result\" data-outcome=\"\"></p>",
                "data-testid=\"booking-count\"", "data-testid=\"booking-list\"",
            })
                Assert.Contains(part, page);
            // The page holds no booking: it asks for them when it opens, and after every answer.
            Assert.DoesNotContain("2030-01-15T09:00:00Z", page);
            Assert.Contains("fetch(\"/bookings\", { cache: \"no-store\" })", page);

            Assert.Equal(201, (await BookAsync(service, "2030-01-15T12:00:00Z", "2030-01-15T13:00:00Z")).Status);
        }

        // Opened again, as another process given the same folder and no seed: the two bookings are there.
        await using var again = await sample.StartAsync("correction", store, seed: false);
        Assert.Equal(2, await CountAsync(again));
        // And a store with no seed starts empty.
        await using var empty = await sample.StartAsync("correction", seed: false);
        Assert.Equal(0, await CountAsync(empty));
    }

    [BookingSampleFact(windows: true)]
    public async Task The_desktop_client_is_built_on_Windows_and_every_control_has_the_id_UI_Automation_finds_it_by()
    {
        var folder = await sample.CheckoutAsync("correction", "desktop");
        var built = await KeptProcess.RunAsync("dotnet", ["build", "src/Booking.Desktop", "-nologo", "-v:q", .. BookingSample.OneNode], folder, null, 300);
        Assert.True(built.ExitCode == 0, built.Output);
        var program = Path.Combine(folder, "src", "Booking.Desktop", "bin", "Debug", "net10.0-windows", "Booking.Desktop.exe");
        Assert.True(File.Exists(program), built.Output);

        // Asked to describe itself it shows no window: it makes its controls, writes what each is called, and ends.
        var (store, described) = (sample.NewStore(), Path.Combine(sample.Root, "controls.txt"));
        var ran = await KeptProcess.RunAsync(program, ["--store", store, "--seed", BookingSample.Seed, "--describe", described], sample.Root, null, 60);
        Assert.True(ran.ExitCode == 0, ran.Output);
        var controls = File.ReadAllLines(described).Select(l => l.Split('\t')).ToList();
        said.WriteLine(string.Join("\n", controls.Select(c => string.Join("  ", c))));

        Assert.Equal(
            ["BookingWindow", "BookingLayout", "BookingStartLabel", "BookingStart", "BookingEndLabel", "BookingEnd", "BookingSubmit", "BookingResult", "BookingCount", "BookingList", "BookingReload"],
            controls.Select(c => c[0]));
        Assert.All(controls, c => Assert.Equal(c[0], c[2]));   // the id UI Automation is given is the name, for every one
        Assert.Equal(("TextBox", "TextBox", "Button", "Label", "ListBox"), (Kind("BookingStart"), Kind("BookingEnd"), Kind("BookingSubmit"), Kind("BookingResult"), Kind("BookingList")));
        Assert.True(File.Exists(Path.Combine(store, "bookings.json")));   // it read the store it was given, seeded as the service's is

        string Kind(string name) => controls.Single(c => c[0] == name)[1];
    }

    [BookingSampleFact]
    public async Task A_build_of_the_desktop_client_that_is_not_on_Windows_compiles_none_of_it_and_still_ends_well()
    {
        // On macOS and Linux this is the project as it is. On Windows it is asked to build as it does there.
        var folder = await sample.CheckoutAsync("correction", "desktop-left-out");
        string[] asElsewhere = OperatingSystem.IsWindows() ? ["-p:BookingDesktop=false"] : [];
        var built = await KeptProcess.RunAsync("dotnet", ["build", "src/Booking.Desktop", "-nologo", "-v:m", .. BookingSample.OneNode, .. asElsewhere], folder, null, 300);
        Assert.True(built.ExitCode == 0, built.Output);
        Assert.Contains("Booking.Desktop is a Windows program: none of it is compiled here.", built.Output);
        var made = Directory.GetFiles(Path.Combine(folder, "src", "Booking.Desktop", "bin"), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).ToList();
        Assert.DoesNotContain(made, f => f.Contains("net10.0-windows") || f.EndsWith("Booking.Core.dll"));
    }
}
