using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppHttpGoes;
using Answer = LlamaTree.Tests.LoopbackApp.Answer;

namespace LlamaTree.Tests;

/// <summary>
/// The HTTP driver against an application that really listens on 127.0.0.1 (<see cref="LoopbackApp"/>): every
/// request here goes over a socket, and what the application was asked is read from what arrived. Each go has an
/// application of its own, started from the seed. What a go delivers is held as it stands, and where it says
/// something of a change, what the judge makes of it is held too. No process is started here.
/// </summary>
public class EngineeringApplicationHttpTests
{
    private const string BookStatus = "book/status", BookCode = "book/json.code", BookId = "book/capture.id", OneStatus = "one/status", OneId = "one/json.id", OneStart = "one/json.start",
        AfterStatus = "after/status", AfterCount = "after/json.count", AfterFound = "after/json.bookings";

    private const string Held = AssertionOutcome.Held, Failed = AssertionOutcome.Failed, NotObserved = AssertionOutcome.NotObserved;

    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    /// <summary>Two goes of one scenario, each against bookings of its own made by <paramref name="fixture"/>.</summary>
    private static async Task<AppHttpDelivery[]> TwiceAsync(AppPinned pinned, Func<FakeBookings> fixture)
    {
        var goes = new List<AppHttpDelivery>();
        for (var i = 0; i < 2; i++)
        {
            await using var app = fixture().Start();
            goes.Add(await DriveAsync(pinned, app.Origin));
        }
        return [.. goes];
    }

    // ---------------------------------------------------------------- what holds, and the three ways of looking right

    [Fact]
    public async Task A_booking_that_is_made_is_read_by_its_id_and_found_once_when_the_bookings_are_read_again()
    {
        var pinned = Adjacent();
        await using var app = new FakeBookings().Start();

        var delivery = await DriveAsync(pinned, app.Origin);

        // Everything the scenario expects, each once, by the names and in the order the scenario gives them.
        Assert.Equal(AppActions.Expected(pinned.Spec).Select(x => (x.Step + "/" + x.Id, Held)), Outcomes(delivery));
        Assert.Equal([BookId, BookStatus, OneStatus, OneId, OneStart, AfterStatus, AfterFound, AfterCount], delivery.Assertions.Select(a => a.Step + "/" + a.Id));
        Assert.Equal(Enumerable.Range(1, 8), delivery.Assertions.Select(a => a.Ordinal));
        Assert.Equal((AppCompletion.Complete, (string?)null, (string?)null, false, AppCleanup.Complete), (delivery.Completion, delivery.Why, delivery.Unknown, delivery.Again, delivery.Closed));
        Assert.Equal(("\"b-2\"", "201", "2"), (Of(delivery, BookId).Actual, Of(delivery, BookStatus).Actual, Of(delivery, AfterCount).Actual));
        // What was asked, as it arrived: the booking once, then the one it gave the id of, then all of them.
        Assert.Equal([("POST", "/bookings"), ("GET", "/bookings/b-2"), ("GET", "/bookings")], app.Requests.Select(r => (r.Method, r.Target)));
        Assert.Equal("""{"end":"2030-01-15T13:00:00Z","start":"2030-01-15T12:00:00Z"}""", app.Requests[0].Body);
        Assert.Equal(app.Origin.GetLeftPart(UriPartial.Authority), delivery.Target);

        // Two goes, each from bookings of its own: the judge compares everything again and it is a pass.
        var result = Judged(pinned, await TwiceAsync(pinned, () => new FakeBookings()), before: await TwiceAsync(pinned, () => new FakeBookings()));
        Assert.True(result.State == AppFact.Passed, result.Explanation);
        Assert.Empty(result.Rejected);
    }

    [Fact]
    public async Task The_right_status_with_the_wrong_body_fails_on_the_body()
    {
        var pinned = Contained();
        FakeBookings Wrong() => new() { Instead = (asked, _) => asked.Method == "POST" ? Answer.Json(409, """{"code":"conflict","message":"overlap"}""") : null };

        var goes = await TwiceAsync(pinned, Wrong);

        Assert.All(goes, go =>
        {
            Assert.Equal([(BookStatus, Held), (BookCode, Failed), (AfterStatus, Held), (AfterCount, Held)], Outcomes(go));
            Assert.Equal(("\"overlap\"", "\"conflict\"", false), (Of(go, BookCode).Expected, Of(go, BookCode).Actual, Of(go, BookCode).Absent));
            // The go went to its end all the same: a failure counts from a go that is whole.
            Assert.Equal(AppCompletion.Complete, go.Completion);
        });
        var result = Judged(pinned, goes);
        Assert.Equal((AppFact.Failed, BookCode, "\"overlap\"", "\"conflict\""), (result.State, result.Fact.Assertion, result.Fact.Expected, result.Fact.Actual));
        Assert.Equal([BookCode], result.Findings.Select(f => f.Name));
    }

    [Theory]
    [InlineData("""{}""", "application/json")]                                   // a document, and nothing in it
    [InlineData("""{"code":null}""", "application/json")]                        // there, and null
    [InlineData("""{"error":{"code":"overlap"}}""", "application/json")]         // the word, somewhere else
    [InlineData("""{"code":"overlap"}""", "text/plain")]                         // the right text, not said to be JSON
    [InlineData("""{"code":"overlap"}""", null)]
    [InlineData("""<p>overlap</p>""", "text/html")]
    [InlineData("""{"code":"overlap" """, "application/json")]                   // half a document
    [InlineData("""{"code":"overlap","code":"overlap"}""", "application/json")]  // the member twice
    [InlineData("", "application/json")]
    public async Task A_reply_with_the_right_status_shows_nothing_of_a_field_it_does_not_hold(string body, string? contentType)
    {
        var pinned = Contained();
        await using var app = new FakeBookings { Instead = (asked, _) => asked.Method == "POST" ? Answer.Of(409, contentType, body) : null }.Start();

        var go = await DriveAsync(pinned, app.Origin);

        // No exception and no go cut short: the status is the one expected and is said to be, and the field failed.
        Assert.Equal([(BookStatus, Held), (BookCode, Failed), (AfterStatus, Held), (AfterCount, Held)], Outcomes(go));
        Assert.Equal(AppCompletion.Complete, go.Completion);
        var code = Of(go, BookCode);
        // Not there is said only of a body that was read as JSON and does not hold the field. A body that is no JSON has failed as that, with the reason beside the go.
        var readable = contentType == "application/json" && body is """{}""" or """{"code":null}""" or """{"error":{"code":"overlap"}}""";
        Assert.Equal(("null", readable && body != """{"code":null}"""), (code.Actual, code.Absent));
        Assert.Null(Evidence(go, AppJudging.Candidate(), "go-1").Problem);
        var compared = Exchange(go, "book").Compared.Single(c => c.Id == "json.code");
        Assert.Equal((readable, readable ? null : AppHttpWhy.NotJson), (compared.Why == null, compared.Reason));
        // And the judge, comparing again from the record, has the same failure.
        var result = Judged(pinned, go, go);
        Assert.True(result.State == AppFact.Failed, result.Explanation);
        Assert.Equal([BookCode], result.Findings.Select(f => f.Name));
    }

    [Fact]
    public async Task The_right_body_with_a_value_of_the_wrong_type_fails_on_that_value()
    {
        var pinned = Contained();
        // The count is right, and written as a text.
        FakeBookings Wrong() => new() { Instead = (asked, _) => asked is { Method: "GET", Target: "/bookings" } ? Answer.Json(200, """{"count":"1","bookings":[{"id":"b-1"}]}""") : null };

        var goes = await TwiceAsync(pinned, Wrong);

        Assert.All(goes, go => Assert.Equal([(BookStatus, Held), (BookCode, Held), (AfterStatus, Held), (AfterCount, Failed)], Outcomes(go)));
        Assert.Equal(("1", "\"1\""), (Of(goes[0], AfterCount).Expected, Of(goes[0], AfterCount).Actual));
        var result = Judged(pinned, goes);
        Assert.Equal((AppFact.Failed, AfterCount, "1", "\"1\""), (result.State, result.Fact.Assertion, result.Fact.Expected, result.Fact.Actual));
    }

