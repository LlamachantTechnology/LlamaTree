using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// The limits the HTTP driver keeps to, whatever a scenario or an application does. A scenario can make a step's
/// time shorter or longer (<c>timeoutSeconds</c>, within its own), and nothing else here.
/// </summary>
/// <param name="Connect">How long a connection may take to be made.</param>
/// <param name="Step">How long one request may take, from its start to the end of its reply, where the step doesn't say.</param>
/// <param name="MaxRequestBytes">The longest body that is sent. A step whose body is longer is not sent.</param>
/// <param name="MaxResponseBytes">
/// The most of a reply's body that is read. Reading stops there, while it is read: a longer body is never held.
/// By default 262144 bytes, which is what a record keeps of one thing seen (<see cref="AppEvidence.MaxValue"/>
/// characters): a reply that is read whole can then as a rule be kept whole even as one value, since a letter is
/// written in a record in no more characters than it had bytes. Not always: a line end, a tab or another control
/// character that a reply writes in two bytes ("\n") is six characters in a record ("\u000A"), so a value full of
/// them is up to three times as long there as it was read, and a number written with an exponent is written out.
/// A text that is then longer than a record keeps is kept as its beginning and is always looked at; a list or an
/// object is said as read and too large to keep (<see cref="AppHttpWhy.TooLargeToKeep"/>), as it is where a host
/// has more read, up to <see cref="MostResponseBytes"/>.
/// </param>
/// <param name="MaxHeaderKilobytes">The most of a reply's headers that is read, in kilobytes.</param>
/// <param name="ObservationRetries">How many more times a request that only looks (<see cref="AppAction.Changes"/> false) is asked when no whole reply came. 0: never again. A request that may change something is never asked twice, whatever this says.</param>
/// <param name="RetryPause">How long is waited before such a request is asked again.</param>
internal sealed record AppHttpPolicy(TimeSpan Connect, TimeSpan Step, int MaxRequestBytes, int MaxResponseBytes, int MaxHeaderKilobytes, int ObservationRetries, TimeSpan RetryPause)
{
    public static AppHttpPolicy Default { get; } = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), 64 * 1024, AppEvidence.MaxValue, 64, 2, TimeSpan.FromMilliseconds(200));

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
    /// <summary>
    /// A status came back and the body did not come whole: the connection ended, or the step's time did. The status
    /// and the headers were read, and count as read; nothing of the body does. It is not asked again.
    /// </summary>
    public const string CutShort = "cutShort";
    /// <summary>The request was refused here, before a connection was asked for: its path leads elsewhere, what was captured is no part of a path, or its body is longer than is sent.</summary>
    public const string NotSent = "notSent";
    /// <summary>No connection was made: nothing of the request left this process.</summary>
    public const string Unreached = "unreached";
    /// <summary>
    /// A connection was made and no reply came back: none in time, the connection ended first, or what came back
    /// can't be taken as one reply (<see cref="AppHttpTransport.Framing"/>). The request may have arrived.
    /// </summary>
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
/// <param name="Headers">The reply's headers as they were sent, line by line: a name sent twice is here twice.</param>
/// <param name="Body">As much of the body as was read: never more than <see cref="AppHttpPolicy.MaxResponseBytes"/>.</param>
/// <param name="TooLong">The body was longer than is read.</param>
/// <param name="Connected">A connection was made for it: something of the request may have arrived.</param>
internal sealed record AppHttpReply(string Result, string? Code, string? Why, int? Status, IReadOnlyList<KeyValuePair<string, string>> Headers, byte[] Body, bool TooLong, long DurationMs, bool Connected = false)
{
    /// <summary>The header called <paramref name="name"/>, in capitals or not; null where the reply has none.</summary>
    public string? Header(string name) => Lines(name) is { Count: > 0 } values ? string.Join(", ", values) : null;

    /// <summary>Every line of the header called <paramref name="name"/>, as it was sent; none where the reply has none.</summary>
    public IReadOnlyList<string> Lines(string name) => [.. Headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value)];
}

