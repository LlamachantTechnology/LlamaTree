using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// The limits the HTTP driver keeps to, whatever a scenario or an application does. A scenario can make a step's
/// time shorter or longer (<c>timeoutSeconds</c>, within its own), and nothing else here.
/// </summary>
/// <param name="Connect">How long a connection may take to be made.</param>
/// <param name="Step">How long one request may take, from its start to the end of its reply, where the step doesn't say.</param>
/// <param name="MaxRequestBytes">The longest body that is sent. A step whose body is longer is not sent.</param>
/// <param name="MaxResponseBytes">The most of a reply's body that is read. Reading stops there, while it is read: a longer body is never held.</param>
/// <param name="MaxHeaderKilobytes">The most of a reply's headers that is read, in kilobytes.</param>
/// <param name="ObservationRetries">How many more times a request that only looks (<see cref="AppAction.Changes"/> false) is asked when no whole reply came. 0: never again. A request that may change something is never asked twice, whatever this says.</param>
/// <param name="RetryPause">How long is waited before such a request is asked again.</param>
internal sealed record AppHttpPolicy(TimeSpan Connect, TimeSpan Step, int MaxRequestBytes, int MaxResponseBytes, int MaxHeaderKilobytes, int ObservationRetries, TimeSpan RetryPause)
{
    public static AppHttpPolicy Default { get; } = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), 64 * 1024, 1024 * 1024, 64, 2, TimeSpan.FromMilliseconds(200));

    /// <summary>The most times an observation is ever asked again, and the most of a reply that is ever read.</summary>
    public const int MostRetries = 5, MostResponseBytes = 16 * 1024 * 1024;

    /// <summary>What keeps these from being limits, in words; null when they are.</summary>
    public string? Problem =>
        Connect <= TimeSpan.Zero || Step <= TimeSpan.Zero || Connect > TimeSpan.FromMinutes(1) || Step > TimeSpan.FromSeconds(AppSpec.MaxTimeoutSeconds) ? "A connection and a step each have a time, and it is not without end."
        : MaxRequestBytes <= 0 || MaxResponseBytes <= 0 || MaxResponseBytes > MostResponseBytes || MaxHeaderKilobytes is <= 0 or > 1024 ? "What is sent and what is read each have a size that is bounded."
        : ObservationRetries is < 0 or > MostRetries || RetryPause < TimeSpan.Zero || RetryPause > TimeSpan.FromSeconds(10) ? $"An observation is asked again at most {MostRetries} times, after a pause of at most ten seconds."
        : null;
}

/// <summary>What one request came to, apart from anything the reply said.</summary>
internal static class AppHttpResult
{
    /// <summary>A status came back, with as much of the body as is read.</summary>
    public const string Answered = "answered";
    /// <summary>A status came back and the body did not come whole: the connection ended, or the step's time did.</summary>
    public const string CutShort = "cutShort";
    /// <summary>The request was refused here, before a connection was asked for: its path leads elsewhere, what was captured is no part of a path, or its body is longer than is sent.</summary>
    public const string NotSent = "notSent";
    /// <summary>No connection was made: nothing of the request left this process.</summary>
    public const string Unreached = "unreached";
    /// <summary>A connection was made and no status came back: no reply in time, or the connection ended first. The request may have arrived.</summary>
    public const string NoReply = "noReply";
    /// <summary>
    /// <see cref="NoReply"/> of a request that may change what the application keeps: whether it did is not known.
    /// It is never sent again. What it would have shown is reported as not looked at, the go ends there as
    /// incomplete, and what the application then kept is read once and kept beside the go, not as evidence.
    /// </summary>
    public const string UnknownOutcome = "unknownOutcome";
    /// <summary>The driver was told to stop while the request was under way.</summary>
    public const string Stopped = "stopped";
    /// <summary>The go had ended before this step.</summary>
    public const string NotReached = "notReached";
}

/// <summary>What <see cref="AppHttpTransport.SendAsync"/> came to.</summary>
/// <param name="Result">An <see cref="AppHttpResult"/>.</param>
/// <param name="Code">For a request that was not sent: the code it was refused under (an <see cref="AppRefused"/>, or <see cref="AppHttpTransport.BodyTooLong"/>).</param>
/// <param name="Why">Where no whole reply came: why, in the driver's own words. Nothing the application sent is quoted in it.</param>
/// <param name="Headers">The reply's headers as they were sent, each name once, several lines of one name joined with ", ".</param>
/// <param name="Body">As much of the body as was read: never more than <see cref="AppHttpPolicy.MaxResponseBytes"/>.</param>
/// <param name="TooLong">The body was longer than is read.</param>
/// <param name="Connected">A connection was made for it: something of the request may have arrived.</param>
internal sealed record AppHttpReply(string Result, string? Code, string? Why, int? Status, IReadOnlyList<KeyValuePair<string, string>> Headers, byte[] Body, bool TooLong, long DurationMs, bool Connected = false)
{
    /// <summary>The header called <paramref name="name"/>, in capitals or not; null where the reply has none.</summary>
    public string? Header(string name) =>
        Headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).ToList() is { Count: > 0 } values ? string.Join(", ", values) : null;
}