    [Fact]
    public async Task A_booking_answered_as_made_and_kept_twice_fails_on_what_is_read_again()
    {
        var pinned = Adjacent();

        var goes = await TwiceAsync(pinned, () => new FakeBookings { Kept = 2 });

        Assert.All(goes, go =>
        {
            // The reply was the right one, its id was kept, and the booking is there under that id.
            Assert.Equal([(BookId, Held), (BookStatus, Held), (OneStatus, Held), (OneId, Held), (OneStart, Held), (AfterStatus, Held), (AfterFound, Failed), (AfterCount, Failed)], Outcomes(go));
            Assert.Equal("3", Of(go, AfterCount).Actual);
            Assert.Equal(2, JsonNode.Parse(Of(go, AfterFound).Actual)!.AsArray().Count(b => (string)b!["id"]! == "b-2"));
            Assert.Equal(AppCompletion.Complete, go.Completion);
        });
        // (It held on the commit the run started from, in goes of their own.)
        var before = await TwiceAsync(pinned, () => new FakeBookings());
        var result = Judged(pinned, goes, before);
        Assert.Equal(AppFact.Failed, result.State);
        Assert.Equal([AfterFound, AfterCount], result.Findings.Select(f => f.Name));
        Assert.Equal((AfterCount, "2", "3"), (result.Findings[1].Name, result.Findings[1].Expected, result.Findings[1].Actual));

        // And kept not at all: the id is of nothing, which reading by it shows before the list does.
        var none = await TwiceAsync(pinned, () => new FakeBookings { Kept = 0 });
        Assert.All(none, go => Assert.Equal([OneStatus, OneId, OneStart, AfterFound, AfterCount], AppHttpGoes.Failed(go)));
        Assert.Equal(AppFact.Failed, Judged(pinned, none, before).State);
    }