/// <summary>
/// The one way the HTTP driver reaches an application: a client of its own for one go, made for the origin the
/// host bound and for nothing else.
/// <list type="bullet">
/// <item>Every connection goes to the address and port of that origin, which is the one address a session's host
/// binds an application to: 127.0.0.1, written as that number, with a port written out. Another address of this
/// computer (127.0.0.2, ::1), a name, the port 80 or 0 are not somewhere a host bound anything, and are refused
/// (<see cref="Problem"/>). No name is ever looked up: whatever host a request names, the connection is made to
/// that one address, and a request for another host or port is given no connection at all
/// (<see cref="ConnectAsync"/>). A name that comes to mean another address moves nothing.</item>
/// <item>A path becomes an address only through <see cref="AppPaths.Target"/>, held against the origin: an address
/// with a scheme, "//host", a "." or ".." part, a backslash and anything of the kind percent-encoded are refused
/// before anything is sent. What is percent-encoded and needs no encoding is sent as the character it is: the path
/// "/%41bc" is asked for as "/Abc", which is the same address written the other way.</item>
/// <item>No redirect is followed: a 3xx is a status like any other, compared with the one expected.</item>
/// <item>Nothing ambient is sent: no proxy is used (the system's and the environment's are not read), no cookie is
/// kept or sent, no credential, no header of a tracing context, no default header. A request carries its Host,
/// "Accept: application/json", "Connection: close" and, with a body, its Content-Type and Content-Length.</item>
/// <item>Each request has a connection of its own, closed after it. So the client never sends a request a second
/// time by itself: a connection kept open is never used again, and after a connection that ended before a reply
/// the client is given no second one for the same request.</item>
/// <item>A reply's body is read up to <see cref="AppHttpPolicy.MaxResponseBytes"/> and no further, the limit kept
/// while reading; nothing is decompressed. Every wait has a limit and takes the token.</item>
/// <item>A reply is one reply or none: what says its own length in more than one way, or in a way that is no
/// length, is not taken for a reply at all (<see cref="Framing"/>).</item>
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
    /// Why <paramref name="origin"/> is not somewhere this driver goes, in words; null when it is: http, the address
    /// a session's host binds to (127.0.0.1, written as that number), a port of its own written out (1 to 65535, and
    /// not 80, which no host is given), and nothing else. A name ("localhost") is refused: what it means is the
    /// resolver's to say, each time it is asked. So are this computer's other addresses (127.0.0.2, ::1): the host
    /// bound none of them, and whatever listens there is not what it started. Never throws, whatever it is given.
    /// </summary>
    public static string? Problem(Uri? origin)
    {
        if (origin == null) return "The go was given no address: the HTTP driver drives an application that answers at one.";
        if (!origin.IsAbsoluteUri || origin.Scheme != Uri.UriSchemeHttp || origin.UserInfo.Length > 0 || origin.AbsolutePath != "/" || origin.Query.Length > 0 || origin.Fragment.Length > 0)
            return "The address the go was given is not an origin over http (a scheme, a host and a port, and nothing else).";
        if (origin.HostNameType != UriHostNameType.IPv4 || !IPAddress.TryParse(origin.Host, out var address) || !address.Equals(IPAddress.Loopback))
            return "The address the go was given is not the one a session's host binds an application to (127.0.0.1, as that number). The driver looks no name up and goes nowhere else.";
        if (origin.IsDefaultPort || origin.Port is <= 0 or > 65535)
            return "The address the go was given names no port a session's host binds an application to (one of its own, written out; never 80 and never 0).";
        return null;
    }

    public AppHttpTransport(Uri origin, AppHttpPolicy policy)
    {
        if (Problem(origin) is { } problem) throw new ArgumentException(problem, nameof(origin));
        if (policy.Problem is { } unbounded) throw new ArgumentException(unbounded, nameof(policy));
        (Origin, this.policy) = (origin, policy);
        client = new HttpClient(Handler(new IPEndPoint(IPAddress.Loopback, origin.Port), policy), disposeHandler: true)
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

    /// <summary>
    /// Why what came back is not taken for one reply, in the driver's words; null when it is. A reply says where it
    /// ends in one way. Refused, as far as the client lets it be seen: a status under 200 standing as the reply (a
    /// 101 where nothing asked to switch), a Content-Length that is no plain number or is said in two different
    /// ways, a Content-Length together with a Transfer-Encoding, a Transfer-Encoding other than "chunked".
    /// Not seen, because the client reads past it or never shows it: bytes that follow a body of the length it
    /// said, on a connection that is closed after one reply and never used again; and a second reply behind the first.
    /// </summary>
    internal static string? Framing(int status, IReadOnlyList<string> lengths, IReadOnlyList<string> transfers) =>
        status is >= 100 and < 200 ? "what came back as the reply has a status that only ever comes before one (1xx)"
        : lengths.Any(l => l.Trim() is not { Length: > 0 and <= 18 } digits || !digits.All(char.IsAsciiDigit)) ? "the reply's Content-Length is no plain number"
        : lengths.Select(l => l.Trim().TrimStart('0')).Distinct(StringComparer.Ordinal).Count() > 1 ? "the reply says its length twice, differently"
        : lengths.Count > 0 && transfers.Count > 0 ? "the reply says its length both by Content-Length and by Transfer-Encoding"
        : transfers.Count > 1 || transfers.Count == 1 && !transfers[0].Trim().Equals("chunked", StringComparison.OrdinalIgnoreCase) ? "the reply's Transfer-Encoding is not \"chunked\" alone"
        : null;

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
            var headers = reply.Headers.NonValidated.Concat(reply.Content.Headers.NonValidated).SelectMany(h => h.Value.Select(line => KeyValuePair.Create(h.Key, line))).ToList();
            IReadOnlyList<string> Lines(string name) => [.. headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value)];
            if (Framing((int)reply.StatusCode, Lines("Content-Length"), Lines("Transfer-Encoding")) is { } framing)
                return No(AppHttpResult.NoReply, null, $"What came back is not taken for one reply: {framing}. Nothing of it is read.") with { Connected = true };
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
/// <param name="Observed">What was seen, as it is shown: masked, with what a step kept written as its name ("{id}"), with nothing in it left to act, and bounded.</param>
/// <param name="Why">The driver's reason in words where the comparison doesn't say it. Nothing of the reply is quoted in it.</param>
/// <param name="Reason">The same in one word (an <see cref="AppHttpWhy"/>); null where the comparison says it.</param>
/// <param name="Rule">Which rule or limit the reason is of (an <see cref="AppHttpNotJson"/>), where it is of one.</param>
internal sealed record AppHttpCompared(string Id, string Outcome, string Expected, string Observed, bool Absent, string? Why, string? Reason = null, string? Rule = null);

/// <summary>
/// One request of a go as it is kept beside the go: which step, the method, the path as the scenario wrote it
/// (with "{name}" where a captured value was filled in, and without its query), what the step was given as it is
/// shown, how long it took, what it came to and what was compared. No body is in it, of the request or of the reply.
/// </summary>
/// <param name="Result">An <see cref="AppHttpResult"/>.</param>
/// <param name="Tries">How often it was asked: more than once only for a request that only looks and got no reply.</param>
/// <param name="DurationMs">How long the whole step took: every time it was asked, and the pauses between.</param>
/// <param name="Bytes">How many bytes of the reply's body were read; null where none was.</param>
/// <param name="Inspection">It was asked only to see what the application kept after a request whose outcome is unknown: nothing compared in it is evidence.</param>
internal sealed record AppHttpExchange(string Step, string Method, string Route, string Given, string Result, int Tries, long DurationMs, int? Status, long? Bytes, string? Why, bool Inspection, IReadOnlyList<AppHttpCompared> Compared)
{
    /// <summary>How many things compared in this exchange are not in <see cref="Compared"/>, for want of room in what is kept beside the go (<see cref="AppHttpDelivery.MaxTraceBytes"/>). They are all in the evidence.</summary>
    public int LeftOut { get; init; }

    public JsonObject ToJson() => new()
    {
        ["step"] = Step, ["method"] = Method, ["route"] = Route, ["given"] = Given, ["result"] = Result, ["tries"] = Tries, ["durationMs"] = DurationMs, ["status"] = Status, ["bytes"] = Bytes, ["why"] = Why, ["inspection"] = Inspection, ["comparedLeftOut"] = LeftOut,
        ["compared"] = new JsonArray([.. Compared.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["outcome"] = c.Outcome, ["expected"] = c.Expected, ["observed"] = c.Observed, ["absent"] = c.Absent, ["reason"] = c.Reason, ["rule"] = c.Rule, ["why"] = c.Why })]),
    };
}

