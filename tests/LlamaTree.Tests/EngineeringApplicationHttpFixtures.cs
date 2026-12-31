using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Tests;

/// <summary>
/// An application for the HTTP driver's tests: a real server on 127.0.0.1, on a port of the system's choosing, in
/// this process. It reads each request off its socket itself and answers what a test says, so it can also do what
/// no well-behaved server does: end a connection with no reply, never answer, send a body without end, or send
/// half of one. Everything it was asked is kept, as it came over the wire.
/// </summary>
internal sealed class LoopbackApp : IAsyncDisposable
{
    /// <summary>One request as it arrived: the method, what was asked for, each header line, and the body.</summary>
    public sealed record Asked(string Method, string Target, IReadOnlyList<KeyValuePair<string, string>> Headers, string Body)
    {
        public string? Header(string name) => Headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).FirstOrDefault();
    }

    /// <summary>How a request is answered.</summary>
    public sealed record Answer(int Status, string? ContentType, byte[] Body)
    {
        public const string Whole = "whole", Drop = "drop", Stall = "stall", Endless = "endless", Half = "half", Raw = "raw";
        /// <summary>
        /// What becomes of the connection after bytes written as they are (<see cref="Wire"/>): closed in good order,
        /// or left open with nothing more sent. A connection that is torn down is not offered: whether the client
        /// had read what was written before it would be a matter of which was faster, and a reply that says more
        /// is to come and then ends shows a body cut short without that.
        /// </summary>
        public const string Close = "close", Open = "open";

        /// <summary>Whole: the reply as it is. Drop: the connection is ended with nothing sent. Stall: nothing is ever sent. Endless: a body that never ends. Half: less of the body than was said.</summary>
        public string How { get; init; } = Whole;
        public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];
        /// <summary>The length the reply says its body has, where that is not the body's own.</summary>
        public long? Declared { get; init; }
        /// <summary>For <see cref="Raw"/>: what becomes of the connection once <see cref="Body"/> was written, which is then everything that is sent, status line and headers included.</summary>
        public string Then { get; init; } = Close;

        /// <summary>A reply written byte for byte as the test says, with nothing added: for what no well-behaved server sends.</summary>
        public static Answer Wire(string all, string then = Close) => new(0, null, Encoding.Latin1.GetBytes(all)) { How = Raw, Then = then };

        public static Answer Wire(byte[] all, string then = Close) => new(0, null, all) { How = Raw, Then = then };

        public static Answer Json(int status, string body, params (string Name, string Value)[] headers) =>
            new(status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(body)) { Headers = [.. headers.Select(h => KeyValuePair.Create(h.Name, h.Value))] };

        public static Answer Of(int status, string? contentType, string body) => new(status, contentType, Encoding.UTF8.GetBytes(body));

        public static readonly Answer Dropped = new(0, null, []) { How = Drop }, Stalled = new(0, null, []) { How = Stall }, NeverEnding = new(200, "application/json", []) { How = Endless };
    }

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly Func<Asked, Answer> answer;
    private readonly List<Asked> requests = [];
    private readonly List<Task> serving = [];
    private readonly Task accepting;
    private long written;
    private int connections;

    public LoopbackApp(Func<Asked, Answer> answer)
    {
        this.answer = answer;
        listener.Start();
        accepting = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(stop.Token); }
                // InvalidOperationException: the listener was stopped between the look at the token above and this call, and says it is not listening.
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException or InvalidOperationException) { break; }
                Interlocked.Increment(ref connections);
                lock (serving) serving.Add(Task.Run(() => ServeAsync(client)));
            }
        });
    }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public Uri Origin => new($"http://127.0.0.1:{Port}/");

    /// <summary>Every request that arrived whole, in the order it arrived.</summary>
    public IReadOnlyList<Asked> Requests { get { lock (requests) return [.. requests]; } }

    public int Count(string method) => Requests.Count(r => r.Method == method);

    /// <summary>
    /// Waits, for a bounded time, until <paramref name="count"/> requests have arrived whole. A request a client
    /// gave up on has left the client and may not have been read here yet: on a busy computer that takes a moment,
    /// and a test that counts what arrived asks this first, so that it counts what was sent and not how fast this was.
    /// </summary>
    public async Task<int> ArrivedAsync(int count)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (Requests.Count < count && waited.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(10);
        return Requests.Count;
    }

    /// <summary>
    /// How many connections were made to it, whatever came over them, as far as it has taken them up: a connection
    /// is made when the system takes it, and counted here a moment later, when this takes it from the system. One
    /// that carried a request that was answered has been counted; one that carried nothing may not have been yet
    /// (<see cref="ConnectedAsync"/>).
    /// </summary>
    public int Connections => Volatile.Read(ref connections);

    /// <summary>Waits, for a bounded time, until <paramref name="count"/> connections have been taken up and counted: asked after a connection that carried no request, before anything is counted from there.</summary>
    public async Task<int> ConnectedAsync(int count)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (Connections < count && waited.Elapsed < TimeSpan.FromSeconds(30)) await Task.Delay(10);
        return Connections;
    }

    /// <summary>How many bytes of bodies without end it got rid of.</summary>
    public long Written => Interlocked.Read(ref written);

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                if (await ReadAsync(stream) is not { } asked) return;
                Answer reply;
                lock (requests)
                {
                    requests.Add(asked);
                    reply = answer(asked);
                }
                switch (reply.How)
                {
                    case Answer.Drop:
                        client.Client.LingerState = new LingerOption(true, 0);   // ended at once, as a process that fell over ends its connections
                        return;
                    case Answer.Stall:
                        await Task.Delay(Timeout.Infinite, stop.Token);
                        return;
                    case Answer.Raw:
                        await stream.WriteAsync(reply.Body, stop.Token);
                        await stream.FlushAsync(stop.Token);
                        if (reply.Then == Answer.Open) await Task.Delay(Timeout.Infinite, stop.Token);
                        client.Client.Shutdown(SocketShutdown.Send);
                        using (var brief = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                        {
                            brief.CancelAfter(TimeSpan.FromSeconds(2));
                            while (await stream.ReadAsync(new byte[1024], brief.Token) > 0) { }
                        }
                        return;
                    case Answer.Endless:
                        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {reply.Status} OK\r\nContent-Type: {reply.ContentType}\r\nConnection: close\r\n\r\n"), stop.Token);
                        var more = Encoding.ASCII.GetBytes("[" + string.Concat(Enumerable.Repeat("1,", 8 * 1024)));
                        while (Interlocked.Read(ref written) < 512L * 1024 * 1024)
                        {
                            await stream.WriteAsync(more, stop.Token);
                            Interlocked.Add(ref written, more.Length);
                        }
                        return;
                }
                var head = new StringBuilder($"HTTP/1.1 {reply.Status} Said\r\n");
                if (reply.ContentType != null) head.Append($"Content-Type: {reply.ContentType}\r\n");
                foreach (var (name, value) in reply.Headers) head.Append($"{name}: {value}\r\n");
                head.Append($"Content-Length: {reply.Declared ?? (reply.How == Answer.Half ? reply.Body.Length + 100 : reply.Body.Length)}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), stop.Token);
                await stream.WriteAsync(reply.Body, stop.Token);
                await stream.FlushAsync(stop.Token);
                client.Client.Shutdown(SocketShutdown.Send);
                // Until the other end has closed, so that nothing sent is lost with the connection; a moment at most.
                using var soon = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                soon.CancelAfter(TimeSpan.FromSeconds(2));
                while (await stream.ReadAsync(new byte[1024], soon.Token) > 0) { }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException) { }
    }

    private async Task<Asked?> ReadAsync(NetworkStream stream)
    {
        var got = new List<byte>();
        var buffer = new byte[8192];
        int end;
        while ((end = HeadEnd(got)) < 0)
        {
            var n = await stream.ReadAsync(buffer, stop.Token);
            if (n == 0) return null;
            got.AddRange(buffer.AsSpan(0, n));
        }
        var lines = Encoding.ASCII.GetString([.. got.Take(end)]).Split("\r\n");
        var first = lines[0].Split(' ');
        var headers = lines.Skip(1).Where(l => l.Contains(':')).Select(l => KeyValuePair.Create(l[..l.IndexOf(':')].Trim(), l[(l.IndexOf(':') + 1)..].Trim())).ToList();
        var length = headers.Where(h => h.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)).Select(h => int.Parse(h.Value)).FirstOrDefault();
        var body = got.Skip(end + 4).ToList();
        while (body.Count < length)
        {
            var n = await stream.ReadAsync(buffer, stop.Token);
            if (n == 0) return null;
            body.AddRange(buffer.AsSpan(0, n));
        }
        return new Asked(first[0], first.Length > 1 ? first[1] : "", headers, Encoding.UTF8.GetString([.. body]));
    }

    private static int HeadEnd(List<byte> got)
    {
        for (var i = 0; i + 3 < got.Count; i++)
            if (got[i] == '\r' && got[i + 1] == '\n' && got[i + 2] == '\r' && got[i + 3] == '\n') return i;
        return -1;
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        listener.Stop();
        await accepting;
        Task[] all;
        lock (serving) all = [.. serving];
        await Task.WhenAll(all);
        stop.Dispose();
    }
}

