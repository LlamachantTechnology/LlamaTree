using System.Net;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>The limits the HTTP driver keeps to. Shape only: nothing is held to them yet.</summary>
internal sealed record AppHttpPolicy(TimeSpan Connect, TimeSpan Step, int MaxRequestBytes, int MaxResponseBytes, int MaxHeaderKilobytes, int ObservationRetries, TimeSpan RetryPause)
{
    public static AppHttpPolicy Default { get; } = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), 64 * 1024, 1024 * 1024, 64, 2, TimeSpan.FromMilliseconds(200));

    public string? Problem => null;
}

/// <summary>What one request came to, apart from anything the reply said.</summary>
internal static class AppHttpResult
{
    public const string Answered = "answered", CutShort = "cutShort", NotSent = "notSent", Unreached = "unreached", NoReply = "noReply", UnknownOutcome = "unknownOutcome", Stopped = "stopped", NotReached = "notReached";
}

/// <summary>What <see cref="AppHttpTransport.SendAsync"/> came to.</summary>
internal sealed record AppHttpReply(string Result, string? Code, string? Why, int? Status, IReadOnlyList<KeyValuePair<string, string>> Headers, byte[] Body, bool TooLong, long DurationMs, bool Connected = false);

/// <summary>The one way the HTTP driver reaches an application. Shape only: it sends nothing yet.</summary>
internal sealed class AppHttpTransport(Uri origin, AppHttpPolicy policy) : IDisposable
{
    public const string BodyTooLong = "body_too_long";

    public Uri Origin => origin;

    public static string? Problem(Uri? origin) => null;

    internal static SocketsHttpHandler Handler(IPEndPoint pinned, AppHttpPolicy policy) => new();

    internal static ValueTask<Stream> ConnectAsync(IPEndPoint pinned, DnsEndPoint asked, CancellationToken ct) => throw new NotSupportedException("The HTTP driver's connections are not written yet.");

    public Task<AppHttpReply> SendAsync(HttpMethod method, string path, IReadOnlyDictionary<string, string>? captured, byte[]? body, bool readBody, TimeSpan within, CancellationToken ct) =>
        Task.FromResult(new AppHttpReply("", null, policy.Problem, null, [], [], false, 0));

    public void Dispose() { }
}

/// <summary>One thing compared in an exchange, as it is kept beside a go.</summary>
internal sealed record AppHttpCompared(string Id, string Outcome, string Expected, string Observed, bool Absent, string? Why);

/// <summary>One request of a go as it is kept beside the go.</summary>
internal sealed record AppHttpExchange(string Step, string Method, string Route, string Given, string Result, int Tries, long DurationMs, int? Status, long? Bytes, string? Why, bool Inspection, IReadOnlyList<AppHttpCompared> Compared);

/// <summary>What one go of the HTTP driver delivers. Shape only: no evidence is made of it yet.</summary>
internal sealed record AppHttpDelivery(AppPinned Pinned, string Completion, IReadOnlyList<AppAssertion> Assertions, IReadOnlyList<AppHttpExchange> Exchanges, string? Unknown, string? Why, string? Target, string Closed)
{
    public bool Again => false;

    public AppEvidence Evidence(AppTarget of, string evidenceId, string invocationId, AppObserved observed, string hostCompletion, string hostCleanup, DateTime at) =>
        throw new NotSupportedException("The HTTP driver's evidence is not written yet.");

    public AppEvidence Evidence(AppTarget of, string evidenceId, AppSessionReport report, DateTime at) => Evidence(of, evidenceId, report.InvocationId, report.Observed, report.Completion, report.Cleanup, at);

    public JsonObject ToJson() => [];
}

/// <summary>The HTTP driver. Shape only: driven, it asks nothing and delivers what a go that saw nothing delivers.</summary>
internal sealed class AppHttpDriver(AppPinned pinned, AppHttpPolicy? policy = null)
{
    public const int Version = 1;

    public AppHttpDelivery? Delivery { get; private set; }

    public Task DriveAsync(AppBound bound, CancellationToken ct)
    {
        Delivery = new AppHttpDelivery(pinned, policy == null ? AppCompletion.Unavailable : AppCompletion.Unavailable, [], [], null, "The HTTP driver is not written yet.", null, AppCleanup.NotRun);
        return Task.CompletedTask;
    }
}
