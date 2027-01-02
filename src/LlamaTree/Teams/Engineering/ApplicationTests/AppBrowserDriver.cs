using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

internal interface IAppDelivery
{
    AppEvidence Evidence(AppTarget of, string evidenceId, AppSessionReport report, DateTime at);
    JsonObject ToJson();
}

internal sealed record AppBrowserDelivery(AppPinned Pinned, string Completion, IReadOnlyList<AppAssertion> Assertions,
    string Reason, byte[]? Screenshot = null) : IAppDelivery
{
    public AppEvidence Evidence(AppTarget of, string evidenceId, AppSessionReport report, DateTime at)
    {
        var spec = Pinned.Spec;
        return new(evidenceId, of.RunId, of.TaskId, of.AttemptId, report.InvocationId, of.Purpose, of.Commit,
            of.Tree, of.Base, of.Target, of.LandingId, spec.Id, spec.Version, spec.Digest, Pinned.Environment,
            spec.Profile, spec.ProfileVersion!.Value, spec.Driver, spec.DriverVersion!.Value, report.Observed, Assertions,
            report.Completion == AppCompletion.Complete ? Completion : report.Completion, report.Cleanup, [], at);
    }

    // No URL, arguments, page text, exception text, selector values or console output.
    public JsonObject ToJson() => new()
    {
        ["scenario"] = Pinned.Spec.Id, ["scenarioVersion"] = Pinned.Spec.Version, ["driver"] = AppDriverName.Browser,
        ["completion"] = Completion, ["reason"] = Reason,
        ["counts"] = new JsonArray([.. Assertions.Select(a => (JsonNode)new JsonObject
        {
            ["step"] = a.Step, ["id"] = a.Id, ["visible"] = JsonNode.Parse(a.Actual), ["outcome"] = a.Outcome,
        })]),
    };
}

internal sealed class AppBrowserDriver(AppPinned pin, bool capture,
    Func<BrowserRequest, AppBound, CancellationToken, Task<BrowserReply?>>? invoke = null)
{
    public const int Version = 1;
    private int driven;
    public AppBrowserDelivery? Delivery { get; private set; }

    private static BrowserTarget Target(AppExpected expected)
    {
        var match = JsonSerializer.Deserialize<JsonElement>(expected.Expected);
        var count = expected.Id.StartsWith("absent.", StringComparison.Ordinal) ? 0
            : match.TryGetProperty("count", out var n) ? AppExpect.Whole(n)!.Value : 1;
        return new(expected.Id, match, count);
    }

    public async Task DriveAsync(AppBound bound, CancellationToken ct)
    {
        if (Interlocked.Exchange(ref driven, 1) != 0) throw new InvalidOperationException("Each go needs a new browser context.");
        ct.ThrowIfCancellationRequested();
        var spec = pin.Spec;
        Delivery = new(pin, AppCompletion.Unavailable, [], "unavailable");
        if (!spec.Pinned || spec is not { Driver: AppDriverName.Browser, Kind: AppKind.Browser, DriverVersion: Version }
            || pin.Profile.Kind != AppKind.Browser || pin.Driver is not { Id: AppDriverName.Browser, Kind: AppKind.Browser, Version: Version }
            || !pin.Driver.Cleanup.Contains(AppCleanupDuty.CloseBrowserContext) || AppActions.Problem(spec) != null
            || AppHttpTransport.Problem(bound.Origin) != null || spec.Steps[0].Action != "navigate") return;

        var origin = bound.Origin!;
        var expected = AppActions.Expected(spec);
        if (expected.Count is 0 or > AppEvidence.MaxAssertions) return;
        var byStep = expected.ToLookup(e => e.Step);
        var steps = new List<BrowserStep>();
        foreach (var step in spec.Steps)
        {
            var args = JsonSerializer.Deserialize<JsonElement>(step.Arguments);
            if (step.Action == "navigate" && (AppPaths.Target(origin, args.GetProperty("path").GetString()!).Value is not { } uri
                || !BrowserRequest.SameOrigin(origin, uri.AbsoluteUri))) return;
            steps.Add(new(step.Id, step.Action, args, [.. byStep[step.Id].Select(Target)]));
        }

        var request = new BrowserRequest(BrowserRequest.Version, bound.InvocationId, BrowserRequest.Challenge(), origin.AbsoluteUri,
            spec.TimeoutSeconds, capture, [.. steps], pin.Driver.Build);
        var reply = await (invoke ?? AppBrowserPackage.InvokeAsync)(request, bound, ct);
        ct.ThrowIfCancellationRequested();
        if (reply == null || !reply.Matches(request) || !new AppBrowserStatus(reply.Build, reply.Engine, null).Supports(pin))
        {
            var reason = reply == null ? "noReply" : !reply.Closed ? "cleanupUnconfirmed" : "invalidResponse";
            Delivery = new(pin, AppCompletion.Unreliable, [], reason);
            return;
        }
        bound.Done(AppCleanupDuty.CloseBrowserContext);
        if (reply.State != "complete")
        {
            var reason = reply.State switch
            {
                "ambiguous" or "detached" or "blocked" or "timeout" or "unavailable" or "noSandbox" => reply.State,
                _ => "invalidResponse",
            };
            Delivery = new(pin, reason is "unavailable" or "noSandbox" ? AppCompletion.Unavailable : AppCompletion.Incomplete, [], reason);
            return;
        }

        Delivery = new(pin, AppCompletion.Unreliable, [], "partial");
        if (reply.Steps != steps.Count || reply.Counts.Length != expected.Count) return;
        var assertions = new List<AppAssertion>();
        for (var i = 0; i < expected.Count; i++)
        {
            var (step, id, wanted) = expected[i];
            var seen = reply.Counts[i];
            if (seen.Step != step || seen.Id != id || seen.Visible < 0) return;
            var actual = seen.Visible.ToString(CultureInfo.InvariantCulture);
            var outcome = AppJudge.Compare(spec.Driver, id, wanted, actual);
            if (outcome is not (AppCompare.Held or AppCompare.Failed)) return;
            assertions.Add(new(step, id, i + 1, outcome, wanted, actual));
        }
        var failed = assertions.Any(a => a.Outcome == AssertionOutcome.Failed);
        var shot = capture && failed && reply.MaskedPng is { Length: > 0 and <= AppArtifactLimits.MaxScreenshotBytes } png
            && AppArtifactSniff.NotPng(png) == null ? png : null;
        Delivery = new(pin, AppCompletion.Complete, assertions, failed ? "mismatch" : "observed", shot);
    }
}