/// <summary>
/// Bookings kept in memory behind a <see cref="LoopbackApp"/>, by the sample's rule: two bookings may touch and may
/// not share any time. It starts from the seed, one booking from 09:00 to 12:00, every time one is made: a fixture
/// of its own for every go. A test gives it the fault it is to have.
/// </summary>
internal sealed class FakeBookings
{
    public List<(string Id, string Start, string End)> Rows { get; } = [("b-1", "2030-01-15T09:00:00Z", "2030-01-15T12:00:00Z")];

    /// <summary>How many times a booking that is accepted is kept: 1 as it should be, 2 for a row twice over, 0 for none.</summary>
    public int Kept { get; init; } = 1;

    /// <summary>What answers in place of the bookings, where it answers at all: a fault. It is asked after a booking was kept (<paramref name="made"/>: its id), so a fault can lose the reply to a booking that was made.</summary>
    public Func<LoopbackApp.Asked, string?, LoopbackApp.Answer?>? Instead { get; init; }

    private static JsonObject Row((string Id, string Start, string End) r) => new() { ["id"] = r.Id, ["start"] = r.Start, ["end"] = r.End };

    public LoopbackApp.Answer Answer(LoopbackApp.Asked asked)
    {
        var path = asked.Target.Split('?')[0];
        if (asked.Method == "POST" && path == "/bookings")
        {
            using var body = JsonDocument.Parse(asked.Body);
            var (start, end) = (body.RootElement.GetProperty("start").GetString()!, body.RootElement.GetProperty("end").GetString()!);
            if (string.CompareOrdinal(end, start) <= 0) return Instead?.Invoke(asked, null) ?? LoopbackApp.Answer.Json(400, """{"code":"invalid"}""");
            if (Rows.Any(r => string.CompareOrdinal(start, r.End) < 0 && string.CompareOrdinal(r.Start, end) < 0)) return Instead?.Invoke(asked, null) ?? LoopbackApp.Answer.Json(409, """{"code":"overlap"}""");
            var made = (Id: "b-" + (Rows.Count + 1), start, end);
            for (var i = 0; i < Kept; i++) Rows.Add(made);
            return Instead?.Invoke(asked, made.Id) ?? LoopbackApp.Answer.Json(201, Row(made).ToJsonString(), ("Location", "/bookings/" + made.Id));
        }
        if (Instead?.Invoke(asked, null) is { } other) return other;
        if (asked.Method == "GET" && path == "/bookings")
            return LoopbackApp.Answer.Json(200, new JsonObject { ["count"] = Rows.Count, ["bookings"] = new JsonArray([.. Rows.Select(r => (JsonNode)Row(r))]) }.ToJsonString());
        if (asked.Method == "GET" && path.StartsWith("/bookings/", StringComparison.Ordinal))
            return Rows.Where(r => r.Id == path["/bookings/".Length..]).Select(r => LoopbackApp.Answer.Json(200, Row(r).ToJsonString())).FirstOrDefault() ?? LoopbackApp.Answer.Json(404, """{"code":"notFound"}""");
        return LoopbackApp.Answer.Json(404, """{"code":"notFound"}""");
    }