/// <summary>
/// The one way the HTTP driver reaches an application: a client of its own for one go, made for the origin the
/// host bound and for nothing else.
/// <list type="bullet">
/// <item>Every connection goes to the address and port of that origin, which is this computer's own address written
/// as a number (127.0.0.1, or ::1). No name is ever looked up: whatever host a request names, the connection is
/// made to that one address, and a request for another host or port is given no connection at all
/// (<see cref="ConnectAsync"/>). A name that comes to mean another address moves nothing.</item>
/// <item>A path becomes an address only through <see cref="AppPaths.Target"/>, held against the origin: an address
/// with a scheme, "//host", a "." or ".." part, a backslash and anything of the kind percent-encoded are refused
/// before anything is sent.</item>
/// <item>No redirect is followed: a 3xx is a status like any other, compared with the one expected.</item>
/// <item>Nothing ambient is sent: no proxy is used (the system's and the environment's are not read), no cookie is
/// kept or sent, no credential, no header of a tracing context, no default header. A request carries its Host,
/// "Accept: application/json", "Connection: close" and, with a body, its Content-Type and Content-Length.</item>
/// <item>Each request has a connection of its own, closed after it. So the client never sends a request a second
/// time by itself: a connection kept open is never used again, and after a connection that ended before a reply
/// the client is given no second one for the same request.</item>
/// <item>A reply's body is read up to <see cref="AppHttpPolicy.MaxResponseBytes"/> and no further, the limit kept
/// while reading; nothing is decompressed. Every wait has a limit and takes the token.</item>
/// </list>
/// </summary>
internal sealed class AppHttpTransport : IDisposable
{
    /// <summary>The code a request is refused under when its body is longer than is sent.</summary>
    public const string BodyTooLong = "body_too_long";

    /// <summary>Whether a connection was made for one request: until then nothing of it can have arrived.</summary>
    private sealed class Sending
    {
        private int asked;

        /// <summary>A connection was made: from here on something of the request may have arrived.</summary>
        public volatile bool Connected;

        /// <summary>Whether this is the first connection asked for, for the request. A second is the client about to try, or to send, the request again by itself.</summary>
        public bool First() => Interlocked.Increment(ref asked) == 1;
    }

    private static readonly HttpRequestOptionsKey<Sending> Key = new("LlamaTree.AppHttp.Sending");

    private readonly HttpClient client;
    private readonly AppHttpPolicy policy;

    /// <summary>The origin every address is made from (http://127.0.0.1:PORT/).</summary>
    public Uri Origin { get; }

    /// <summary>
    /// Why <paramref name="origin"/> is not somewhere this driver goes, in words; null when it is: http, this
    /// computer's own address written as a number, a port, and nothing else. A name ("localhost") is refused: what
    /// it means is the resolver's to say, each time it is asked.
    /// </summary>
    public static string? Problem(Uri? origin) =>
        origin == null ? "The go was given no address: the HTTP driver drives an application that answers at one."
        : !origin.IsAbsoluteUri || origin.Scheme != Uri.UriSchemeHttp || origin.UserInfo.Length > 0 || origin.AbsolutePath != "/" || origin.Query.Length > 0 || origin.Fragment.Length > 0
            ? "The address the go was given is not an origin over http (a scheme, a host and a port, and nothing else)."
        : !IPAddress.TryParse(origin.DnsSafeHost, out var address) || !IPAddress.IsLoopback(address) || address.IsIPv4MappedToIPv6
            ? "The address the go was given is not this computer's own address written as a number (127.0.0.1). The driver looks no name up and goes nowhere else."
        : null;