/// <summary>
/// What one go of the HTTP driver delivers: what it saw for each thing the scenario expects, how the go ended, and
/// beside that a record of what it did. It holds no verdict. Evidence is made of it with what only the host knows
/// (<see cref="Evidence(AppTarget, string, AppSessionReport, DateTime)"/>): which go it was, of what, what answered
/// and how the session was put away.
/// </summary>
/// <remarks>
/// Two things are made of a go, and they are not alike. The evidence holds every value that was compared as it
/// was seen, raw: a judge compares again from it, and can only from the value itself. Nothing in it is masked, so
/// whoever stores evidence, reads it or shows it has to protect it as what an application sent, and show it only
/// through the scenario's own masking (as the judge does). What is kept beside the go (<see cref="ToJson"/>) is
/// for a person to read and holds every value only as it is shown.
/// </remarks>
/// <param name="Completion">
/// An <see cref="AppCompletion"/>, by the driver's own word. Complete: every step was gone through and every
/// request that was to be sent got a status. That is not "everything was seen": a reply whose body did not come
/// whole after its status leaves its body's things not looked at in a complete go, which so can't pass and can
/// fail by what was seen. Incomplete: a request got no reply, or something was answered that the driver could not
/// look at or keep for a limit of its own or the record's, or a step could not be sent for what an earlier one kept.
/// </param>
/// <param name="Assertions">Everything the scenario expects, each once, in the order of doing. What was not looked at says so.</param>
/// <param name="Exchanges">Every request, as it is kept beside the go (<see cref="AppHttpExchange"/>).</param>
/// <param name="Unknown">The step whose request may have changed something and got no reply; null where there was none.</param>
/// <param name="Why">Why the go did not go to its end, or did not see everything, in the driver's own words; null where it did.</param>
/// <param name="Target">Where the driver went: the origin it was given, and nowhere else.</param>
/// <param name="Closed">An <see cref="AppCleanup"/> of the driver's own: whether the one thing it opened, its client with every connection, was closed. The application and the session are the host's to put away.</param>
internal sealed record AppHttpDelivery(AppPinned Pinned, string Completion, IReadOnlyList<AppAssertion> Assertions, IReadOnlyList<AppHttpExchange> Exchanges, string? Unknown, string? Why, string? Target, string Closed) : IAppDelivery
{
    /// <summary>
    /// Whether the go is to be made again from a new fixture: a request that may have changed something got no
    /// reply, so what this go's application now keeps is not what the scenario starts from. Nothing here makes
    /// that go: a fixture is a session's, and a new one is a new session.
    /// </summary>
    public bool Again => Unknown != null;

    /// <summary>The most that what is kept beside a go (<see cref="ToJson"/>) is as it is written out, in bytes.</summary>
    public const int MaxTraceBytes = 512 * 1024;

    /// <summary>What stands for a value that is left out of what is kept beside the go.</summary>
    public const string NoRoom = "(left out: no more room beside the go)", NoTime = "(left out: the driver was told to stop, or writing the go down took too long)";

    /// <summary>How many requests of the go are not in <see cref="Exchanges"/>, for want of room.</summary>
    public int LeftOut { get; init; }

    /// <summary>
    /// The evidence of this go. What the driver saw is the driver's; everything else is given by whoever ran the
    /// session, from the host's own word: which go, of what, which process and build answered, and how the session
    /// was put away. Where the host says the go did not go whole, that is how it ended, whatever the driver says.
    /// Whatever the application answered, this is a record that reads back (<see cref="AppEvidence.Read"/>) and
    /// has no <see cref="AppEvidence.Problem"/> of the driver's making: the values in it are raw (see the remarks).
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
    /// a reply, and every value in it is as it is shown (masked, bounded, with nothing left to act). Written out
    /// (<c>ToJsonString()</c>, as UTF-8) it is <see cref="MaxTraceBytes"/> bytes at most, whatever the go was: half
    /// of what an artifact service keeps of a trace, since that puts it through a pass of its own, which can make
    /// a text longer. Where a go has more to say than that, every request is named first with what it came to,
    /// then every thing compared with how it came out, in the order of doing and as far as there is room (each
    /// request says how many of its own are not there: "comparedLeftOut"), and then the values, in the order of
    /// doing, until the room ends: from there on each says <see cref="NoRoom"/>. Nothing of that touches the evidence.
    /// </summary>
    public JsonObject ToJson() => new()
    {
        ["scenario"] = Pinned.Spec.Id, ["scenarioVersion"] = Pinned.Spec.Version, ["completion"] = Completion, ["why"] = Why, ["unknownOutcome"] = Unknown, ["again"] = Again, ["target"] = Target, ["closed"] = Closed, ["exchangesLeftOut"] = LeftOut,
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
/// <para>What is not driven at all (the go is unavailable, nothing is sent, and the reason names what is wrong):
/// a scenario that is not this driver's or not approved; an address that is not the one a host binds
/// (<see cref="AppHttpTransport.Problem"/>), whatever it is, a relative one included; and a scenario with a step or
/// something expected that the evidence record can't name (<see cref="FactRules.Name"/>: at most 200 letters,
/// digits, ".", "_" and "-"; a field's path may be 400 long in a scenario), since no go of it could be written
/// down; a scenario that expects more things than a record of a go lists (<see cref="AppEvidence.MaxAssertions"/>),
/// for the same reason, and then nothing is listed as not looked at either; and a scenario with a step that keeps
/// something of its reply and expects no status of it, since whether such a step was answered is read from its
/// status.</para>
/// <para>How a go goes. The steps are done in the approved order. A reply that is not what the scenario expects is
/// a failed comparison, and the go goes on: a go that went to its end is what a failure counts from. A status in
/// the 2xx and a body that reads as JSON show nothing by themselves: only what the scenario declares is compared,
/// each thing by itself, and what was stored is read again by the steps that say so.</para>
/// <para>A status that was read is an observation, whatever happens to the body afterwards: it and the headers
/// are compared and reported as held or failed, and that is final. Where the body then did not come whole, only
/// what is expected of the body is reported as not looked at (<see cref="AppHttpWhy.BodyLost"/>); the request is
/// not asked again, the go goes on and stays a whole go (see <see cref="AppHttpDelivery"/>), so that a status that
/// failed counts as a failure and a status that held passes nothing by itself.</para>
/// <para>What a step keeps. An answered, whole reply that lacks it has failed: the field is not there (reported
/// as absent), is null (reported as null), is of another sort (reported as it is), or the body is not JSON
/// (reported as null, with <see cref="AppHttpWhy.NotJson"/> beside the go). A later step whose path needs that
/// value is not sent and what it expects is not looked at; the go stays whole, since the step that was to keep it
/// has failed and says so itself. A value that was kept and can't stand in a path ("b/2") is another matter:
/// nothing failed that the scenario declares, the step is not sent, and the go is incomplete.</para>
/// <para>Limits of the driver's own are never reported as something missing. A body longer or deeper than is
/// read, and a value read whole that the record can't keep, are reported as not looked at with the limit named
/// (<see cref="AppHttpWhy"/>); the go goes on, and ends as incomplete. A record keeps one thing seen whole up to
/// <see cref="AppEvidence.MaxValue"/> characters and is one file of <see cref="FactObject.MaxBytes"/> bytes at
/// most: the driver counts what it reports against that file as it is written out, and what no longer fits with
/// everything seen before it in the go is not looked at for the same reason, in the order of doing. So the
/// evidence of a go always reads back, whatever was answered.</para>
/// <para>No reply. A request that only looks (<c>getJson</c>, which the driver's actions declare as changing
/// nothing) is asked again a bounded number of times (<see cref="AppHttpPolicy.ObservationRetries"/>), each within
/// the step's time and all within the scenario's, as long as no status was read. If still nothing came, what it
/// expects was not looked at and the go ends as incomplete. That is never a failed comparison: an application that
/// did not answer has not answered wrongly, and whether it was up at all is the host's to say, which looked before
/// the driver and looks after it. The driver itself reads no readiness. What came back and can't be taken as one
/// reply (<see cref="AppHttpTransport.Framing"/>) is no reply, for a request that only looks as for any other.</para>
/// <para>A lost reply to a request that may change something (<c>postJson</c>): a connection was made and no
/// status came back, in the step's time or because the connection ended. The request may have arrived. It is an
/// unknown outcome (<see cref="AppHttpResult.UnknownOutcome"/>): the request is never sent again; what the step
/// expects is reported as not looked at; each later step that only looks is asked once, and once only, to see
/// what the application now keeps, and that is kept beside the go (<see cref="AppHttpExchange.Inspection"/>) and
/// is no evidence; every later thing is reported as not looked at and the go ends as incomplete, to be made again
/// from a new fixture (<see cref="AppHttpDelivery.Again"/>). So a judge reads neither a pass nor a failure of the
/// change from it. Where no connection was made at all, nothing left this process: nothing is unknown, and the go
/// ends as incomplete all the same. A driver told to stop while such a request is under way says the same of it,
/// and asks nothing more.</para>
/// <para>What is kept beside the go is masked by value as well as by name. Every text the scenario's masking
/// hides anywhere in the go (under a name that says a secret, in what was given, expected or seen) is hidden
/// everywhere in that go's record: as a whole value whatever its length, and as a part of another text where it
/// is at least four characters long ("Bearer …" under a name that says nothing). The masks are those of
/// <see cref="AppSecrets.View"/>, one view for the go, so one text has one number. What a step kept is written as
/// its name ("{id}") where it is kept and where it is compared with, and inside any other text where it is from
/// eight to <see cref="AppPaths.MaxCaptured"/> characters long: what is longer can stand in no path and is no
/// id, and is not looked for. The evidence is not masked (see <see cref="AppHttpDelivery"/>).</para>
/// <para>Writing a go down is bounded like the go. A value is looked through only as far as it is shown (400
/// characters, 1000 for what a step was given), and a text to be hidden is looked for from its first 64
/// characters, so the work grows with what was read and not with its square. All of it is counted, and has a
/// time: past <c>MostWork</c> characters of work or five seconds, and past a small allowance once the driver was
/// told to stop, every value not yet written says <see cref="AppHttpDelivery.NoTime"/> instead, the requests and
/// how each thing came out are still listed, and the driver ends. A value that a step kept is held whole for the
/// later steps and is never longer than a reply that is read (<see cref="AppHttpPolicy.MaxResponseBytes"/>).</para>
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
    /// Whatever <paramref name="bound"/> is, there is a delivery afterwards.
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
        finally { delivery = go.Delivered(whole, ct); }
    }