    public LoopbackApp Start() => new(Answer);
}

/// <summary>What the tests of the HTTP driver share: scenarios for it, a go of it against an address, and what the judge makes of what it delivered.</summary>
internal static class AppHttpGoes
{
    /// <summary>The driver's limits made short for tests, so that a wait that has to run out runs out soon.</summary>
    public static readonly AppHttpPolicy Quick = AppHttpPolicy.Default with { Step = TimeSpan.FromSeconds(5), RetryPause = TimeSpan.FromMilliseconds(20) };

    /// <summary>A scenario for the HTTP driver as a person writes it, for a test to change something in.</summary>
    public static JsonObject Written(string id, string intent, params JsonObject[] steps) => new()
    {
        ["schema"] = 1, ["id"] = id, ["version"] = 1, ["intent"] = intent, ["required"] = true, ["profile"] = AppJudging.Profile, ["driver"] = "http",
        ["fixture"] = BookingSample.Seed, ["timeoutSeconds"] = 30, ["steps"] = new JsonArray([.. steps]),
    };

    public static JsonObject Get(string id, string path, int status, JsonObject? json = null)
    {
        var expect = new JsonObject { ["status"] = status };
        if (json != null) expect["json"] = json;
        return new JsonObject { ["id"] = id, ["action"] = "getJson", ["path"] = path, ["expect"] = expect };
    }