    [Fact]
    public async Task An_application_that_is_not_there_is_no_finding_against_the_change()
    {
        var pinned = Contained();
        // A port nothing listens on, and that nothing else can come to listen on while this test runs: bound here and never listened on. (A port
        // that was only let go could be given to another test's application at once, and the booking would then be sent to that.)
        using var held = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        held.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)held.LocalEndPoint!).Port;

        var go = await DriveAsync(pinned, new Uri($"http://127.0.0.1:{port}/"));

        // Nothing was seen, so nothing is called failed; and nothing left this process, so nothing is unknown.
        Assert.All(go.Assertions, a => Assert.Equal((NotObserved, "null", false), (a.Outcome, a.Actual, a.Absent)));
        Assert.Equal((AppCompletion.Incomplete, (string?)null, false), (go.Completion, go.Unknown, go.Again));
        Assert.Equal((AppHttpResult.Unreached, 1), (Exchange(go, "book").Result, Exchange(go, "book").Tries));
        Assert.Equal(AppHttpResult.NotReached, Exchange(go, "after").Result);
        Assert.Contains("the host's to say", go.Why);
        // The judge has it as no pass and as nothing failed.
        var result = Judged(pinned, go, go);
        Assert.True(result.State == AppFact.Inconclusive, result.Explanation);
        Assert.Empty(result.Findings);
    }

    // ---------------------------------------------------------------- where it goes, and what it sends

    [Fact]
    public async Task A_redirect_is_a_status_and_is_never_followed()
    {
        var pinned = Contained();
        await using var elsewhere = new LoopbackApp(_ => Answer.Json(200, """{"count":1,"code":"overlap"}"""));
        foreach (var to in new[] { $"http://127.0.0.1:{elsewhere.Port}/bookings", $"http://localhost:{elsewhere.Port}/bookings", "/elsewhere", "//example.invalid/bookings" })
            foreach (var status in new[] { 301, 302, 303, 307, 308 })
            {
                await using var app = new FakeBookings { Instead = (_, _) => Answer.Json(status, "", ("Location", to)) }.Start();

                var go = await DriveAsync(pinned, app.Origin);

                Assert.Equal([(BookStatus, Failed), (BookCode, Failed), (AfterStatus, Failed), (AfterCount, Failed)], Outcomes(go));
                Assert.Equal(status.ToString(), Of(go, AfterStatus).Actual);
                // Each step was asked once, of the application, and nothing was asked anywhere else.
                Assert.Equal([("POST", "/bookings"), ("GET", "/bookings")], app.Requests.Select(r => (r.Method, r.Target)));
            }
        Assert.Equal(0, elsewhere.Connections);
    }

    [Theory]
    [InlineData("http://example.invalid/bookings", AppRefused.ExternalUrl)]
    [InlineData("HTTP://127.0.0.1/bookings", AppRefused.ExternalUrl)]
    [InlineData("//example.invalid/bookings", AppRefused.ExternalUrl)]
    [InlineData(@"\\example.invalid\bookings", AppRefused.ExternalUrl)]
    [InlineData(@"/\example.invalid/bookings", AppRefused.ExternalUrl)]
    [InlineData("/bookings/../admin", AppRefused.PathEscapes)]
    [InlineData("/bookings/%2e%2e/admin", AppRefused.PathEscapes)]
    [InlineData("/bookings/%252e%252e/admin", AppRefused.PathEscapes)]
    [InlineData("/bookings%2fadmin", AppRefused.PathEscapes)]
    [InlineData(@"/bookings\admin", AppRefused.PathEscapes)]
    [InlineData("/bookings/{other}", AppRefused.UndeclaredSubstitution)]
    [InlineData("bookings", AppRefused.InvalidPath)]
    public async Task A_path_that_leads_elsewhere_is_refused_before_anything_is_sent(string path, string code)
    {
        await using var app = new FakeBookings().Start();
        using var transport = new AppHttpTransport(app.Origin, Quick);

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            var reply = await transport.SendAsync(method, path, new Dictionary<string, string> { ["id"] = "\"b-1\"" }, method == HttpMethod.Post ? "{}"u8.ToArray() : null, true, Soon, default);

            Assert.Equal((AppHttpResult.NotSent, code, (int?)null, false), (reply.Result, reply.Code, reply.Status, reply.Connected));
            Assert.False(string.IsNullOrWhiteSpace(reply.Why));
        }
        Assert.Equal(0, app.Connections);
    }

    [Theory]
    [InlineData("\"..\"")]
    [InlineData("\"b-1/../../admin\"")]
    [InlineData("\"//example.invalid\"")]
    [InlineData("\"b-1?all=true\"")]
    [InlineData("\"b-1#x\"")]
    [InlineData("\"%2e%2e\"")]
    [InlineData("{\"id\":\"b-1\"}")]
    [InlineData("null")]
    public async Task A_value_the_application_gave_reaches_a_path_only_as_one_part_of_it(string captured)
    {
        await using var app = new FakeBookings().Start();
        using var transport = new AppHttpTransport(app.Origin, Quick);

        var reply = await transport.SendAsync(HttpMethod.Get, "/bookings/{id}", new Dictionary<string, string> { ["id"] = captured }, null, true, Soon, default);

        Assert.Equal((AppHttpResult.NotSent, AppRefused.CapturedValue), (reply.Result, reply.Code));
        Assert.Equal(0, app.Connections);

        // One that is a part of a path is sent as that part.
        var sent = await transport.SendAsync(HttpMethod.Get, "/bookings/{id}", new Dictionary<string, string> { ["id"] = "\"b-1\"" }, null, true, Soon, default);
        Assert.Equal((AppHttpResult.Answered, 200, "/bookings/b-1"), (sent.Result, sent.Status, app.Requests.Single().Target));
    }

    [Fact]
    public async Task Every_connection_goes_to_the_address_the_host_bound_whatever_is_asked_for()
    {
        await using var app = new FakeBookings().Start();
        await using var other = new FakeBookings().Start();
        var pinned = new IPEndPoint(IPAddress.Loopback, app.Port);

        // The connection the client asks for is made only for that very address and port, by number.
        foreach (var asked in new[] { new DnsEndPoint("localhost", app.Port), new DnsEndPoint("example.invalid", app.Port), new DnsEndPoint("127.0.0.1", other.Port), new DnsEndPoint("127.0.0.2", app.Port), new DnsEndPoint("::1", app.Port) })
            await Assert.ThrowsAsync<IOException>(async () => await AppHttpTransport.ConnectAsync(pinned, asked, default));
        Assert.Equal((0, 0), (app.Connections, other.Connections));
        await using (var stream = await AppHttpTransport.ConnectAsync(pinned, new DnsEndPoint("127.0.0.1", app.Port), default)) Assert.True(stream.CanWrite);
        // That connection was made when the system took it; the application counts it when it takes it up, which on a busy computer is later.
        // Waited for here, so that what is counted from below is the go's own connections and not this one arriving late.
        Assert.Equal((1, 0), (await app.ConnectedAsync(1), other.Connections));

        // An origin is this computer's own address written as a number, over http, and nothing else.
        foreach (var origin in new[] { $"http://localhost:{app.Port}/", $"https://127.0.0.1:{app.Port}/", $"http://127.0.0.1:{app.Port}/bookings", $"http://user@127.0.0.1:{app.Port}/", "http://192.0.2.1/", "http://example.invalid/", $"http://127.0.0.1:{app.Port}/?a=b" })
        {
            Assert.NotNull(AppHttpTransport.Problem(new Uri(origin)));
            Assert.Throws<ArgumentException>(() => new AppHttpTransport(new Uri(origin), Quick));
        }
        Assert.NotNull(AppHttpTransport.Problem(null));
        Assert.Null(AppHttpTransport.Problem(app.Origin));

        // A driver given a name for an origin drives nothing: it says so, and nothing it expects was looked at.
        var requests = app.Requests.Count;
        var driver = new AppHttpDriver(Contained(), Quick);
        await driver.DriveAsync(Bound(new Uri($"http://localhost:{app.Port}/")), default);
        Assert.Equal(AppCompletion.Unavailable, driver.Delivery!.Completion);
        Assert.All(driver.Delivery.Assertions, a => Assert.Equal(NotObserved, a.Outcome));
        Assert.Equal(4, driver.Delivery.Assertions.Count);
        Assert.Equal(requests, app.Requests.Count);

        // And a whole go, with a second application listening beside the first: every connection of it is made to the one the host bound, one for each request.
        var before = (app.Connections, other.Connections);
        var go = await DriveAsync(Adjacent(), app.Origin);
        Assert.Equal((AppCompletion.Complete, before.Item1 + 3, before.Item2, $"http://127.0.0.1:{app.Port}"), (go.Completion, app.Connections, other.Connections, go.Target));
        Assert.All(app.Requests.Skip(requests), r => Assert.Equal($"127.0.0.1:{app.Port}", r.Header("Host")));
    }

    [Fact]
    public async Task Nothing_is_sent_that_the_scenario_did_not_say()
    {
        var pinned = Adjacent();
        // The application hands out a cookie and asks to be signed in to: neither comes back.
        await using var app = new FakeBookings
        {
            Instead = (asked, made) => made == null ? null
                : Answer.Json(201, $$"""{"id":"{{made}}"}""", ("Set-Cookie", "session=planted; Path=/"), ("WWW-Authenticate", "Basic realm=\"x\""), ("Location", "/bookings/" + made)),
        }.Start();

        // With something going on around the request that a client would pass on as a tracing header, if it were left to.
        using var activity = new Activity("a test's own").Start();
        var go = await DriveAsync(pinned, app.Origin);

        Assert.Empty(AppHttpGoes.Failed(go));
        Assert.Equal(3, app.Requests.Count);
        Assert.All(app.Requests, r =>
        {
            string[] allowed = r.Method == "POST" ? ["Accept", "Connection", "Content-Length", "Content-Type", "Host"] : ["Accept", "Connection", "Host"];
            Assert.Equal(allowed, r.Headers.Select(h => h.Key).Order(StringComparer.Ordinal));
            Assert.Equal(($"127.0.0.1:{app.Port}", "application/json", "close"), (r.Header("Host"), r.Header("Accept"), r.Header("Connection")));
        });
        Assert.Equal("application/json", app.Requests[0].Header("Content-Type"));
        // Each request on a connection of its own: none is kept to be used, and so sent on, a second time.
        Assert.Equal(3, app.Connections);

        using var handler = AppHttpTransport.Handler(new IPEndPoint(IPAddress.Loopback, app.Port), Quick);
        Assert.False(handler.AllowAutoRedirect || handler.UseProxy || handler.UseCookies || handler.PreAuthenticate);
        Assert.True(handler.Proxy == null && handler.Credentials == null && handler.DefaultProxyCredentials == null && handler.ActivityHeadersPropagator == null);
        Assert.Equal((DecompressionMethods.None, 0, Quick.Connect), (handler.AutomaticDecompression, handler.MaxResponseDrainSize, handler.ConnectTimeout));
        Assert.NotNull(handler.ConnectCallback);
    }

    // ---------------------------------------------------------------- limits

    [Fact]
    public async Task A_body_longer_than_is_read_is_cut_at_the_limit_while_it_is_read()
    {
        var policy = Quick with { MaxResponseBytes = 4096 };
        var pinned = Pinned("booking.read", Get("after", "/bookings", 200, new JsonObject { ["count"] = 1 }));
        var watch = Stopwatch.StartNew();

        // A body that never ends: reading stops at the limit, and the reply is no document.
        await using (var app = new LoopbackApp(_ => Answer.NeverEnding))
        {
            using var transport = new AppHttpTransport(app.Origin, policy);
            var reply = await transport.SendAsync(HttpMethod.Get, "/bookings", null, null, true, Soon, default);
            Assert.Equal((AppHttpResult.Answered, 200, true, 4096), (reply.Result, reply.Status, reply.TooLong, reply.Body.Length));

            var go = await DriveAsync(pinned, app.Origin, policy);
            // The driver's own limit: the field was not looked at. It is not called missing and has not failed, and the go is no whole go.
            Assert.Equal([(AfterStatus, Held), (AfterCount, NotObserved)], Outcomes(go));
            Assert.Equal(("null", false, AppCompletion.Incomplete), (Of(go, AfterCount).Actual, Of(go, AfterCount).Absent, go.Completion));
            Assert.Contains("longer than is read", Exchange(go, "after").Compared.Single(c => c.Id == "json.count").Why);
            Assert.Equal((AppHttpWhy.OverLimit, AppHttpNotJson.TooLong), (Exchange(go, "after").Compared.Single(c => c.Id == "json.count").Reason, Exchange(go, "after").Compared.Single(c => c.Id == "json.count").Rule));
            Assert.Equal((4096L, 1), (Exchange(go, "after").Bytes, Exchange(go, "after").Tries));
        }
        // One that says it is longer is not read at all.
        await using (var app = new LoopbackApp(_ => Answer.Json(200, """{"count":1}""") with { Declared = 4097 }))
        {
            using var transport = new AppHttpTransport(app.Origin, policy);
            var reply = await transport.SendAsync(HttpMethod.Get, "/bookings", null, null, true, Soon, default);
            Assert.Equal((AppHttpResult.Answered, true, 0), (reply.Result, reply.TooLong, reply.Body.Length));
        }
        // And one of exactly the limit is read whole.
        var exact = "{\"count\":1,\"pad\":\"" + new string('x', 4096 - 20) + "\"}";
        await using (var app = new LoopbackApp(_ => Answer.Json(200, exact)))
        {
            var go = await DriveAsync(pinned, app.Origin, policy);
            Assert.Equal((4096, (AfterCount, Held), 4096L), (Encoding.UTF8.GetByteCount(exact), Outcomes(go)[1], Exchange(go, "after").Bytes));
        }
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"Reading to the limit took {watch.Elapsed}.");

        // A body the scenario expects nothing of is not read.
        await using (var app = new LoopbackApp(_ => Answer.NeverEnding))
        {
            var go = await DriveAsync(Pinned("booking.status", Get("after", "/bookings", 200)), app.Origin, policy);
            Assert.Equal([(AfterStatus, Held)], Outcomes(go));
            Assert.Null(Exchange(go, "after").Bytes);
        }
    }

    [Fact]
    public async Task A_body_longer_than_is_sent_is_not_sent()
    {
        await using var app = new FakeBookings().Start();

        var go = await DriveAsync(Contained(), app.Origin, Quick with { MaxRequestBytes = 16 });

        Assert.Equal(0, app.Connections);
        Assert.All(go.Assertions, a => Assert.Equal(NotObserved, a.Outcome));
        Assert.Equal((AppCompletion.Incomplete, (string?)null), (go.Completion, go.Unknown));
        Assert.Equal((AppHttpResult.NotSent, 1), (Exchange(go, "book").Result, Exchange(go, "book").Tries));
        Assert.Contains("at most 16 are sent", go.Why);
    }

    [Fact]
    public async Task Limits_that_bound_nothing_are_refused()
    {
        Assert.Null(AppHttpPolicy.Default.Problem);
        foreach (var unbounded in new[]
        {
            Quick with { Step = Timeout.InfiniteTimeSpan }, Quick with { Step = TimeSpan.Zero }, Quick with { Connect = TimeSpan.FromHours(1) }, Quick with { MaxResponseBytes = int.MaxValue },
            Quick with { MaxResponseBytes = 0 }, Quick with { MaxRequestBytes = 0 }, Quick with { ObservationRetries = 6 }, Quick with { ObservationRetries = -1 }, Quick with { RetryPause = TimeSpan.FromMinutes(1) },
        })
        {
            Assert.NotNull(unbounded.Problem);
            await using var app = new FakeBookings().Start();
            var go = await DriveAsync(Contained(), app.Origin, unbounded);
            Assert.Equal((AppCompletion.Unavailable, 0), (go.Completion, app.Connections));
        }
    }

    [Fact]
    public async Task A_reply_that_does_not_come_in_time_is_not_waited_for_and_is_no_failure()
    {
        // A step of two seconds, short against the wait without end this would be. What is to be seen is a reply that does not come, and never a
        // connection that was not made in time: where a busy computer made one of the two too late, the go is made again with a longer step (InTimeAsync).
        var pinned = Pinned("booking.read", Get("after", "/bookings", 200, new JsonObject { ["count"] = 1 }));
        var watch = new Stopwatch();
        var (app, go, seconds) = await InTimeAsync(() => new LoopbackApp(_ => Answer.Stalled), (to, s) =>
        {
            watch.Restart();
            return DriveAsync(pinned, to.Origin, Within(s) with { ObservationRetries = 1 });
        }, async (to, went) => Exchange(went, "after").Result == AppHttpResult.NoReply && await to.ArrivedAsync(2) == 2);
        watch.Stop();
        await using var _ = app;

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60 + 2 * seconds), $"A step of {seconds} s, asked twice, took {watch.Elapsed}.");
        Assert.All(go.Assertions, a => Assert.Equal(NotObserved, a.Outcome));
        Assert.Equal((AppCompletion.Incomplete, (string?)null), (go.Completion, go.Unknown));
        Assert.Equal((AppHttpResult.NoReply, 2, 2), (Exchange(go, "after").Result, Exchange(go, "after").Tries, await app.ArrivedAsync(2)));
        Assert.Contains($"No reply came within {seconds} s", go.Why);
        // Waited for as long as it says and no less: twice the step, and that is what the step is said to have taken.
        var least = 2 * seconds * 1000 - 100;
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(least) && Exchange(go, "after").DurationMs >= least, $"{watch.Elapsed}; {Exchange(go, "after").DurationMs} ms");
        Assert.Null(Exchange(go, "after").Status);
        Assert.Empty(Exchange(go, "after").Compared);
        // No failure for the judge either, however often it is seen: nothing was found against the change.
        var result = Judged(pinned, go, go);
        Assert.True(result.State == AppFact.Inconclusive, result.Explanation);
        Assert.Empty(result.Findings);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_driver_told_to_stop_ends_at_once(bool changing)
    {
        // A step that would wait a minute for its reply, and a scenario with half an hour.
        var policy = Quick with { Step = TimeSpan.FromSeconds(60) };
        var pinned = changing ? Contained() : Pinned("booking.read", Get("after", "/bookings", 200, new JsonObject { ["count"] = 1 }), Get("again", "/bookings", 200));
        await using var app = new LoopbackApp(_ => Answer.Stalled);
        using var stop = new CancellationTokenSource();
        var driver = new AppHttpDriver(pinned, policy);

        var driving = driver.DriveAsync(Bound(app.Origin), stop.Token);
        Assert.True(await app.ArrivedAsync(1) == 1, "The driver asked nothing of the application.");
        var watch = Stopwatch.StartNew();
        stop.Cancel();
        await driving.WaitAsync(TimeSpan.FromSeconds(40));

        // Against the minute the step would wait: far less, also on a busy computer.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"The driver took {watch.Elapsed} to end once told to stop.");
        var go = driver.Delivery!;
        Assert.Equal(AppCompletion.Interrupted, go.Completion);
        Assert.All(go.Assertions, a => Assert.Equal(NotObserved, a.Outcome));
        Assert.Equal(AppActions.Expected(pinned.Spec).Count, go.Assertions.Count);
        Assert.Equal(1, app.Requests.Count);
        // A booking that was under way when the driver was stopped may have been made: that is said, and nothing more is asked.
        Assert.Equal(changing ? "book" : null, go.Unknown);

        // One told to stop before it began asks nothing.
        var never = new AppHttpDriver(pinned, policy);
        await never.DriveAsync(Bound(app.Origin), stop.Token);
        Assert.Equal((AppCompletion.Interrupted, 1), (never.Delivery!.Completion, app.Requests.Count));
    }

    [Fact]
    public async Task The_scenarios_own_time_bounds_the_whole_go()
    {
        // Two steps that would each wait a minute, in a scenario of three seconds: the first is given what is left, and the second is not begun.
        // Where a busy computer did not make the first connection in that time, the go is made again in a scenario of a longer time (InTimeAsync).
        var watch = new Stopwatch();
        var (app, go, seconds) = await InTimeAsync(() => new LoopbackApp(_ => Answer.Stalled), (to, s) =>
        {
            var written = Written("booking.short", AppIntent.Refactor, Get("after", "/bookings", 200), Get("again", "/bookings", 200));
            written["timeoutSeconds"] = s + 1;
            watch.Restart();
            return DriveAsync(AppJudging.Pinned(written), to.Origin, Quick with { Step = TimeSpan.FromSeconds(60), Connect = TimeSpan.FromSeconds(60), ObservationRetries = 0 });
        });
        watch.Stop();
        await using var _ = app;

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(40 + seconds), $"A scenario of {seconds + 1} seconds took {watch.Elapsed}.");
        Assert.Equal((1, AppCompletion.Incomplete), (await app.ArrivedAsync(1), go.Completion));
        Assert.Equal((AppHttpResult.NoReply, AppHttpResult.NotReached), (Exchange(go, "after").Result, Exchange(go, "again").Result));
        Assert.All(go.Assertions, a => Assert.Equal(NotObserved, a.Outcome));
    }

    // ---------------------------------------------------------------- a reply that is lost

    [Theory]
    [InlineData(Answer.Drop)]
    [InlineData(Answer.Stall)]
    public async Task A_lost_reply_to_a_booking_is_an_unknown_outcome_and_the_booking_is_never_sent_again(string how)
    {
        var pinned = Adjacent();
        // The booking is made and kept, and its reply never arrives: the connection ends, or nothing comes in time.
        // Where nothing comes in time, the time is two seconds; where a busy computer did not make a connection in them, the go is made again with more (InTimeAsync).
        FakeBookings bookings = null!;
        var (app, go, _) = await InTimeAsync(
            () => (bookings = new FakeBookings { Instead = (_, made) => made == null ? null : new Answer(0, null, []) { How = how } }).Start(),
            (to, s) => DriveAsync(pinned, to.Origin, Within(how == Answer.Stall ? s : Math.Max(s, 5))));
        await using var putAway = app;

        // Sent once. Whatever the limits say of asking again, a request that may change something is not asked again.
        Assert.Equal(1, app.Count("POST"));
        Assert.Equal(2, bookings.Rows.Count);
        Assert.Equal(("book", true, AppCompletion.Incomplete), (go.Unknown, go.Again, go.Completion));
        Assert.Contains("whether it did is not known", go.Why);
        Assert.Contains("from a new fixture", go.Why);
        // Nothing is called held and nothing failed: none of it is evidence of the change.
        Assert.Equal(AppActions.Expected(pinned.Spec).Select(x => (x.Step + "/" + x.Id, NotObserved)), Outcomes(go));
        Assert.Equal((AppHttpResult.UnknownOutcome, 1, "POST"), (Exchange(go, "book").Result, Exchange(go, "book").Tries, Exchange(go, "book").Method));
        // What the application kept afterwards was read, once, and is beside the go: two bookings, so this one was made.
        var looked = Exchange(go, "after", inspection: true);
        Assert.Equal((AppHttpResult.Answered, 200, 1), (looked.Result, looked.Status, looked.Tries));
        Assert.Equal(1, app.Count("GET"));
        // Nothing seen in it is in the evidence: there, everything after the booking was not looked at, and the record reads back.
        Assert.All(go.Assertions, a => Assert.Equal("null", a.Actual));
        Assert.Equal(go.Assertions.Count, AppEvidence.Read(Evidence(go, AppJudging.Candidate(), "go-1").ToJson().ToJsonString()).Value!.Assertions.Count(a => a.Outcome == NotObserved));
        Assert.Equal(("2", AssertionOutcome.Held), (looked.Compared.Single(c => c.Id == "json.count").Observed, looked.Compared.Single(c => c.Id == "json.count").Outcome));
        // The booking's id was in the reply that was lost, so the step that reads by it has nothing to ask with.
        Assert.Equal(AppHttpResult.NotSent, Exchange(go, "one", inspection: true).Result);
        Assert.Equal([("POST", "/bookings"), ("GET", "/bookings")], app.Requests.Select(r => (r.Method, r.Target)));
        Assert.True(go.ToJson()["unknownOutcome"]!.GetValue<string>() == "book" && go.ToJson()["again"]!.GetValue<bool>());

        // The judge reads neither a pass nor the change's failure from it, however often it is seen.
        var result = Judged(pinned, go, go);
        Assert.True(result.State == AppFact.Inconclusive, result.Explanation);
        Assert.Empty(result.Findings);
        Assert.False(result.Repair.Eligible);
    }

    [Fact]
    public async Task A_reading_that_got_no_reply_is_asked_again_a_bounded_number_of_times_and_one_that_was_answered_never()
    {
        var pinned = Contained();
        var policy = Quick with { ObservationRetries = 2 };

        // Two readings lost and the third answered: seen, and said to have been asked three times.
        var lost = 0;
        await using (var app = new FakeBookings { Instead = (asked, _) => asked.Method == "GET" && lost++ < 2 ? Answer.Dropped : null }.Start())
        {
            var go = await DriveAsync(pinned, app.Origin, policy);
            Assert.Equal([(BookStatus, Held), (BookCode, Held), (AfterStatus, Held), (AfterCount, Held)], Outcomes(go));
            Assert.Equal((AppCompletion.Complete, 3, 3, 1), (go.Completion, Exchange(go, "after").Tries, app.Count("GET"), app.Count("POST")));
        }
        // Every reading lost: asked three times in all and no more; not looked at, and nothing failed.
        await using (var app = new FakeBookings { Instead = (asked, _) => asked.Method == "GET" ? Answer.Dropped : null }.Start())
        {
            var go = await DriveAsync(pinned, app.Origin, policy);
            Assert.Equal([(BookStatus, Held), (BookCode, Held), (AfterStatus, NotObserved), (AfterCount, NotObserved)], Outcomes(go));
            Assert.Equal((AppCompletion.Incomplete, (string?)null, 3, 3, 1), (go.Completion, go.Unknown, Exchange(go, "after").Tries, app.Count("GET"), app.Count("POST")));
            Assert.True(Judged(pinned, go, go).State == AppFact.Inconclusive);
        }
        // With no asking again allowed, a lost reading is asked once: the client is given no second connection to try again by itself.
        await using (var app = new FakeBookings { Instead = (asked, _) => asked.Method == "GET" ? Answer.Dropped : null }.Start())
        {
            var go = await DriveAsync(pinned, app.Origin, policy with { ObservationRetries = 0 });
            Assert.Equal((AppCompletion.Incomplete, 1, 1, 2), (go.Completion, Exchange(go, "after").Tries, app.Count("GET"), app.Connections));
        }
        // A reading that was answered, however wrongly, was answered: it is not asked again in the hope of something better.
        await using (var app = new FakeBookings { Instead = (asked, _) => asked.Method == "GET" ? Answer.Json(503, """{"code":"busy"}""") : null }.Start())
        {
            var go = await DriveAsync(pinned, app.Origin, policy);
            Assert.Equal([AfterStatus, AfterCount], AppHttpGoes.Failed(go));
            Assert.Equal((AppCompletion.Complete, 1, 1), (go.Completion, Exchange(go, "after").Tries, app.Count("GET")));
        }
        // A booking whose reply is lost is sent once, however often a reading may be asked again.
        await using (var app = new FakeBookings { Instead = (asked, _) => asked.Method == "POST" ? Answer.Dropped : null }.Start())
        {
            var go = await DriveAsync(pinned, app.Origin, policy with { ObservationRetries = 5 });
            Assert.Equal((1, "book"), (app.Count("POST"), go.Unknown));   // refused as an overlap, so nothing was kept; but the driver can't know that
        }
    }

    [Fact]
    public async Task A_reply_whose_body_ends_early_is_seen_as_far_as_its_status_and_no_further()
    {
        var pinned = Contained();
        await using var app = new FakeBookings { Instead = (asked, _) => asked.Method == "GET" ? Answer.Json(200, """{"count":1""") with { How = Answer.Half } : null }.Start();

        var go = await DriveAsync(pinned, app.Origin, Quick with { ObservationRetries = 1 });

        Assert.Equal([(BookStatus, Held), (BookCode, Held), (AfterStatus, Held), (AfterCount, NotObserved)], Outcomes(go));
        // The status was read, so the reading is not asked again; and every request got a status, so the go is whole: it can't pass, and nothing in it failed.
        Assert.Equal((AppCompletion.Complete, AppHttpResult.CutShort, 1, 1), (go.Completion, Exchange(go, "after").Result, Exchange(go, "after").Tries, app.Count("GET")));
        var result = Judged(pinned, go, go);
        Assert.True(result.State == AppFact.Inconclusive, result.Explanation);
    }

    // ---------------------------------------------------------------- how values are compared

    private static async Task<AppHttpDelivery> LookAsync(JsonObject expected, string reply, string contentType = "application/json", AppHttpPolicy? policy = null)
    {
        await using var app = new LoopbackApp(_ => Answer.Of(200, contentType, reply));
        return await DriveAsync(Pinned("booking.look", Get("look", "/thing", 200, expected.DeepClone().AsObject())), app.Origin, policy);
    }

    [Fact]
    public async Task A_field_that_is_missing_is_not_a_field_that_is_null()
    {
        var expected = new JsonObject { ["note"] = null, ["gone"] = new JsonObject { ["absent"] = true } };

        var there = await LookAsync(expected, """{"note":null}""");
        Assert.Equal([("look/status", Held), ("look/json.gone", Held), ("look/json.note", Held)], Outcomes(there));
        Assert.Equal((("null", false), ("null", true)), ((Of(there, "look/json.note").Actual, Of(there, "look/json.note").Absent), (Of(there, "look/json.gone").Actual, Of(there, "look/json.gone").Absent)));

        // Expected as null and missing: failed, and said to be missing.
        var missing = await LookAsync(expected, """{}""");
        Assert.Equal((Failed, "null", true), (Of(missing, "look/json.note").Outcome, Of(missing, "look/json.note").Actual, Of(missing, "look/json.note").Absent));
        Assert.Equal(Held, Of(missing, "look/json.gone").Outcome);

        // Expected to be missing and there as null: failed, and said to be there.
        var nulled = await LookAsync(expected, """{"note":null,"gone":null}""");
        Assert.Equal((Failed, "null", false), (Of(nulled, "look/json.gone").Outcome, Of(nulled, "look/json.gone").Actual, Of(nulled, "look/json.gone").Absent));

        // A body that is no JSON shows no field of it, and does not show that one is missing either: everything expected of it has failed, as no JSON, and nothing is called absent.
        var unread = await LookAsync(expected, """{"note":null}""", "text/plain");
        Assert.Equal([("look/status", Held), ("look/json.gone", Failed), ("look/json.note", Failed)], Outcomes(unread));
        Assert.All(unread.Assertions, a => Assert.False(a.Absent));

        // The judge is given all of it in a form it takes, and has the missing field as a failure of that field.
        foreach (var go in new[] { there, missing, nulled, unread }) Assert.Null(Evidence(go, AppJudging.Candidate(), "go-1").Problem);
        Assert.Contains(AppSays.Absent, Evidence(there, AppJudging.Candidate(), "go-1").Says);
    }

    [Theory]
    [InlineData("1", "1", true, "1")]
    [InlineData("1", "1.0", true, "1")]
    [InlineData("1", "1e0", true, "1")]
    [InlineData("1", "10e-1", true, "1")]
    [InlineData("1", "1.0000000000000000000001", false, "1.0000000000000000000001")]
    [InlineData("1", "\"1\"", false, "\"1\"")]
    [InlineData("1", "true", false, "true")]
    [InlineData("0.1", "0.10", true, "0.1")]
    [InlineData("9007199254740993", "9007199254740993", true, "9007199254740993")]
    [InlineData("9007199254740993", "9007199254740992", false, "9007199254740992")]       // one number to a double, two numbers here
    [InlineData("9007199254740993", "9007199254740993.0", true, "9007199254740993")]
    [InlineData("\"Ab\"", "\"ab\"", false, "\"ab\"")]                                       // texts character for character
    [InlineData("\"ab\"", "\"ab \"", false, "\"ab \"")]
    [InlineData("\"\u00e9\"", "\"e\u0301\"", false, "\"e\u0301\"")]                         // nothing is normalised
    public async Task Numbers_are_compared_by_their_digits_and_texts_character_for_character(string expected, string actual, bool holds, string kept)
    {
        var go = await LookAsync(new JsonObject { ["value"] = JsonNode.Parse(expected) }, $$"""{"value":{{actual}}}""");

        var value = Of(go, "look/json.value");
        Assert.Equal((holds ? Held : Failed, kept, false), (value.Outcome, value.Actual, value.Absent));
        Assert.Null(Evidence(go, AppJudging.Candidate(), "go-1").Problem);
    }

    [Theory]
    [InlineData("1e400")]
    [InlineData("123456789012345678901234567890123456789012345678901234567890")]
    public async Task A_number_a_record_cannot_keep_is_reported_as_not_looked_at(string number)
    {
        var go = await LookAsync(new JsonObject { ["value"] = 1 }, $$"""{"value":{{number}}}""");

        Assert.Equal((NotObserved, "null", false), (Of(go, "look/json.value").Outcome, Of(go, "look/json.value").Actual, Of(go, "look/json.value").Absent));
        Assert.NotNull(Exchange(go, "look").Compared.Single(c => c.Id == "json.value").Why);
        Assert.Equal((AppHttpWhy.TooLargeToKeep, AppCompletion.Incomplete), (Exchange(go, "look").Compared.Single(c => c.Id == "json.value").Reason, go.Completion));
        Assert.Null(Evidence(go, AppJudging.Candidate(), "go-1").Problem);
    }

    [Fact]
    public async Task A_list_is_compared_in_the_order_the_scenario_says_and_in_no_other()
    {
        JsonObject Items(string order) => new() { ["tags"] = new JsonObject { ["items"] = new JsonArray("a", "b"), ["order"] = order } };

        Assert.Equal(Held, Of(await LookAsync(Items("exact"), """{"tags":["a","b"]}"""), "look/json.tags").Outcome);
        Assert.Equal(Failed, Of(await LookAsync(Items("exact"), """{"tags":["b","a"]}"""), "look/json.tags").Outcome);
        Assert.Equal(Held, Of(await LookAsync(Items("any"), """{"tags":["b","a"]}"""), "look/json.tags").Outcome);
        Assert.Equal(Failed, Of(await LookAsync(Items("any"), """{"tags":["b","a","a"]}"""), "look/json.tags").Outcome);
        Assert.Equal("""["b","a"]""", Of(await LookAsync(Items("any"), """{"tags":["b","a"]}"""), "look/json.tags").Actual);
        // A scenario that leaves the order unsaid is not one a driver is ever given, so the driver has no order of its own.
        Assert.NotNull(AppSpecs.Code(Written("booking.look", AppIntent.Refactor, Get("look", "/thing", 200, new JsonObject { ["tags"] = new JsonArray("a", "b") }))));
        Assert.Null(AppSpecs.Code(Written("booking.look", AppIntent.Refactor, Get("look", "/thing", 200, Items("exact")))));
    }

    [Theory]
    [InlineData("application/json", """{"count":1}""", null)]
    [InlineData("application/json; charset=utf-8", """{"count":1}""", null)]
    [InlineData("Application/JSON; charset=\"UTF-8\"", """{"count":1}""", null)]
    [InlineData("application/problem+json", """{"count":1}""", null)]
    [InlineData("application/json", """ {"a":{"b":[{"c":1},{"c":2}]},"b":1} """, null)]
    [InlineData(null, """{"count":1}""", AppHttpNotJson.ContentType)]
    [InlineData("text/html", """{"count":1}""", AppHttpNotJson.ContentType)]
    [InlineData("text/json-ish", """{"count":1}""", AppHttpNotJson.ContentType)]
    [InlineData("application/json; charset=utf-16", """{"count":1}""", AppHttpNotJson.Charset)]
    [InlineData("application/json", "\uFEFF{\"count\":1}", AppHttpNotJson.NotUtf8)]
    [InlineData("application/json", "", AppHttpNotJson.Syntax)]
    [InlineData("application/json", """{"count":1} {"count":2}""", AppHttpNotJson.Syntax)]
    [InlineData("application/json", """{"count":1,}""", AppHttpNotJson.Syntax)]
    [InlineData("application/json", """{"count":1 /* one */}""", AppHttpNotJson.Syntax)]
    [InlineData("application/json", """{'count':1}""", AppHttpNotJson.Syntax)]
    [InlineData("application/json", """{"count":1,"count":1}""", AppHttpNotJson.DuplicateName)]
    [InlineData("application/json", """{"count":1,"\u0063ount":2}""", AppHttpNotJson.DuplicateName)]
    [InlineData("application/json", """{"a":[{"b":{"c":1,"d":2,"c":3}}]}""", AppHttpNotJson.DuplicateName)]
    public void A_body_is_read_as_json_only_when_it_says_it_is_and_is_one_whole_document_with_each_name_once(string? contentType, string body, string? problem)
    {
        using var read = AppHttpJson.Read(contentType, Encoding.UTF8.GetBytes(body), cut: false);

        Assert.Equal((problem, problem == null, problem == null), (read.Problem, read.Document != null, read.Why == null));
        // Why is said in words that quote nothing of the body.
        if (read.Why != null) Assert.DoesNotContain("count", read.Why);

        using var cut = AppHttpJson.Read("application/json", "{\"count\":1}"u8.ToArray(), cut: true);
        Assert.Equal(AppHttpNotJson.TooLong, cut.Problem);
        using var bytes = AppHttpJson.Read("application/json", new byte[] { (byte)'"', 0xC3, 0x28, (byte)'"' }, cut: false);
        Assert.Equal(AppHttpNotJson.NotUtf8, bytes.Problem);
    }

    [Fact]
    public async Task A_long_text_is_kept_as_its_beginning_with_the_length_and_digest_of_the_whole()
    {
        // A text of some thousand characters is kept whole: what it comes to can be worked out again from the record.
        var plain = new string('n', 5000);
        var whole = await LookAsync(new JsonObject { ["note"] = new JsonObject { ["type"] = "string" } }, new JsonObject { ["note"] = plain }.ToJsonString());
        Assert.Equal((Held, 5002, (AppCut?)null), (Of(whole, "look/json.note").Outcome, Of(whole, "look/json.note").Actual.Length, Of(whole, "look/json.note").Cut));

        // Longer than a record keeps of one thing, with characters that are written longer than they are and a pair that may not be split.
        var large = Quick with { MaxResponseBytes = 4 * 1024 * 1024 };
        var text = string.Concat(Enumerable.Range(0, 130000).Select(i => i % 7 == 0 ? "\"" : i % 11 == 0 ? "\\" : i % 13 == 0 ? "\n" : i % 5 == 0 ? "\U0001F600" : "ab\u00e9"));
        var body = new JsonObject { ["note"] = text, ["short"] = "ab" }.ToJsonString();

        var go = await LookAsync(new JsonObject { ["note"] = new JsonObject { ["type"] = "string" }, ["short"] = "ab" }, body, policy: large);

        Assert.True(Canonical.Text(JsonValue.Create(text)).Length > AppEvidence.MaxValue);
        var note = Of(go, "look/json.note");
        Assert.Equal((Held, false), (note.Outcome, note.Absent));
        Assert.InRange(note.Actual.Length, AppCut.LeastKept, FactObject.MaxText);
        var kept = JsonNode.Parse(note.Actual)!.GetValue<string>();
        Assert.StartsWith(kept, text, StringComparison.Ordinal);
        Assert.False(char.IsHighSurrogate(kept[^1]));
        Assert.Equal(new AppCut(text.Length, "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))), note.Cut);
        Assert.Null(Of(go, "look/json.short").Cut);
        Assert.Null(Evidence(go, AppJudging.Candidate(), "go-1").Problem);
        // Every length near the limit comes to a text a record keeps.
        foreach (var fill in new[] { "a", "\"", "\n", "\U0001F600", "\u00e9" })
        {
            // As it is written a quote is two characters and a line break six: so many of each that the whole is at the limit.
            var written = fill == "\"" ? 2 : fill == "\n" ? 6 : fill.Length;
            for (var length = AppEvidence.MaxValue - 20; length < AppEvidence.MaxValue + 20; length++)
            {
                var (actual, cut) = AppHttpCompare.Text(string.Concat(Enumerable.Repeat(fill, length / written)) + "b");
                Assert.True(cut == null ? actual.Length <= AppEvidence.MaxValue && actual.Length > AppEvidence.MaxValue - 30 : actual.Length is >= AppCut.LeastKept and <= FactObject.MaxText, $"{length} of {fill.Length}: {actual.Length}");
            }
        }
        Assert.Null(AppHttpCompare.Text(new string('a', AppEvidence.MaxValue - 2)).Cut);
        Assert.NotNull(AppHttpCompare.Text(new string('a', AppEvidence.MaxValue - 1)).Cut);

        // A list of two thousand items is kept whole.
        var rows = new JsonArray([.. Enumerable.Range(0, 2000).Select(i => (JsonNode)i)]).ToJsonString();
        var some = await LookAsync(new JsonObject { ["rows"] = new JsonObject { ["type"] = "array" } }, $$"""{"rows":{{rows}}}""");
        Assert.Equal((Held, rows), (Of(some, "look/json.rows").Outcome, Of(some, "look/json.rows").Actual));
        // A list too long to keep can't be cut as a text is: it is reported as not looked at, and why is said beside the go.
        var many = await LookAsync(new JsonObject { ["rows"] = new JsonObject { ["type"] = "array" } }, new JsonObject { ["rows"] = new JsonArray([.. Enumerable.Range(0, 60000).Select(i => (JsonNode)i)]) }.ToJsonString(), policy: large);
        Assert.Equal((NotObserved, "null"), (Of(many, "look/json.rows").Outcome, Of(many, "look/json.rows").Actual));
        Assert.NotNull(Exchange(many, "look").Compared.Single(c => c.Id == "json.rows").Why);
    }

    [Fact]
    public async Task A_header_is_compared_as_the_text_it_was_sent_as()
    {
        var pinned = Pinned("booking.made", Post("book", "/bookings", new JsonObject { ["start"] = "2030-01-15T12:00:00Z", ["end"] = "2030-01-15T13:00:00Z" }, 201, headers: new JsonObject { ["Location"] = "/bookings/b-2" }));

        await using (var app = new FakeBookings().Start())
            Assert.Equal([("book/status", Held), ("book/header.location", Held)], Outcomes(await DriveAsync(pinned, app.Origin)));
        await using (var app = new FakeBookings { Instead = (_, made) => made == null ? null : Answer.Json(201, "{}", ("location", "/Bookings/b-2")) }.Start())
        {
            var go = await DriveAsync(pinned, app.Origin);
            Assert.Equal((Failed, "\"/Bookings/b-2\"", false), (Of(go, "book/header.location").Outcome, Of(go, "book/header.location").Actual, Of(go, "book/header.location").Absent));
        }
        await using (var app = new FakeBookings { Instead = (_, made) => made == null ? null : Answer.Json(201, "{}") }.Start())
        {
            var go = await DriveAsync(pinned, app.Origin);
            Assert.Equal((Failed, "null", true), (Of(go, "book/header.location").Outcome, Of(go, "book/header.location").Actual, Of(go, "book/header.location").Absent));
        }
    }

    // ---------------------------------------------------------------- what is kept beside a go, and whose a go is

    [Fact]
    public async Task What_is_kept_beside_a_go_has_no_body_in_it_and_nothing_under_a_secrets_name()
    {
        var pinned = Pinned("booking.signin",
            Post("signin", "/session?from=test", new JsonObject { ["user"] = "ann" }, 200, new JsonObject { ["token"] = new JsonObject { ["type"] = "string" }, ["user"] = "ann", ["note"] = new JsonObject { ["type"] = "string" } }, capture: new JsonObject { ["who"] = "id" }),
            Get("mine", "/users/{who}", 200, new JsonObject { ["id"] = new JsonObject { ["captured"] = "who" } }));
        const string secret = "tok-4f9a8b7c6d5e4f3a2b1c";
        await using var app = new LoopbackApp(asked => asked.Method == "POST"
            ? Answer.Json(200, $$"""{"id":"u-7","user":"ann","token":"{{secret}}","note":"left\u202Eright\u0007","other":"never asked about"}""")
            : Answer.Json(200, """{"id":"u-7","password":"hunter2-hunter2"}"""));

        var go = await DriveAsync(pinned, app.Origin);

        Assert.Empty(AppHttpGoes.Failed(go));
        var kept = go.ToJson().ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        // The method, the path as the scenario wrote it (no query, the name where a value was filled in), how long, and what was compared.
        var (signin, mine) = (Exchange(go, "signin"), Exchange(go, "mine"));
        Assert.Equal(("POST", "/session", AppHttpResult.Answered, 200, 1), (signin.Method, signin.Route, signin.Result, signin.Status, signin.Tries));
        Assert.Equal(("GET", "/users/{who}"), (mine.Method, mine.Route));
        Assert.True(signin.DurationMs >= 0 && signin.Bytes > 0);
        Assert.Equal(["capture.who", "status", "json.note", "json.token", "json.user"], signin.Compared.Select(c => c.Id));
        Assert.Equal(("\"ann\"", "\"ann\"", Held), (signin.Compared[4].Expected, signin.Compared[4].Observed, signin.Compared[4].Outcome));
        // What stands under a name that says a secret is not shown, here or anywhere in what is kept.
        Assert.StartsWith("\"(not shown #", signin.Compared[3].Observed);
        Assert.DoesNotContain(secret, kept);
        Assert.DoesNotContain("hunter2", kept);
        Assert.DoesNotContain("never asked about", kept);
        // A character that changes how a line reads is written out and never left to act.
        Assert.DoesNotContain('\u202E', kept);
        Assert.DoesNotContain('\u0007', kept);
        Assert.Contains("u202E", signin.Compared[2].Observed);
        // The evidence itself holds the value compared, as the judge needs it; that is the record's, kept by its own rules.
        Assert.Equal("\"u-7\"", Of(go, "signin/capture.who").Actual);
        // Beside the go, what a step kept is written as its name, where it is kept and where it is compared with; and the whole of it reads as JSON with every exchange in it.
        Assert.Equal(("{who}", "{who}"), (signin.Compared[0].Observed, mine.Compared.Single(c => c.Id == "json.id").Observed));
        var written = JsonNode.Parse(kept)!;
        Assert.Equal(2, written["exchanges"]!.AsArray().Count);
        Assert.Equal(["step", "method", "route", "given", "result", "tries", "durationMs", "status", "bytes", "why", "inspection", "comparedLeftOut", "compared"], written["exchanges"]![0]!.AsObject().Select(p => p.Key));
        Assert.DoesNotContain("\"body\"", written["exchanges"]![1]!.ToJsonString());
    }

    [Fact]
    public async Task A_driver_is_one_gos_and_every_go_starts_from_a_fixture_of_its_own()
    {
        var pinned = Adjacent();
        await using var app = new FakeBookings().Start();
        var driver = new AppHttpDriver(pinned, Quick);
        Assert.Null(driver.Delivery);

        await driver.DriveAsync(Bound(app.Origin), default);
        var first = driver.Delivery!;

        // Asked again, it drives nothing: the booking would be made a second time in the same bookings.
        await Assert.ThrowsAsync<InvalidOperationException>(() => driver.DriveAsync(Bound(app.Origin), default));
        Assert.Equal((1, 3), (app.Count("POST"), app.Requests.Count));
        Assert.Same(first, driver.Delivery);

        // A second go against the same bookings, by a new driver, shows why: what it reads is what the first left.
        var stale = await DriveAsync(pinned, app.Origin);
        Assert.Contains(BookStatus, AppHttpGoes.Failed(stale));
        // And against bookings of its own it is the first go over again.
        await using var fresh = new FakeBookings().Start();
        Assert.Equal(Outcomes(first), Outcomes(await DriveAsync(pinned, fresh.Origin)));
    }

    [Fact]
    public async Task A_scenario_that_is_not_the_http_drivers_or_not_approved_is_not_driven()
    {
        await using var app = new FakeBookings().Start();
        var approved = Contained();
        var page = AppJudging.Pinned(AppSpecs.Page());
        // Pinned and approved by nobody; approved for another version of the driver; and never pinned at all.
        var unapproved = approved with { Spec = approved.Spec with { Authority = null } };

        foreach (var pinned in new[] { page, unapproved, approved with { Spec = approved.Spec with { DriverVersion = AppHttpDriver.Version + 1 } }, approved with { Spec = approved.Spec with { ProfileVersion = null, DriverVersion = null } } })
        {
            var go = await DriveAsync(pinned, app.Origin);
            Assert.Equal((AppCompletion.Unavailable, 0), (go.Completion, app.Connections));
            Assert.DoesNotContain(go.Assertions, a => a.Outcome != NotObserved);
            Assert.False(string.IsNullOrWhiteSpace(go.Why));
        }
    }

    [Fact]
    public async Task What_the_host_says_of_how_a_go_ended_stands_over_what_the_driver_says()
    {
        var pinned = Contained();
        await using var app = new FakeBookings().Start();
        var go = await DriveAsync(pinned, app.Origin);
        var target = AppJudging.Candidate();
        var observed = new AppObserved(AppJudging.Started("go-1"), AppJudging.Built(target.Commit, "go-1"));

        var whole = go.Evidence(target, "evidence-1", "go-1", observed, AppCompletion.Complete, AppCleanup.Complete, AppJudging.At);
        Assert.Equal((AppCompletion.Complete, AppCleanup.Complete, "go-1", observed, pinned.Spec.Digest, pinned.Environment, AppDriverName.Http, AppHttpDriver.Version),
            (whole.Completion, whole.Cleanup, whole.InvocationId, whole.Observed, whole.Spec, whole.Environment, whole.Driver, whole.DriverVersion));
        Assert.Equal((target.RunId, target.TaskId, target.AttemptId, target.Purpose, target.Commit, target.Tree, target.Base), (whole.RunId, whole.TaskId, whole.AttemptId, whole.Purpose, whole.Commit, whole.Tree, whole.Base));
        Assert.Equal(go.Assertions, whole.Assertions);
        Assert.Null(whole.Problem);
        // The session was cut short, or was not put away: that is how the go ended, whatever the driver saw.
        var cut = go.Evidence(target, "evidence-1", "go-1", observed, AppCompletion.Interrupted, AppCleanup.Uncertain, AppJudging.At);
        Assert.Equal((AppCompletion.Interrupted, AppCleanup.Uncertain), (cut.Completion, cut.Cleanup));
    }
}
