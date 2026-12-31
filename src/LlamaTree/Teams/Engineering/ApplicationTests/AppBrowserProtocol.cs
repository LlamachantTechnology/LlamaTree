using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

// Shared by the separately published helper and the host. One request and one bounded
// answer per process. The helper has no access to the journal and cannot return a verdict.
internal sealed record BrowserTarget(string Id, JsonElement Match, int Count);
internal sealed record BrowserStep(string Id, string Action, JsonElement Arguments, BrowserTarget[] Targets);
internal sealed record BrowserCount(string Step, string Id, int Visible);

internal sealed record BrowserRequest(int Protocol, string Invocation, string Nonce, string? Origin,
    int TimeoutSeconds, bool Capture, BrowserStep[] Steps, string? RequiredBuild = null)
{
    public const int Version = 1;
    public const string Playwright = "1.58.0";
    public static string Challenge() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    public static BrowserRequest Probe() => new(Version, "probe", Challenge(), null, 20, false, []);

    public static readonly JsonSerializerOptions Wire = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, MaxDepth = 20,
    };

    public static bool SameOrigin(Uri origin, string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttp &&
        url.UserInfo.Length == 0 && url.Host == "127.0.0.1" && url.Port == origin.Port &&
        origin.Scheme == url.Scheme && origin.Host == url.Host && origin.Port is > 0 and not 80;
}

internal sealed record BrowserReply(int Protocol, string Invocation, string Nonce, string State, string Engine,
    string Build, bool Closed, int Steps, BrowserCount[] Counts, byte[]? MaskedPng = null)
{
    public static BrowserReply? Read(string text)
    {
        try { return JsonSerializer.Deserialize<BrowserReply>(text, BrowserRequest.Wire); }
        catch (JsonException) { return null; }
    }

    public bool Matches(BrowserRequest request) =>
        Protocol == BrowserRequest.Version && request.Protocol == Protocol && Invocation == request.Invocation &&
        Nonce == request.Nonce && Closed && Counts != null && Counts.All(c => c != null);
}