    public static JsonObject Post(string id, string path, JsonObject body, int status, JsonObject? json = null, JsonObject? capture = null, JsonObject? headers = null)
    {
        var expect = new JsonObject { ["status"] = status };
        if (json != null) expect["json"] = json;
        if (headers != null) expect["headers"] = headers;
        var step = new JsonObject { ["id"] = id, ["action"] = "postJson", ["path"] = path, ["body"] = body, ["expect"] = expect };
        if (capture != null) step["capture"] = capture;
        return step;
    }

    /// <summary>Any steps as a scenario of their own, pinned and approved.</summary>
    public static AppPinned Pinned(string id, params JsonObject[] steps) => AppJudging.Pinned(Written(id, AppIntent.Refactor, steps));

    /// <summary>A booking inside the seed's: refused as an overlap, and still one booking when the bookings are read again.</summary>
    public static AppPinned Contained() => AppJudging.Pinned(Written("booking.contained", AppIntent.BugFix,
        Post("book", "/bookings", new JsonObject { ["start"] = "2030-01-15T10:00:00Z", ["end"] = "2030-01-15T11:00:00Z" }, 409, new JsonObject { ["code"] = "overlap" }),
        Get("after", "/bookings", 200, new JsonObject { ["count"] = 1 })));

    /// <summary>
    /// A booking that begins as the seed's ends: accepted, its id kept; then read by that id; then the bookings
    /// read again, which are two, exactly one of them with that id.
    /// </summary>
    public static AppPinned Adjacent(string start = "2030-01-15T12:00:00Z", string end = "2030-01-15T13:00:00Z") => AppJudging.Pinned(Written("booking.adjacent", AppIntent.Refactor,
        Post("book", "/bookings", new JsonObject { ["start"] = start, ["end"] = end }, 201, capture: new JsonObject { ["id"] = "id" }),
        Get("one", "/bookings/{id}", 200, new JsonObject { ["id"] = new JsonObject { ["captured"] = "id" }, ["start"] = start }),
        Get("after", "/bookings", 200, new JsonObject
        {
            ["count"] = 2, ["bookings"] = new JsonObject { ["type"] = "array", ["count"] = 1, ["where"] = new JsonObject { ["id"] = new JsonObject { ["captured"] = "id" } } },
        })));

    /// <summary>
    /// The adjacent booking with everything a scenario can say of it: the booking read by its id has the times that
    /// were asked for; the bookings read again are two by the list's own length, and not only by what the
    /// application says their number is; exactly one of them has the id that was given, with those times; and the
    /// seed's booking is still there, once, as it was.
    /// </summary>
    public static AppPinned AdjacentTight(string start = "2030-01-15T12:00:00Z", string end = "2030-01-15T13:00:00Z") => AppJudging.Pinned(Written("booking.adjacent", AppIntent.Refactor, TightSteps(start, end, 2, 1)));