    public AppHttpTransport(Uri origin, AppHttpPolicy policy)
    {
        if (Problem(origin) is { } problem) throw new ArgumentException(problem, nameof(origin));
        if (policy.Problem is { } unbounded) throw new ArgumentException(unbounded, nameof(policy));
        (Origin, this.policy) = (origin, policy);
        client = new HttpClient(Handler(new IPEndPoint(IPAddress.Parse(origin.DnsSafeHost), origin.Port), policy), disposeHandler: true)
        {
            BaseAddress = origin, Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = policy.MaxResponseBytes,
            DefaultRequestVersion = HttpVersion.Version11, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
    }

    /// <summary>The handler every request of a go goes through: see the class for what it does not do.</summary>
    internal static SocketsHttpHandler Handler(IPEndPoint pinned, AppHttpPolicy policy) => new()
    {
        AllowAutoRedirect = false, UseProxy = false, Proxy = null, DefaultProxyCredentials = null, UseCookies = false, Credentials = null, PreAuthenticate = false,
        AutomaticDecompression = DecompressionMethods.None, ActivityHeadersPropagator = null,
        ConnectTimeout = policy.Connect, MaxResponseHeadersLength = policy.MaxHeaderKilobytes, MaxResponseDrainSize = 0, PooledConnectionLifetime = TimeSpan.Zero,
        ConnectCallback = async (context, ct) =>
        {
            // One connection for one request of this transport's own, and never a second: after a connection that
            // ended early the client would otherwise make another and send the request again by itself, a booking included.
            if (!context.InitialRequestMessage.Options.TryGetValue(Key, out var sending)) throw new IOException("A connection was asked for by something that is no request of this driver's. None is made.");
            if (!sending.First()) throw new IOException("A second connection was asked for, for one request. None is made: a request is sent once.");
            var stream = await ConnectAsync(pinned, context.DnsEndPoint, ct);
            sending.Connected = true;
            return stream;
        },
    };

    /// <summary>
    /// A connection to <paramref name="pinned"/>, for a request that asks for exactly that address and port by
    /// number. Asked for anything else (<paramref name="asked"/>: a name, another address, another port), it
    /// connects to nothing and throws. The address connected to is never taken from what was asked.
    /// </summary>
    internal static async ValueTask<Stream> ConnectAsync(IPEndPoint pinned, DnsEndPoint asked, CancellationToken ct)
    {
        if (asked.Port != pinned.Port || !IPAddress.TryParse(asked.Host, out var named) || !named.Equals(pinned.Address))
            throw new IOException("A connection was asked for to somewhere else than the address the host bound the application to. None is made.");
        var socket = new Socket(pinned.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(pinned, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>
    /// One request, once: <paramref name="path"/> as the scenario wrote it, filled with what was captured, against
    /// the origin; <paramref name="body"/> as JSON where there is one. Never throws for what the path, the
    /// application or the network does: what it came to is said (<see cref="AppHttpResult"/>). The body is read
    /// only where <paramref name="readBody"/> says something of it is expected.
    /// </summary>
    public async Task<AppHttpReply> SendAsync(HttpMethod method, string path, IReadOnlyDictionary<string, string>? captured, byte[]? body, bool readBody, TimeSpan within, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var sending = new Sending();
        AppHttpReply No(string result, string? code, string why) => new(result, code, why, null, [], [], false, watch.ElapsedMilliseconds, sending.Connected);
        var target = AppPaths.Target(Origin, path, captured);
        if (target.Value is not { } address) return No(AppHttpResult.NotSent, target.Code, target.Why ?? "The path is not one a driver is given.");
        if (address.Scheme != Origin.Scheme || address.Host != Origin.Host || address.Port != Origin.Port || address.UserInfo.Length > 0)
            return No(AppHttpResult.NotSent, AppRefused.ExternalUrl, "The path does not come to an address of the origin the application was started on.");
        if (body is { Length: var length } && length > policy.MaxRequestBytes)
            return No(AppHttpResult.NotSent, BodyTooLong, $"The body is {length.ToString(CultureInfo.InvariantCulture)} bytes, and at most {policy.MaxRequestBytes.ToString(CultureInfo.InvariantCulture)} are sent.");
        if (ct.IsCancellationRequested) return No(AppHttpResult.Stopped, null, "The driver was told to stop.");
        if (within <= TimeSpan.Zero) return No(AppHttpResult.Unreached, null, "No time was left for the request.");

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(within);
        using var request = new HttpRequestMessage(method, address) { Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionExact };
        request.Options.Set(Key, sending);
        request.Headers.ConnectionClose = true;
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (body != null)
        {
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
        }
        try
        {
            using var reply = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var headers = reply.Headers.NonValidated.Concat(reply.Content.Headers.NonValidated).Select(h => KeyValuePair.Create(h.Key, string.Join(", ", h.Value))).ToList();
            var (read, tooLong, lost) = (Array.Empty<byte>(), false, (string?)null);
            if (readBody && reply.Content.Headers.ContentLength > policy.MaxResponseBytes) tooLong = true;
            else if (readBody)
                try
                {
                    await using var stream = await reply.Content.ReadAsStreamAsync(limit.Token);
                    using var kept = new MemoryStream();
                    var buffer = new byte[16 * 1024];
                    while (!tooLong)
                    {
                        var got = await stream.ReadAsync(buffer, limit.Token);
                        if (got == 0) break;
                        var room = policy.MaxResponseBytes - (int)kept.Length;
                        kept.Write(buffer, 0, Math.Min(got, room));
                        tooLong = got > room;
                    }
                    read = kept.ToArray();
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { lost = $"The reply's body did not come whole within {Seconds(within)} s."; }
                catch (Exception ex) when (ex is IOException or HttpRequestException) { lost = "The connection ended before the reply's body was whole."; }
            return new AppHttpReply(lost == null ? AppHttpResult.Answered : AppHttpResult.CutShort, null, lost, (int)reply.StatusCode, headers, lost == null ? read : [], tooLong, watch.ElapsedMilliseconds, true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return No(AppHttpResult.Stopped, null, "The driver was told to stop."); }
        catch (OperationCanceledException)
        {
            return sending.Connected ? No(AppHttpResult.NoReply, null, $"No reply came within {Seconds(within)} s.") : No(AppHttpResult.Unreached, null, "No connection was made in time.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException)
        {
            // The system's own word for it, and never the exception's text, which can quote what was sent back.
            var kind = ex is HttpRequestException http ? http.HttpRequestError.ToString() : ex.GetType().Name;
            return sending.Connected ? No(AppHttpResult.NoReply, null, $"The connection ended, or what came back was no HTTP reply, before a status was read ({kind}).")
                : No(AppHttpResult.Unreached, null, $"No connection was made ({kind}).");
        }
    }

    public void Dispose() => client.Dispose();
}

/// <summary>One thing compared in an exchange, as it is kept beside a go: shown, masked and bounded. The values evidence is made of are in the evidence.</summary>
/// <param name="Id">Its name within the step ("status", "json.count").</param>
/// <param name="Outcome">An <see cref="AssertionOutcome"/>.</param>
/// <param name="Expected">What the scenario expects, as it is shown (<see cref="AppSecrets.View"/>).</param>
/// <param name="Observed">What was seen, as it is shown: masked under a name that says a secret, with nothing in it left to act, and bounded.</param>
/// <param name="Why">The driver's reason where the comparison doesn't say it.</param>
internal sealed record AppHttpCompared(string Id, string Outcome, string Expected, string Observed, bool Absent, string? Why, string? Reason = null, string? Rule = null);   // Reason and Rule: shapes only, for the tests of round 2

/// <summary>
/// One request of a go as it is kept beside the go: which step, the method, the path as the scenario wrote it
/// (with "{name}" where a captured value was filled in, and without its query), what the step was given as it is
/// shown, how long it took, what it came to and what was compared. No body is in it, of the request or of the reply.
/// </summary>
/// <param name="Result">An <see cref="AppHttpResult"/>.</param>
/// <param name="Tries">How often it was asked: more than once only for a request that only looks.</param>
/// <param name="Bytes">How many bytes of the reply's body were read; null where none was.</param>
/// <param name="Inspection">It was asked only to see what the application kept after a request whose outcome is unknown: nothing compared in it is evidence.</param>
internal sealed record AppHttpExchange(string Step, string Method, string Route, string Given, string Result, int Tries, long DurationMs, int? Status, long? Bytes, string? Why, bool Inspection, IReadOnlyList<AppHttpCompared> Compared)
{
    public JsonObject ToJson() => new()
    {
        ["step"] = Step, ["method"] = Method, ["route"] = Route, ["given"] = Given, ["result"] = Result, ["tries"] = Tries, ["durationMs"] = DurationMs, ["status"] = Status, ["bytes"] = Bytes, ["why"] = Why, ["inspection"] = Inspection,
        ["compared"] = new JsonArray([.. Compared.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["outcome"] = c.Outcome, ["expected"] = c.Expected, ["observed"] = c.Observed, ["absent"] = c.Absent, ["why"] = c.Why })]),
    };
}

/// <summary>
/// What one go of the HTTP driver delivers: what it saw for each thing the scenario expects, how the go ended, and
/// beside that a record of what it did. It holds no verdict. Evidence is made of it with what only the host knows
/// (<see cref="Evidence(AppTarget, string, AppSessionReport, DateTime)"/>): which go it was, of what, what answered
/// and how the session was put away.
/// </summary>
/// <param name="Completion">An <see cref="AppCompletion"/>, by the driver's own word: complete only when every step was gone through and every request that was sent got a whole reply.</param>
/// <param name="Assertions">Everything the scenario expects, each once, in the order of doing. What was not looked at says so.</param>
/// <param name="Exchanges">Every request, as it is kept beside the go (<see cref="AppHttpExchange"/>).</param>
/// <param name="Unknown">The step whose request may have changed something and got no reply; null where there was none.</param>
/// <param name="Why">Why the go did not go to its end, in the driver's own words; null where it did.</param>
/// <param name="Target">Where the driver went: the origin it was given, and nowhere else.</param>
/// <param name="Closed">An <see cref="AppCleanup"/> of the driver's own: whether the one thing it opened, its client with every connection, was closed. The application and the session are the host's to put away.</param>
internal sealed record AppHttpDelivery(AppPinned Pinned, string Completion, IReadOnlyList<AppAssertion> Assertions, IReadOnlyList<AppHttpExchange> Exchanges, string? Unknown, string? Why, string? Target, string Closed)
{
    /// <summary>
    /// Whether the go is to be made again from a new fixture: a request that may have changed something got no
    /// reply, so what this go's application now keeps is not what the scenario starts from. Nothing here makes
    /// that go: a fixture is a session's, and a new one is a new session.
    /// </summary>
    public bool Again => Unknown != null;

    /// <summary>
    /// The evidence of this go. What the driver saw is the driver's; everything else is given by whoever ran the
    /// session, from the host's own word: which go, of what, which process and build answered, and how the session
    /// was put away. Where the host says the go did not go whole, that is how it ended, whatever the driver says.
    /// </summary>
    public AppEvidence Evidence(AppTarget of, string evidenceId, string invocationId, AppObserved observed, string hostCompletion, string hostCleanup, DateTime at)
    {
        var spec = Pinned.Spec;
        return new AppEvidence(evidenceId, of.RunId, of.TaskId, of.AttemptId, invocationId, of.Purpose, of.Commit, of.Tree, of.Base, of.Target, of.LandingId, spec.Id, spec.Version, spec.Digest, Pinned.Environment,
            spec.Profile, spec.ProfileVersion ?? 0, spec.Driver, spec.DriverVersion ?? 0, observed, Assertions, hostCompletion == AppCompletion.Complete ? Completion : hostCompletion, hostCleanup, [], at) { Says = [AppSays.Absent] };
    }

    /// <summary>The same, from the session's report of the go.</summary>
    public AppEvidence Evidence(AppTarget of, string evidenceId, AppSessionReport report, DateTime at) => Evidence(of, evidenceId, report.InvocationId, report.Observed, report.Completion, report.Cleanup, at);

    /// <summary>
    /// What is kept beside the go for whoever looks into it: each request with its method, route, time and what was
    /// compared, where the driver went and what it closed. Private by default: it holds no body of a request or of
    /// a reply, and every value in it is as it is shown (masked, bounded, with nothing left to act).
    /// </summary>
    public JsonObject ToJson() => new()
    {
        ["scenario"] = Pinned.Spec.Id, ["scenarioVersion"] = Pinned.Spec.Version, ["completion"] = Completion, ["why"] = Why, ["unknownOutcome"] = Unknown, ["again"] = Again, ["target"] = Target, ["closed"] = Closed,
        ["exchanges"] = new JsonArray([.. Exchanges.Select(e => (JsonNode)e.ToJson())]),
    };
}

/// <summary>
/// The HTTP driver: one approved scenario driven once against the application a session started, over a client of
/// its own (<see cref="AppHttpTransport"/>). It is given to the session as its driver (<see cref="DriveAsync"/>),
/// and what it saw is read from it afterwards (<see cref="Delivery"/>).
/// </summary>
/// <remarks>
/// <para>What it holds to as a driver of a session: it starts no process; every wait takes the token and has a
/// limit, so it ends promptly when told to stop; it is driven once, for one go against one application from one
/// fixture, and refuses a second time; it knows nothing of the session and cannot stop it. Everything the
/// application sends is data: it is compared, cut as evidence cuts (<see cref="AppCut"/>), and kept beside the go
/// only as it is shown (<see cref="AppSecrets.View"/>).</para>
/// <para>How a go goes. The steps are done in the approved order. A reply that is not what the scenario expects is
/// a failed comparison, and the go goes on: a go that went to its end is what a failure counts from. A status in
/// the 2xx and a body that reads as JSON show nothing by themselves: only what the scenario declares is compared,
/// each thing by itself, and what was stored is read again by the steps that say so.</para>
/// <para>A step whose path needs a value an earlier step did not keep is not sent, and what it expects is
/// reported as not looked at: the step that was to keep it has failed, and says so itself.</para>
/// <para>No reply. A request that only looks (<c>getJson</c>, which the driver's actions declare as changing
/// nothing) is asked again a bounded number of times (<see cref="AppHttpPolicy.ObservationRetries"/>), each within
/// the step's time and all within the scenario's. If still nothing came, what it expects was not looked at and the
/// go ends as incomplete. That is never a failed comparison: an application that did not answer has not answered
/// wrongly, and whether it was up at all is the host's to say, which looked before the driver and looks after it.
/// The driver itself reads no readiness.</para>
/// <para>A lost reply to a request that may change something (<c>postJson</c>): a connection was made and no
/// status came back, in the step's time or because the connection ended. The request may have arrived. It is an
/// unknown outcome (<see cref="AppHttpResult.UnknownOutcome"/>): the request is never sent again; what the step
/// expects is reported as not looked at; each later step that only looks is asked once, to see what the
/// application now keeps, and that is kept beside the go (<see cref="AppHttpExchange.Inspection"/>) and is no
/// evidence; every later thing is reported as not looked at and the go ends as incomplete, to be made again from
/// a new fixture (<see cref="AppHttpDelivery.Again"/>). So a judge reads neither a pass nor a failure of the change
/// from it. Where no connection was made at all, nothing left this process: nothing is unknown, and the go ends
/// as incomplete all the same. A driver told to stop while such a request is under way says the same of it, and
/// asks nothing more.</para>
/// </remarks>
internal sealed class AppHttpDriver(AppPinned pinned, AppHttpPolicy? policy = null)
{
    /// <summary>The version of the HTTP driver this is: what a scenario's <see cref="AppSpec.DriverVersion"/> has to say.</summary>
    public const int Version = 1;

    private int driven;
    private volatile AppHttpDelivery? delivery;

    /// <summary>What the go delivered; null until the driver has ended.</summary>
    public AppHttpDelivery? Delivery => delivery;

    /// <summary>
    /// Drives the scenario once against the application at <paramref name="bound"/>. Throws only when asked a
    /// second time: a driver is one go's, and a second go is a new driver in a new session, from a new fixture.
    /// </summary>
    public async Task DriveAsync(AppBound bound, CancellationToken ct)
    {
        if (Interlocked.Exchange(ref driven, 1) != 0) throw new InvalidOperationException("This driver has been driven already. It is one go's: a go again is a new driver, in a new session, from a new fixture.");
        var go = new Go(pinned, policy ?? AppHttpPolicy.Default, bound);
        var whole = false;
        try
        {
            await go.RunAsync(ct);
            whole = true;
        }
        finally { delivery = go.Delivered(whole); }
    }

    /// <summary>One go, with everything it keeps while it runs.</summary>
    private sealed class Go(AppPinned pinned, AppHttpPolicy policy, AppBound bound)
    {
        private const int MaxShown = 400, MaxGiven = 1000;

        private readonly AppSecrets.View view = new();
        private readonly List<AppAssertion> assertions = [];
        private readonly List<AppHttpExchange> exchanges = [];
        private readonly Dictionary<string, string> captured = new(StringComparer.Ordinal);
        private readonly HashSet<string> inspected = new(StringComparer.Ordinal);
        private readonly Stopwatch watch = new();
        private IReadOnlyList<AppExpected> expected = [];
        private string? completion, why, unknown;
        private bool opened;
        private int ordinal;

        private AppSpec Spec => pinned.Spec;
        private TimeSpan Left => TimeSpan.FromSeconds(Spec.TimeoutSeconds) - watch.Elapsed;

        public AppHttpDelivery Delivered(bool whole) =>
            new(pinned, whole ? completion ?? AppCompletion.Complete : AppCompletion.Unreliable, [.. assertions], [.. exchanges], unknown, whole ? why : "The driver itself failed: what it reported can't be relied on.",
                bound.Origin?.GetLeftPart(UriPartial.Authority), opened ? AppCleanup.Complete : AppCleanup.NotRun);

        /// <summary>Why this scenario is not one this driver is given, in words; null when it is.</summary>
        private string? Unfit() =>
            policy.Problem is { } unbounded ? unbounded
            : Spec.Driver != AppDriverName.Http || pinned.Driver.Id != AppDriverName.Http ? "The scenario is not one for the HTTP driver."
            : !Spec.Pinned ? "The scenario is not pinned and approved: nothing says what it runs with, so it is not driven."
            : Spec.DriverVersion != Version || pinned.Driver.Version != Version ? $"The scenario was approved for another version of the HTTP driver than this one ({Version.ToString(CultureInfo.InvariantCulture)})."
            : AppActions.Problem(Spec) is { } refused ? "The scenario is not one its driver can be given: " + AppText.Shown(refused.Why, MaxGiven)
            : AppHttpTransport.Problem(bound.Origin);

        private void End(string how, string because)
        {
            completion ??= how;
            why ??= because;
        }

        public async Task RunAsync(CancellationToken ct)
        {
            if (Unfit() is { } unfit)
            {
                // Nothing is tried. What it expects, as far as that can be said, was not looked at.
                End(AppCompletion.Unavailable, unfit);
                foreach (var x in AppActions.Expected(Spec)) Report(x, AppHttpSeen.NotObserved());
                return;
            }
            expected = AppActions.Expected(Spec);
            var actions = AppActions.Of(AppDriverName.Http)!.Actions;
            watch.Start();
            using var transport = new AppHttpTransport(bound.Origin!, policy);
            opened = true;
            for (var i = 0; i < Spec.Steps.Count; i++)
            {
                var step = Spec.Steps[i];
                var mine = expected.Where(x => x.Step == step.Id).ToList();
                using var asked = Asked.Of(step, actions);
                if (completion == null && ct.IsCancellationRequested) End(AppCompletion.Interrupted, "The driver was told to stop.");
                if (completion == null && Left <= TimeSpan.Zero) End(AppCompletion.Interrupted, $"The scenario's time ({Spec.TimeoutSeconds.ToString(CultureInfo.InvariantCulture)} s) ran out.");
                if (completion != null)
                {
                    foreach (var x in mine) Report(x, AppHttpSeen.NotObserved());
                    if (!inspected.Contains(step.Id)) Keep(step, asked, AppHttpResult.NotReached, 0, null, "The go had ended before this step.", false, []);
                    continue;
                }
                var (reply, tries) = await AskAsync(transport, asked, ct);
                switch (reply.Result)
                {
                    case AppHttpResult.Answered or AppHttpResult.CutShort:
                        var seen = Compare(asked, mine, reply, keep: true);
                        foreach (var (x, s) in seen) Report(x, s);
                        Keep(step, asked, reply.Result, tries, reply, reply.Why, false, seen);
                        if (reply.Result == AppHttpResult.CutShort) End(AppCompletion.Incomplete, $"The reply to the step {step.Id} did not come whole. {reply.Why}");
                        break;
                    case AppHttpResult.NotSent:
                        foreach (var x in mine) Report(x, AppHttpSeen.NotObserved());
                        Keep(step, asked, reply.Result, tries, reply, reply.Why, false, []);
                        // Not sent for want of what an earlier step was to keep: that step says so itself, and the go goes on. Anything else the driver could not do, and the go ends there.
                        if (reply.Code is not (AppRefused.CapturedValue or AppRefused.UndeclaredSubstitution)) End(AppCompletion.Incomplete, $"The step {step.Id} was not sent. {reply.Why}");
                        break;
                    case AppHttpResult.Stopped:
                        foreach (var x in mine) Report(x, AppHttpSeen.NotObserved());
                        Keep(step, asked, reply.Result, tries, reply, reply.Why, false, []);
                        // Told to stop with a request under way that may change something: whether it did is as little known as when its reply is lost. Nothing more is asked, since the driver is to end.
                        if (asked.Changes && reply.Connected) unknown = step.Id;
                        End(AppCompletion.Interrupted, asked.Changes && reply.Connected ? $"The driver was told to stop while the step {step.Id} was under way: it may have changed what the application keeps, and whether it did is not known." : "The driver was told to stop.");
                        break;
                    default:
                        foreach (var x in mine) Report(x, AppHttpSeen.NotObserved());
                        var lost = asked.Changes && reply.Result == AppHttpResult.NoReply;
                        Keep(step, asked, lost ? AppHttpResult.UnknownOutcome : reply.Result, tries, reply, reply.Why, false, []);
                        if (lost)
                        {
                            unknown = step.Id;
                            End(AppCompletion.Incomplete, $"The step {step.Id} may have changed what the application keeps, and no reply to it came: whether it did is not known. {reply.Why} "
                                + "It was not sent again. What the application kept afterwards was read once and is kept beside the go; the go is to be made again from a new fixture.");
                            await InspectAsync(transport, i + 1, actions, ct);
                        }
                        else End(AppCompletion.Incomplete, $"The step {step.Id} got no reply. {reply.Why} Nothing is said of the application by that: whether it was up is the host's to say.");
                        break;
                }
            }
        }

        /// <summary>After a request whose outcome is unknown: each later step that only looks, asked for what the application now keeps. Nothing of it is evidence.</summary>
        private async Task InspectAsync(AppHttpTransport transport, int from, IReadOnlyList<AppAction> actions, CancellationToken ct)
        {
            for (var i = from; i < Spec.Steps.Count && !ct.IsCancellationRequested && Left > TimeSpan.Zero; i++)
            {
                var step = Spec.Steps[i];
                using var asked = Asked.Of(step, actions);
                if (asked.Changes) continue;
                var (reply, tries) = await AskAsync(transport, asked, ct);
                inspected.Add(step.Id);
                var seen = reply.Result is AppHttpResult.Answered or AppHttpResult.CutShort ? Compare(asked, [.. expected.Where(x => x.Step == step.Id)], reply, keep: false) : [];
                Keep(step, asked, reply.Result, tries, reply, reply.Why, true, seen);
                if (reply.Result == AppHttpResult.Stopped) return;
            }
        }

        /// <summary>A step's request: once where it may change something, and where it only looks, again while no whole reply came, as often as the policy says and within the scenario's time.</summary>
        private async Task<(AppHttpReply Reply, int Tries)> AskAsync(AppHttpTransport transport, Asked asked, CancellationToken ct)
        {
            var again = asked.Changes ? 0 : policy.ObservationRetries;
            for (var tries = 1; ; tries++)
            {
                var within = asked.Within ?? policy.Step;
                var reply = await transport.SendAsync(asked.Changes ? HttpMethod.Post : HttpMethod.Get, asked.Path, captured, asked.Body, asked.ReadsBody, within < Left ? within : Left, ct);
                if (reply.Result is AppHttpResult.Answered or AppHttpResult.NotSent or AppHttpResult.Stopped || tries > again || Left <= policy.RetryPause) return (reply, tries);
                try { await Task.Delay(policy.RetryPause, ct); }
                catch (OperationCanceledException) { return (reply with { Result = AppHttpResult.Stopped, Why = "The driver was told to stop." }, tries); }
            }
        }

        /// <summary>What a reply holds of everything the step expects, each compared. With <paramref name="keep"/>, what the step keeps is kept for later steps.</summary>
        private List<(AppExpected Expected, AppHttpSeen Seen)> Compare(Asked asked, IReadOnlyList<AppExpected> mine, AppHttpReply reply, bool keep)
        {
            var seen = new List<(AppExpected, AppHttpSeen)>();
            AppHttpJson? json = null;
            try
            {
                AppHttpJson Json() => json ??= AppHttpJson.Read(reply.Header("Content-Type"), reply.Body, reply.TooLong);
                foreach (var x in mine)
                {
                    using var want = JsonDocument.Parse(x.Expected);
                    var body = !x.Id.StartsWith("header.", StringComparison.Ordinal) && x.Id != "status";
                    AppHttpSeen one;
                    if (x.Id == "status") one = AppHttpCompare.Status(want.RootElement, reply.Status ?? 0);
                    else if (!body) one = AppHttpCompare.Header(want.RootElement, reply.Header(x.Id["header.".Length..]));
                    else if (reply.Result == AppHttpResult.CutShort) one = AppHttpSeen.NotObserved(reply.Why);
                    else if (x.Id.StartsWith("json.", StringComparison.Ordinal)) one = AppHttpCompare.Field(want.RootElement, Json(), x.Id["json.".Length..], captured);
                    else
                    {
                        var name = x.Id["capture.".Length..];
                        one = AppHttpCompare.Capture(Json(), asked.Captures[name], out var whole);
                        if (keep && whole != null) captured[name] = whole;
                    }
                    seen.Add((x, one));
                }
            }
            finally { json?.Dispose(); }
            return seen;
        }

        private void Report(AppExpected x, AppHttpSeen seen) => assertions.Add(new AppAssertion(x.Step, x.Id, ++ordinal, seen.Outcome, x.Expected, seen.Actual, seen.Absent, seen.Cut));

        private void Keep(AppStep step, Asked asked, string result, int tries, AppHttpReply? reply, string? because, bool inspection, IReadOnlyList<(AppExpected Expected, AppHttpSeen Seen)> seen)
        {
            var at = asked.Path.IndexOf('?');
            exchanges.Add(new AppHttpExchange(step.Id, asked.Changes ? "POST" : "GET", at < 0 ? asked.Path : asked.Path[..at], Bound(view.Shown(step.Arguments) ?? "", MaxGiven), result, tries, reply?.DurationMs ?? 0,
                reply?.Status, reply is { Result: AppHttpResult.Answered } && asked.ReadsBody ? reply.Body.Length : null, because, inspection,
                [.. seen.Select(s => new AppHttpCompared(s.Expected.Id, s.Seen.Outcome, ShownExpected(s.Expected), ShownSeen(asked, s.Expected, s.Seen), s.Seen.Absent, s.Seen.Why))]));
        }

        // ---------------------------------------------------------------- what is shown

        private static string Bound(string shown, int max)
        {
            if (shown.Length <= max) return shown;
            var end = char.IsHighSurrogate(shown[max - 1]) ? max - 1 : max;
            return $"{shown[..end]}… ({shown.Length.ToString(CultureInfo.InvariantCulture)} characters)";
        }

        /// <summary>
        /// <paramref name="value"/> (canonical JSON) as the store shows it where it stands under <paramref name="under"/>,
        /// the names from the top of a step down to it: masked where one of them says a secret, with what is not seen
        /// written out. Only the value is given back. Where that can't be made out, none of it is shown.
        /// </summary>
        private string Shown(string[] under, string value)
        {
            try
            {
                var node = JsonNode.Parse(value);
                for (var i = under.Length - 1; i >= 0; i--) node = new JsonObject { [under[i]] = node };
                var shown = view.Shown(Canonical.Text(node)) ?? "";
                var before = string.Concat(under.Select(name => "{" + Canonical.Text(JsonValue.Create(name)) + ":"));
                return shown.StartsWith(before, StringComparison.Ordinal) && shown.Length >= before.Length + under.Length ? Bound(shown[before.Length..^under.Length], MaxShown) : view.Mask(value);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FactRefused) { return view.Mask(value); }
        }

        private string ShownExpected(AppExpected x) =>
            x.Id.StartsWith("json.", StringComparison.Ordinal) ? Shown(["expect", "json", x.Id["json.".Length..]], x.Expected)
            : x.Id.StartsWith("header.", StringComparison.Ordinal) ? Shown(["expect", "headers", x.Id["header.".Length..]], x.Expected)
            : Bound(x.Expected, MaxShown);

        private string ShownSeen(Asked asked, AppExpected x, AppHttpSeen seen) =>
            x.Id.StartsWith("json.", StringComparison.Ordinal) ? Shown(["body", .. x.Id["json.".Length..].Split('.')], seen.Actual)
            : x.Id.StartsWith("capture.", StringComparison.Ordinal) ? Shown(["body", .. asked.Captures[x.Id["capture.".Length..]].Split('.')], seen.Actual)
            : x.Id.StartsWith("header.", StringComparison.Ordinal) ? Shown(["expect", "headers", x.Id["header.".Length..]], seen.Actual)
            : Bound(seen.Actual, MaxShown);
    }

    /// <summary>What one step asks, read from what the approved scenario gives it: nothing is filled in here, and nothing is added.</summary>
    private sealed class Asked : IDisposable
    {
        private JsonDocument? given;

        /// <summary>Whether the step's action may change what the application keeps (<see cref="AppAction.Changes"/>).</summary>
        public bool Changes { get; private init; }
        /// <summary>The path as written, with "{name}" where a captured value belongs.</summary>
        public string Path { get; private init; } = "/";
        /// <summary>The body as it is sent: the JSON the scenario wrote, in the canonical form, in UTF-8; null for a request with none.</summary>
        public byte[]? Body { get; private init; }
        /// <summary>The names the step keeps values under, each with the field of the reply it keeps.</summary>
        public IReadOnlyDictionary<string, string> Captures { get; private init; } = new Dictionary<string, string>();
        /// <summary>The step's own time, where it says one.</summary>
        public TimeSpan? Within { get; private init; }
        /// <summary>Whether anything of the reply's body is expected or kept: only then is it read.</summary>
        public bool ReadsBody { get; private init; }

        public static Asked Of(AppStep step, IReadOnlyList<AppAction> actions)
        {
            var given = JsonDocument.Parse(step.Arguments);
            var root = given.RootElement;
            var captures = root.TryGetProperty("capture", out var capture) ? capture.EnumerateObject().ToDictionary(c => c.Name, c => c.Value.GetString()!, StringComparer.Ordinal) : [];
            var expectsBody = false;
            if (step.Expect != null)
            {
                using var expect = JsonDocument.Parse(step.Expect);
                expectsBody = expect.RootElement.TryGetProperty("json", out _);
            }
            return new Asked
            {
                given = given, Changes = actions.First(a => a.Name == step.Action).Changes, Path = root.GetProperty("path").GetString()!,
                Body = root.TryGetProperty("body", out var body) ? Encoding.UTF8.GetBytes(Canonical.Text(body)) : null, Captures = captures,
                Within = root.TryGetProperty("timeoutSeconds", out var seconds) && AppExpect.Whole(seconds) is { } s ? TimeSpan.FromSeconds(s) : null,
                ReadsBody = expectsBody || captures.Count > 0,
            };
        }

        public void Dispose() => given?.Dispose();
    }
}
