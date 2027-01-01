using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

// Only the host supplies the target. Never take a window, process, desktop or expression from a scenario.
internal sealed record DesktopTarget(string Desktop, int Pid, long Start, string Image, string Digest);
internal sealed record DesktopStep(string Id, string Action, JsonElement Arguments, string[] Reads);
internal sealed record DesktopReading(string Step, string Id, string? Value, bool? Visible);
internal sealed record DesktopRequest(int Protocol, string Invocation, string Nonce, string Desktop, DesktopTarget? Target,
    string? RequiredBuild, int TimeoutSeconds, DesktopStep[] Steps)
{
    public const int Version = 1;
    public static string Challenge() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    public static DesktopRequest Probe(DesktopTarget target) => new(Version, "probe", Challenge(), target.Desktop, target, null, 20, []);
    public static bool PrivateName(string name) => name.Length == 35 && name.StartsWith("LT-", StringComparison.Ordinal)
        && name.AsSpan(3).IndexOfAnyExcept("0123456789abcdef") == -1;

    public static readonly JsonSerializerOptions Wire = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, MaxDepth = 20,
    };
}

internal sealed record DesktopReply(int Protocol, string Invocation, string Nonce, DesktopTarget? Target,
    string Build, string State, int Steps, DesktopReading[] Reads)
{
    public static DesktopReply? Read(string text)
    {
        try { return JsonSerializer.Deserialize<DesktopReply>(text, DesktopRequest.Wire); }
        catch (JsonException) { return null; }
    }

    public bool Matches(DesktopRequest request) => Protocol == DesktopRequest.Version && Protocol == request.Protocol &&
        Nonce == request.Nonce && Invocation == request.Invocation && Target == request.Target &&
        Reads != null && Reads.All(r => r != null);
}