    public const string SeedStart = "2030-01-15T09:00:00Z", SeedEnd = "2030-01-15T12:00:00Z";

    /// <summary>The steps of a booking that is to be made, tightly: <paramref name="count"/> bookings afterwards, <paramref name="found"/> of them the new one.</summary>
    public static JsonObject[] TightSteps(string start, string end, int count, int found) =>
    [
        Post("book", "/bookings", new JsonObject { ["start"] = start, ["end"] = end }, 201, capture: new JsonObject { ["id"] = "id" }),
        Get("one", "/bookings/{id}", 200, new JsonObject { ["id"] = new JsonObject { ["captured"] = "id" }, ["start"] = start, ["end"] = end }),
        Get("after", "/bookings", 200, new JsonObject
        {
            ["count"] = count,
            ["bookings"] = new JsonObject { ["type"] = "array", ["count"] = found, ["where"] = new JsonObject { ["id"] = new JsonObject { ["captured"] = "id" }, ["start"] = start, ["end"] = end } },
        }),
        // The same list read again for what one reading can't be asked twice about: a field is expected in one way in a step.
        Get("length", "/bookings", 200, new JsonObject { ["bookings"] = new JsonObject { ["type"] = "array", ["count"] = count } }),
        Get("ids", "/bookings", 200, new JsonObject { ["bookings"] = new JsonObject { ["type"] = "array", ["count"] = found, ["where"] = new JsonObject { ["id"] = new JsonObject { ["captured"] = "id" } } } }),
        Get("seed", "/bookings", 200, new JsonObject { ["bookings"] = new JsonObject { ["type"] = "array", ["count"] = 1, ["where"] = new JsonObject { ["start"] = SeedStart, ["end"] = SeedEnd } } }),
    ];

    /// <summary>What a session gives its driver, as far as a driver of a service is given anything: where the application answers.</summary>
    public static AppBound Bound(Uri? origin, string go = "go-1") =>
        new(origin, go, null, null, "", new Dictionary<string, string>(), _ => false, _ => { }) { StopWithin = TimeSpan.FromSeconds(10) };

    /// <summary>
    /// A go for a test in which a short time is to run out, or to be enough, once a request was made. On a computer
    /// too busy to make a loopback connection within that time, what such a go sees is a connection that was not
    /// made, which is not what the test is about and would fail it for the computer's sake. So the go is made with
    /// two seconds first and, only where <paramref name="made"/> says the connection was not made in them (by
    /// default: a request of the go was not connected), again from the start, against a new application, with six
    /// and then with twenty. The last is taken as it is, so that a driver that is wrong still fails the test.
    /// The application is the caller's to put away.
    /// </summary>
    public static async Task<(LoopbackApp App, AppHttpDelivery Go, int Seconds)> InTimeAsync(Func<LoopbackApp> start, Func<LoopbackApp, int, Task<AppHttpDelivery>> drive, Func<LoopbackApp, AppHttpDelivery, Task<bool>>? made = null)
    {
        int[] patience = [2, 6, 20];
        foreach (var seconds in patience)
        {
            var app = start();
            try
            {
                var go = await drive(app, seconds);
                if (seconds == patience[^1] || (made != null ? await made(app, go) : go.Exchanges.All(e => e.Result != AppHttpResult.Unreached))) return (app, go, seconds);
            }
            catch
            {
                await app.DisposeAsync();
                throw;
            }
            await app.DisposeAsync();
        }
        throw new InvalidOperationException("No go was made.");
    }

    /// <summary>The limits of a go made by <see cref="InTimeAsync"/>: a step and a connection of that many seconds.</summary>
    public static AppHttpPolicy Within(int seconds) => Quick with { Step = TimeSpan.FromSeconds(seconds), Connect = TimeSpan.FromSeconds(seconds) };