    /// <summary>One go, with everything it keeps while it runs.</summary>
    private sealed class Go(AppPinned pinned, AppHttpPolicy policy, AppBound bound)
    {
        private const int MaxShown = 400, MaxGiven = 1000, LeastPart = 4, LeastKeptPart = 8, MostKeptPart = AppPaths.MaxCaptured;

        /// <summary>How far a text to be hidden is read before it is compared whole, and how much work writing a go down may be: in all, and once the driver was told to stop.</summary>
        private const int FormRead = 64;
        private const long MostWork = 64L * 1024 * 1024, StopWork = 2L * 1024 * 1024;
        private static readonly TimeSpan MostTime = TimeSpan.FromSeconds(5);

        /// <summary>One thing compared, with where it stands for the masking by name and, where it is what a step kept, under which name.</summary>
        private sealed record Part(AppExpected Expected, AppHttpSeen Seen, string[] Under, string? ByName);

        /// <summary>One request as it was made, before anything of it is shown.</summary>
        private sealed record Made(string Step, string Method, string Route, string Given, string Result, int Tries, long Ms, int? Status, long? Bytes, string? Why, bool Inspection, IReadOnlyList<Part> Parts);

        private static readonly Regex AMask = new(@"\G\(not shown #[0-9]+, [^()]{1,60}\)", RegexOptions.CultureInvariant);

        private readonly List<AppAssertion> assertions = [];
        private readonly List<Made> made = [];
        private readonly Dictionary<string, string> captured = new(StringComparer.Ordinal);
        private readonly HashSet<string> inspected = new(StringComparer.Ordinal);
        private readonly Stopwatch watch = new();
        private IReadOnlyList<AppExpected> expected = [];
        private string? completion, why, unknown, flaw;
        /// <summary>How much more of what is seen fits the record's file of this go, as that file is written.</summary>
        private long room;
        private bool opened;
        private int ordinal;

        private AppSpec Spec => pinned.Spec;
        private TimeSpan Left => TimeSpan.FromSeconds(Spec.TimeoutSeconds) - watch.Elapsed;

        public AppHttpDelivery Delivered(bool whole, CancellationToken ct)
        {
            const string Failed = "The driver itself failed: what it reported can't be relied on.";
            string? where;
            try { where = bound.Origin is { IsAbsoluteUri: true } origin ? origin.GetLeftPart(UriPartial.Authority) : null; }
            catch (InvalidOperationException) { where = null; }
            IReadOnlyList<AppHttpExchange> trace;
            var leftOut = 0;
            // What stands beside the requests in what is kept, counted with them; the longer of the two things that may be said of the go.
            var head = 1024 + Cost(Spec.Id) + Math.Max(Cost(why ?? flaw), Cost(Failed)) + Cost(unknown) + Cost(where);
            try { (trace, leftOut) = Trace(AppHttpDelivery.MaxTraceBytes - head, ct); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException or FactRefused) { (trace, leftOut, whole) = ([], made.Count, false); }
            return new(pinned, whole ? completion ?? (flaw == null ? AppCompletion.Complete : AppCompletion.Incomplete) : AppCompletion.Unreliable, [.. assertions], trace, unknown,
                whole ? why ?? flaw : Failed, where, opened ? AppCleanup.Complete : AppCleanup.NotRun) { LeftOut = leftOut };
        }

        private IReadOnlyList<AppExpected>? declared;

        /// <summary>What the scenario expects, as far as that can be said of it. Worked out once.</summary>
        private IReadOnlyList<AppExpected> Declared()
        {
            try { return declared ??= AppActions.Expected(Spec); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException or KeyNotFoundException) { return declared = []; }
        }