    /// <summary>One go of a new driver against <paramref name="origin"/>, and what it delivered.</summary>
    public static async Task<AppHttpDelivery> DriveAsync(AppPinned pinned, Uri? origin, AppHttpPolicy? policy = null, CancellationToken ct = default)
    {
        var driver = new AppHttpDriver(pinned, policy ?? Quick);
        await driver.DriveAsync(Bound(origin), ct);
        return ReadBack(driver.Delivery ?? throw new InvalidOperationException("The driver ended and delivered nothing."));
    }

    /// <summary>
    /// Held of every delivery in these tests, whatever the application did: the evidence made of it has no problem
    /// of its own, and written out and read again by the record's strict reader it is the same record. And what is
    /// kept beside the go can be written out.
    /// </summary>
    public static AppHttpDelivery ReadBack(AppHttpDelivery delivery)
    {
        // A scenario that was never pinned has no versions to write a record of it with: no go of it is anyone's evidence, and the driver drives none.
        if (delivery.Pinned.Spec is { ProfileVersion: null } or { DriverVersion: null } or { FixtureVersion: null }) return delivery;
        var evidence = Evidence(delivery, AppJudging.Candidate(), "go-1");
        Assert.True(evidence.Problem == null, $"The evidence of a go has a problem: {evidence.Problem}");
        var written = evidence.ToJson().ToJsonString();
        var read = AppEvidence.Read(written);
        Assert.True(read.Value != null, $"The evidence of a go is refused when it is read back: {read.Problem}: {read.Why}");
        Assert.Equal(written, read.Value.ToJson().ToJsonString());
        Assert.Equal(delivery.Assertions.Count, read.Value.Assertions.Count);
        Assert.NotNull(JsonNode.Parse(delivery.ToJson().ToJsonString()));
        return delivery;
    }

    /// <summary>What the scenario expects, by "step/assertion", each with how it came out.</summary>
    public static IReadOnlyList<(string Name, string Outcome)> Outcomes(AppHttpDelivery delivery) => [.. delivery.Assertions.Select(a => (a.Step + "/" + a.Id, a.Outcome))];

    public static IReadOnlyList<string> Failed(AppHttpDelivery delivery) => [.. delivery.Assertions.Where(a => a.Outcome == AssertionOutcome.Failed).Select(a => a.Step + "/" + a.Id)];

    public static AppAssertion Of(AppHttpDelivery delivery, string name) => delivery.Assertions.Single(a => a.Step + "/" + a.Id == name);

    public static AppHttpExchange Exchange(AppHttpDelivery delivery, string step, bool inspection = false) => delivery.Exchanges.Single(e => e.Step == step && e.Inspection == inspection);

    /// <summary>
    /// The evidence of a go that no session ran: what the driver delivered, with what a host would say of the go
    /// said for it as the judge's own tests say it (a build and a process of that go's own, everything put away).
    /// </summary>
    public static AppEvidence Evidence(AppHttpDelivery delivery, AppTarget target, string go) =>
        delivery.Evidence(target, "evidence-" + go, go, new AppObserved(AppJudging.Started(go), AppJudging.Built(target.Commit, go)), AppCompletion.Complete, AppCleanup.Complete, AppJudging.At);

    /// <summary>What the judge makes of goes of one scenario at a candidate, each delivered by a driver.</summary>
    public static AppScenarioResult Judged(AppPinned pinned, params AppHttpDelivery[] goes) => Judged(pinned, goes, null);

    /// <summary>The same, with what drivers delivered for the commit the run started from (<paramref name="before"/>), in goes of their own.</summary>
    public static AppScenarioResult Judged(AppPinned pinned, AppHttpDelivery[] goes, AppHttpDelivery[]? before)
    {
        var target = AppJudging.Candidate();
        var evidence = goes.Select((d, i) => Evidence(d, target, "go-" + (i + 1))).ToList();
        var earlier = before?.Select((d, i) => Evidence(d, AppJudging.Starting(), "base-" + (i + 1))).ToList();
        Assert.All(evidence.Concat(earlier ?? []), e => Assert.Null(e.Problem));
        Assert.All(evidence.Concat(earlier ?? []), e => Assert.NotNull(AppEvidence.Read(e.ToJson().ToJsonString()).Value));
        return AppJudging.Only(AppJudging.Judge(pinned, target, evidence, earlier));
    }
}