        /// <summary>Why this scenario is not one this driver is given, in words; null when it is.</summary>
        private string? Unfit() =>
            policy.Problem is { } unbounded ? unbounded
            : Spec.Driver != AppDriverName.Http || pinned.Driver.Id != AppDriverName.Http ? "The scenario is not one for the HTTP driver."
            : !Spec.Pinned ? "The scenario is not pinned and approved: nothing says what it runs with, so it is not driven."
            : Spec.DriverVersion != Version || pinned.Driver.Version != Version ? $"The scenario was approved for another version of the HTTP driver than this one ({Version.ToString(CultureInfo.InvariantCulture)})."
            : AppActions.Problem(Spec) is { } refused ? "The scenario is not one its driver can be given: " + AppText.Shown(refused.Why, MaxGiven)
            // A record of a go lists so many things and no more (the record's own limit): one of more is refused whole when it is read, so such a go would be
            // evidence of nothing. The scenario's rules refuse it too by now (above, and at approval), so this is defence in depth like the two below it.
            : Declared().Count > AppEvidence.MaxAssertions
                ? $"The scenario expects {Declared().Count.ToString(CultureInfo.InvariantCulture)} things, and a record of a go lists {AppEvidence.MaxAssertions.ToString(CultureInfo.InvariantCulture)} at most: no go of it could be written down and read again, so nothing was sent."
            // The two below are defence in depth, and with the rules as they are nothing reaches them: the scenario's own rules (AppActions.Problem,
            // above, which approval goes by too) refuse a name a record can't write and a step that keeps a value with no status, and a scenario
            // changed after it was approved is refused there as that. They stay so that what the driver promises (every delivery can be written
            // down, and "answered" is read from a status) does not rest on another file's rule staying as it is. No test reaches them.
            : Declared().FirstOrDefault(x => !FactRules.Name(x.Step) || !FactRules.Name(x.Id)) is { } unnamed
                ? $"The evidence record can't name what the scenario expects as {AppText.Shown(unnamed.Step + "/" + unnamed.Id, 500)} "
                    + $"({(unnamed.Step.Length + 0).ToString(CultureInfo.InvariantCulture)} and {unnamed.Id.Length.ToString(CultureInfo.InvariantCulture)} characters): a step and each thing expected of it are named in at most 200 letters, digits, \".\", \"_\" and \"-\". No go of this scenario could be written down, so nothing was sent."
            : Declared().FirstOrDefault(x => x.Id.StartsWith("capture.", StringComparison.Ordinal) && !Declared().Any(y => y.Step == x.Step && y.Id == "status")) is { Step: var silent }
                ? $"The step {AppText.Shown(silent, 200)} keeps something of its reply and expects no status of it: whether it was answered is read from its status, so a step that keeps something says which status it expects. Nothing was sent."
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
                // Nothing is tried. What it expects, as far as that can be said and written down, was not looked at.
                End(AppCompletion.Unavailable, unfit);
                // (Not where they are more than a record lists: a list of them would make what is delivered unreadable, which is what was refused.)
                if (Declared().Count <= AppEvidence.MaxAssertions)
                    foreach (var x in Declared().Where(x => FactRules.Name(x.Step) && FactRules.Name(x.Id))) Report(x, AppHttpSeen.NotObserved());
                return;
            }
            expected = Declared();
            // A record's file has a size, and a go's evidence is one file: what the scenario expects is in it whatever is seen, with the names of each thing and the record's own head.
            room = FactObject.MaxBytes - 64 * 1024 - expected.Sum(x => Written(x.Expected) + 1024L);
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
                    if (!inspected.Contains(step.Id)) Keep(step, asked, AppHttpResult.NotReached, 0, 0, null, "The go had ended before this step.", false, []);
                    continue;
                }
                var (reply, tries, ms) = await AskAsync(transport, asked, again: true, ct);
                switch (reply.Result)
                {
                    case AppHttpResult.Answered or AppHttpResult.CutShort:
                        // A status was read: it counts, and so does every header, whatever became of the body. The go goes on.
                        List<Part> seen = [.. Compare(asked, mine, reply, keep: true).Select(Fit)];
                        foreach (var part in seen)
                        {
                            Report(part.Expected, part.Seen);
                            if (AppHttpWhy.Limit(part.Seen.Outcome, part.Seen.Reason))
                                flaw ??= $"The step {step.Id} was answered, and {part.Expected.Id} of its reply was not looked at ({part.Seen.Reason}). {part.Seen.Why} That is a limit of the driver's or of the record's, and says nothing of the application: the go did not see everything.";
                        }
                        Keep(step, asked, reply.Result, tries, ms, reply, reply.Why, false, seen);
                        break;
                    case AppHttpResult.NotSent:
                        foreach (var x in mine) Report(x, AppHttpSeen.NotObserved());
                        Keep(step, asked, reply.Result, tries, ms, reply, reply.Why, false, []);
                        // Not sent for want of what an earlier step was to keep: that step has failed and says so itself, and the go goes on, whole.
                        if (reply.Code == AppRefused.UndeclaredSubstitution) break;
                        // Not sent because what an earlier step did keep can't stand in a path: nothing the scenario declares has failed by that. The go goes on and is not whole.
                        if (reply.Code == AppRefused.CapturedValue) flaw ??= $"The step {step.Id} was not sent. {reply.Why}";
                        // Anything else the driver could not do, and the go ends there.
                        else End(AppCompletion.Incomplete, $"The step {step.Id} was not sent. {reply.Why}");
                        break;
                    case AppHttpResult.Stopped:
                        foreach (var x in mine) Report(x, AppHttpSeen.NotObserved());
                        Keep(step, asked, reply.Result, tries, ms, reply, reply.Why, false, []);
                        // Told to stop with a request under way that may change something: whether it did is as little known as when its reply is lost. Nothing more is asked, since the driver is to end.
                        if (asked.Changes && reply.Connected) unknown = step.Id;
                        End(AppCompletion.Interrupted, asked.Changes && reply.Connected ? $"The driver was told to stop while the step {step.Id} was under way: it may have changed what the application keeps, and whether it did is not known." : "The driver was told to stop.");
                        break;
                    default:
                        foreach (var x in mine) Report(x, AppHttpSeen.NotObserved());
                        var lost = asked.Changes && reply.Result == AppHttpResult.NoReply;
                        Keep(step, asked, lost ? AppHttpResult.UnknownOutcome : reply.Result, tries, ms, reply, reply.Why, false, []);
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

        /// <summary>After a request whose outcome is unknown: each later step that only looks, asked once and never again, for what the application now keeps. Nothing of it is evidence.</summary>
        private async Task InspectAsync(AppHttpTransport transport, int from, IReadOnlyList<AppAction> actions, CancellationToken ct)
        {
            for (var i = from; i < Spec.Steps.Count && !ct.IsCancellationRequested && Left > TimeSpan.Zero; i++)
            {
                var step = Spec.Steps[i];
                using var asked = Asked.Of(step, actions);
                if (asked.Changes) continue;
                var (reply, tries, ms) = await AskAsync(transport, asked, again: false, ct);
                inspected.Add(step.Id);
                var seen = reply.Result is AppHttpResult.Answered or AppHttpResult.CutShort ? Compare(asked, [.. expected.Where(x => x.Step == step.Id)], reply, keep: false) : [];
                Keep(step, asked, reply.Result, tries, ms, reply, reply.Why, true, seen);
                if (reply.Result == AppHttpResult.Stopped) return;
            }
        }

        /// <summary>
        /// A step's request: once where it may change something or <paramref name="again"/> says so, and otherwise
        /// again while no reply came at all, as often as the policy says and within the scenario's time. A request
        /// that got a status is never asked again, whatever became of its body. With how often it was asked and
        /// how long all of it took.
        /// </summary>
        private async Task<(AppHttpReply Reply, int Tries, long Ms)> AskAsync(AppHttpTransport transport, Asked asked, bool again, CancellationToken ct)
        {
            var more = asked.Changes || !again ? 0 : policy.ObservationRetries;
            var whole = Stopwatch.StartNew();
            for (var tries = 1; ; tries++)
            {
                var within = asked.Within ?? policy.Step;
                var reply = await transport.SendAsync(asked.Changes ? HttpMethod.Post : HttpMethod.Get, asked.Path, captured, asked.Body, asked.ReadsBody, within < Left ? within : Left, ct);
                if (reply.Result is not (AppHttpResult.NoReply or AppHttpResult.Unreached) || tries > more || Left <= policy.RetryPause) return (reply, tries, whole.ElapsedMilliseconds);
                try { await Task.Delay(policy.RetryPause, ct); }
                catch (OperationCanceledException) { return (reply with { Result = AppHttpResult.Stopped, Why = "The driver was told to stop." }, tries, whole.ElapsedMilliseconds); }
            }
        }

        /// <summary>What a reply holds of everything the step expects, each compared. With <paramref name="keep"/>, what the step keeps is kept for later steps, whole.</summary>
        private List<Part> Compare(Asked asked, IReadOnlyList<AppExpected> mine, AppHttpReply reply, bool keep)
        {
            var seen = new List<Part>();
            AppHttpJson? json = null;
            try
            {
                AppHttpJson Json() => json ??= AppHttpJson.Read(reply.Lines("Content-Type"), reply.Lines("Content-Encoding"), reply.Body, reply.TooLong);
                foreach (var x in mine)
                {
                    using var want = JsonDocument.Parse(x.Expected);
                    AppHttpSeen one;
                    string[] under;
                    string? byName = null;
                    if (x.Id == "status") (one, under) = (AppHttpCompare.Status(want.RootElement, reply.Status ?? 0), []);
                    else if (x.Id.StartsWith("header.", StringComparison.Ordinal))
                        (one, under) = (AppHttpCompare.Header(want.RootElement, reply.Header(x.Id["header.".Length..])), ["expect", "headers", x.Id["header.".Length..]]);
                    else if (x.Id.StartsWith("json.", StringComparison.Ordinal))
                    {
                        under = ["body", .. x.Id["json.".Length..].Split('.')];
                        // The status was read and the body did not come whole: nothing of the body was looked at.
                        one = reply.Result == AppHttpResult.CutShort ? AppHttpSeen.NotObserved(AppHttpWhy.BodyLost, why: reply.Why) : AppHttpCompare.Field(want.RootElement, Json(), x.Id["json.".Length..], captured);
                        if (want.RootElement.ValueKind == JsonValueKind.Object && want.RootElement.TryGetProperty("captured", out var named) && named.ValueKind == JsonValueKind.String
                            && captured.TryGetValue(named.GetString()!, out var kept) && kept == one.Actual) byName = named.GetString();
                    }
                    else
                    {
                        var name = x.Id["capture.".Length..];
                        under = ["body", .. asked.Captures[name].Split('.')];
                        string? whole = null;
                        one = reply.Result == AppHttpResult.CutShort ? AppHttpSeen.NotObserved(AppHttpWhy.BodyLost, why: reply.Why) : AppHttpCompare.Capture(Json(), asked.Captures[name], out whole);
                        if (whole != null)
                        {
                            byName = name;
                            if (keep) captured[name] = whole;
                        }
                    }
                    seen.Add(new Part(x, one, under, byName));
                }
            }
            finally { json?.Dispose(); }
            return seen;
        }

        /// <summary>How long <paramref name="json"/> is in a record's file as it is written out, where a quote inside a text and a character outside ASCII are written as six.</summary>
        private static long Written(string json)
        {
            if (json.Length <= 64) return json.Length * 6L;
            try { return JsonNode.Parse(json)?.ToJsonString().Length ?? 4; }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException) { return json.Length * 6L; }
        }

        /// <summary>
        /// <paramref name="part"/> where what was seen still fits the record's file with everything seen before it in
        /// the go, and otherwise as not looked at (<see cref="AppHttpWhy.TooLargeToKeep"/>): a record that would be
        /// refused when it is read back shows nothing at all, and the things seen before it are worth more than that.
        /// </summary>
        private Part Fit(Part part)
        {
            var cost = Written(part.Seen.Actual);
            if (cost <= room)
            {
                room -= cost;
                return part;
            }
            return part with
            {
                ByName = null,
                Seen = AppHttpSeen.NotObserved(AppHttpWhy.TooLargeToKeep, why: $"What was read fits no more into the record of this go, whose file is {FactObject.MaxBytes} bytes at most with everything seen before it. It is reported as not looked at."),
            };
        }

        private void Report(AppExpected x, AppHttpSeen seen) => assertions.Add(new AppAssertion(x.Step, x.Id, ++ordinal, seen.Outcome, x.Expected, seen.Actual, seen.Absent, seen.Cut));

        private void Keep(AppStep step, Asked asked, string result, int tries, long ms, AppHttpReply? reply, string? because, bool inspection, IReadOnlyList<Part> seen)
        {
            var at = asked.Path.IndexOf('?');
            made.Add(new Made(step.Id, asked.Changes ? "POST" : "GET", at < 0 ? asked.Path : asked.Path[..at], step.Arguments, result, tries, ms,
                reply?.Status, reply is { Result: AppHttpResult.Answered } && asked.ReadsBody ? reply.Body.Length : null, because, inspection, seen));
        }

        // ---------------------------------------------------------------- what is shown

        /// <summary>The work of writing a go down, counted in characters gone through, and its time: it has an end whatever was read, and a near one once the driver was told to stop.</summary>
        private sealed class Effort(CancellationToken ct)
        {
            private readonly Stopwatch clock = Stopwatch.StartNew();
            private long work;

            /// <summary>Whether no more is to be done. Once it is so it stays so.</summary>
            public bool Spent { get; private set; }

            /// <summary>Counts <paramref name="characters"/> of work that is about to be done; false when it is not to be done.</summary>
            public bool Spend(long characters)
            {
                work += characters;
                if (work > (ct.IsCancellationRequested ? StopWork : MostWork) || clock.Elapsed > MostTime) Spent = true;
                return !Spent;
            }
        }

        /// <summary>
        /// The texts that are replaced wherever they stand, each with what is written in its place, kept by their
        /// first <see cref="FormRead"/> characters so that what stands at one place of a text is found by reading
        /// that far and no further, however many they are. Only one that begins so is compared whole.
        /// </summary>
        private sealed class Forms
        {
            private readonly Dictionary<(int Node, char Next), int> steps = [];
            private readonly List<List<(string Form, string With)>?> ends = [null];
            private readonly HashSet<string> known = new(StringComparer.Ordinal);

            public bool None => known.Count == 0;

            /// <summary>The first that is said of a text holds: a later one of the same text is not taken.</summary>
            public void Add(string form, string with)
            {
                if (form.Length == 0 || !known.Add(form)) return;
                var node = 0;
                for (var i = 0; i < form.Length && i < FormRead; i++)
                {
                    if (!steps.TryGetValue((node, form[i]), out var next))
                    {
                        steps[(node, form[i])] = next = ends.Count;
                        ends.Add(null);
                    }
                    node = next;
                }
                (ends[node] ??= []).Add((form, with));
            }

            /// <summary>After the last <see cref="Add"/>: the longest first wherever several end at one place.</summary>
            public void Ready()
            {
                foreach (var here in ends) here?.Sort((a, b) => b.Form.Length.CompareTo(a.Form.Length));
            }

            /// <summary>The longest of them that stands in <paramref name="text"/> at <paramref name="at"/>, with what is written for it; a length of 0 where none does.</summary>
            public (int Length, string With) At(string text, int at, Effort effort)
            {
                (int Length, string With) best = (0, "");
                var (node, read) = (0, 0);
                for (; at + read < text.Length && read < FormRead; read++)
                {
                    if (!steps.TryGetValue((node, text[at + read]), out var next)) break;
                    node = next;
                    if (ends[node] is not { } here) continue;
                    var so = read + 1;   // that many characters of each of them stand here
                    foreach (var (form, with) in here)
                    {
                        if (form.Length <= best.Length) break;
                        if (form.Length > text.Length - at) continue;
                        if (form.Length > so)
                        {
                            if (!effort.Spend(form.Length / 64 + 1)) return (0, "");
                            if (string.CompareOrdinal(text, at + so, form, so, form.Length - so) != 0) continue;
                        }
                        best = (form.Length, with);
                        break;
                    }
                }
                effort.Spend(read + 1);
                return best;
            }
        }

        private static string Bound(string shown, int max)
        {
            if (shown.Length <= max) return shown;
            var end = char.IsHighSurrogate(shown[max - 1]) ? max - 1 : max;
            return $"{shown[..end]}… ({shown.Length.ToString(CultureInfo.InvariantCulture)} characters)";
        }

        private static string[] Where(AppExpected x) =>
            x.Id.StartsWith("json.", StringComparison.Ordinal) ? ["expect", "json", x.Id["json.".Length..]]
            : x.Id.StartsWith("header.", StringComparison.Ordinal) ? ["expect", "headers", x.Id["header.".Length..]]
            : [];

        /// <summary><paramref name="value"/> (canonical JSON) standing under <paramref name="under"/>, the names from the top of a step down to it.</summary>
        private static JsonNode? Standing(string[] under, string value)
        {
            var node = JsonNode.Parse(value);
            for (var i = under.Length - 1; i >= 0; i--) node = new JsonObject { [under[i]] = node };
            return node;
        }

        /// <summary>The texts of <paramref name="was"/> that stand masked in <paramref name="shown"/>, which is the same thing as the store shows it.</summary>
        private static void Collect(JsonNode? was, JsonNode? shown, HashSet<string> found)
        {
            switch (was, shown)
            {
                case (JsonObject a, JsonObject b):
                    foreach (var (name, value) in a) Collect(value, b[name], found);
                    break;
                case (JsonArray a, JsonArray b) when a.Count == b.Count:
                    for (var i = 0; i < a.Count; i++) Collect(a[i], b[i], found);
                    break;
                case (JsonValue a, JsonValue b) when a.GetValueKind() == JsonValueKind.String && b.GetValueKind() == JsonValueKind.String:
                    var (text, masked) = (a.GetValue<string>(), b.GetValue<string>());
                    if (text != masked && masked.StartsWith("(not shown #", StringComparison.Ordinal) && masked.EndsWith(')')) found.Add(text);
                    break;
            }
        }

        /// <summary>Every text the store masks in <paramref name="json"/>, asked with a view that is thrown away.</summary>
        private static void Find(JsonNode? was, HashSet<string> found)
        {
            try
            {
                if (was != null && new AppSecrets.View().Shown(Canonical.Text(was)) is { } shown) Collect(was, JsonNode.Parse(shown), found);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException or FactRefused) { }
        }

        /// <summary>A text as it stands inside JSON that is shown: escaped as JSON escapes it, and with what is not seen written out.</summary>
        private static string Inside(string text) => AppText.Json(Canonical.Text(JsonValue.Create(text)))![1..^1];

        /// <summary>
        /// <paramref name="text"/> as far as it is shown (<paramref name="max"/> characters, and then how long all of
        /// it is: what is shown and the rest as it stood), with every one of <paramref name="forms"/> replaced in it,
        /// in one reading from left to right: a mask that stands already, and what was put in, are not read again.
        /// What lies past what is shown is not read at all. Null where the work was not to be done.
        /// </summary>
        private static string? Shown(string text, Forms forms, int max, Effort effort)
        {
            if (forms.None) return Bound(text, max);
            var result = new StringBuilder(Math.Min(text.Length, max + 64));
            var i = 0;
            while (i < text.Length && result.Length <= max)
            {
                if (text[i] == '(' && AMask.Match(text, i) is { Success: true } mask)
                {
                    result.Append(mask.Value);
                    i += mask.Length;
                    continue;
                }
                var (length, with) = forms.At(text, i, effort);
                if (effort.Spent) return null;
                if (length > 0)
                {
                    result.Append(with);
                    i += length;
                }
                else result.Append(text[i++]);
            }
            if (i >= text.Length) return Bound(result.ToString(), max);
            var end = char.IsHighSurrogate(result[max - 1]) ? max - 1 : max;
            return $"{result.ToString(0, end)}… ({(result.Length + (long)(text.Length - i)).ToString(CultureInfo.InvariantCulture)} characters)";
        }

        /// <summary>No less than <paramref name="text"/> is in bytes where what is kept beside a go is written out: a character outside plain ASCII, a quote and what else is written as an escape are counted as six.</summary>
        private static long Cost(string? text)
        {
            if (text == null) return 4;
            long cost = 2;
            foreach (var c in text) cost += c is >= ' ' and < (char)127 and not ('"' or '\\' or '&' or '\'' or '+' or '<' or '>' or '`') ? 1 : 6;
            return cost;
        }

        /// <summary>
        /// Every request of the go as it is kept beside it, within <paramref name="room"/> bytes as it is written
        /// out, and how many requests found no room at all. First every text the store masks anywhere in the go is
        /// found; then everything is shown in one view, masked by name as the store masks, and by value wherever
        /// one of those texts stands again, also as a part of another text. The work is counted
        /// (<see cref="Effort"/>): where it is not to be done, for its amount, its time or because the driver was
        /// told to stop, a value says so in its place, and no value is ever shown that was not looked through
        /// against every text that is hidden.
        /// </summary>
        private (List<AppHttpExchange> Exchanges, int LeftOut) Trace(long room, CancellationToken ct)
        {
            var effort = new Effort(ct);
            var secret = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in made)
            {
                if (!effort.Spend(m.Given.Length)) break;
                try { Find(JsonNode.Parse(m.Given), secret); }
                catch (JsonException) { }
                foreach (var p in m.Parts)
                {
                    if (!effort.Spend((long)p.Expected.Expected.Length + p.Seen.Actual.Length)) break;
                    try
                    {
                        Find(Standing(Where(p.Expected), p.Expected.Expected), secret);
                        Find(Standing(p.Under, p.Seen.Actual), secret);
                    }
                    catch (JsonException) { }
                }
                if (effort.Spent) break;
            }
            var view = new AppSecrets.View();
            var forms = new Forms();
            if (!effort.Spent)
            {
                foreach (var text in secret.OrderBy(s => s, StringComparer.Ordinal))
                {
                    if (!effort.Spend(text.Length)) break;
                    var mask = view.Mask(text);
                    // Any length where it is the whole of a value; as a part of another text only where it is long enough to be no accident.
                    forms.Add("\"" + Inside(text) + "\"", "\"" + mask + "\"");
                    if (text.Length < LeastPart) continue;
                    forms.Add(Inside(text), mask);
                    forms.Add(text, mask);
                }
                foreach (var (name, whole) in captured.OrderBy(c => c.Key, StringComparer.Ordinal))
                {
                    // What is longer than anything that can stand in a path is no id: it is its name where it is kept and compared with, and is not looked for elsewhere.
                    if (whole.Length > MostKeptPart * 6 + 2) continue;
                    var text = whole.StartsWith('"') ? JsonNode.Parse(whole)!.GetValue<string>() : whole;
                    if (text.Length is < LeastKeptPart or > MostKeptPart) continue;
                    forms.Add(Inside(text), "{" + name + "}");
                    forms.Add(text, "{" + name + "}");
                }
                forms.Ready();
            }

            // Nothing below shows a value once the work is not to be done: the texts to hide may then not all be known.
            string Replaced(string text, int max) => effort.Spent ? AppHttpDelivery.NoTime : Shown(text, forms, max, effort) ?? AppHttpDelivery.NoTime;

            string Value(string[] under, string value, int max)
            {
                if (!effort.Spend(value.Length)) return AppHttpDelivery.NoTime;
                try
                {
                    var shown = view.Shown(Canonical.Text(Standing(under, value))) ?? "";
                    var before = string.Concat(under.Select(name => "{" + AppText.Json(Canonical.Text(JsonValue.Create(AppSecrets.View.Literal(name)))) + ":"));
                    return shown.StartsWith(before, StringComparison.Ordinal) && shown.Length >= before.Length + under.Length ? Replaced(shown[before.Length..^under.Length], max) : view.Mask(value);
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException or FactRefused) { return view.Mask(value); }
            }

            // The room is given out in three rounds, each in the order of doing: every request with what it came to; every thing compared with how it came out; then the values.
            var noRoom = Cost(AppHttpDelivery.NoRoom);
            var listed = 0;
            for (; listed < made.Count; listed++)
            {
                var bare = 256 + Cost(made[listed].Step) + Cost(made[listed].Method) + Cost(made[listed].Result) + 2 * noRoom;
                if (bare > room) break;
                room -= bare;
            }
            var counts = new int[listed];
            for (var (k, full) = (0, false); k < listed && !full; k++)
                foreach (var p in made[k].Parts)
                {
                    var bare = 96 + Cost(p.Expected.Id) + Cost(p.Seen.Outcome) + Cost(p.Seen.Reason) + Cost(p.Seen.Rule) + 2 * noRoom;
                    if (bare > room)
                    {
                        full = true;
                        break;
                    }
                    room -= bare;
                    counts[k]++;
                }
            var dry = false;
            string Room(Func<string> shown)
            {
                if (dry) return AppHttpDelivery.NoRoom;
                var text = shown();
                if (Cost(text) - noRoom > room)
                {
                    dry = true;
                    return AppHttpDelivery.NoRoom;
                }
                room -= Cost(text) - noRoom;
                return text;
            }
            string? Said(string? because)
            {
                if (because == null) return null;
                if (!dry && Cost(because = Bound(because, MaxGiven)) - 4 <= room)
                {
                    room -= Cost(because) - 4;
                    return because;
                }
                dry = true;
                if (noRoom - 4 > room) return null;
                room -= noRoom - 4;
                return AppHttpDelivery.NoRoom;
            }

            var exchanges = new List<AppHttpExchange>(listed);
            for (var k = 0; k < listed; k++)
            {
                var m = made[k];
                var route = Room(() => Replaced(m.Route, MaxGiven));
                var given = Room(() => effort.Spend(m.Given.Length) ? Replaced(view.Shown(m.Given) ?? "", MaxGiven) : AppHttpDelivery.NoTime);
                var because = Said(m.Why);
                var compared = new List<AppHttpCompared>(counts[k]);
                foreach (var p in m.Parts.Take(counts[k]))
                {
                    var expected = Room(() => Value(Where(p.Expected), p.Expected.Expected, MaxShown));
                    var observed = Room(() => p.ByName != null ? "{" + p.ByName + "}" : Value(p.Under, p.Seen.Actual, MaxShown));
                    compared.Add(new AppHttpCompared(p.Expected.Id, p.Seen.Outcome, expected, observed, p.Seen.Absent, Said(p.Seen.Why), p.Seen.Reason, p.Seen.Rule));
                }
                exchanges.Add(new AppHttpExchange(m.Step, m.Method, route, given, m.Result, m.Tries, m.Ms, m.Status, m.Bytes, because, m.Inspection, compared) { LeftOut = m.Parts.Count - counts[k] });
            }
            return (exchanges, made.Count - listed);
        }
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
