using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

internal sealed record AppDesktopDelivery(AppPinned Pinned, string Completion, IReadOnlyList<AppAssertion> Assertions,
    string Reason) : IAppDelivery
{
    public AppEvidence Evidence(AppTarget of, string evidenceId, AppSessionReport report, DateTime at)
    {
        var spec = Pinned.Spec;
        return new(evidenceId, of.RunId, of.TaskId, of.AttemptId, report.InvocationId, of.Purpose, of.Commit,
            of.Tree, of.Base, of.Target, of.LandingId, spec.Id, spec.Version, spec.Digest, Pinned.Environment,
            spec.Profile, spec.ProfileVersion!.Value, spec.Driver, spec.DriverVersion!.Value, report.Observed, Assertions,
            report.Completion == AppCompletion.Complete ? Completion : report.Completion, report.Cleanup, [], at);
    }

    // Values belong only in the protected evidence, never in a diagnostic or image.
    public JsonObject ToJson() => new()
    {
        ["scenario"] = Pinned.Spec.Id, ["scenarioVersion"] = Pinned.Spec.Version, ["driver"] = AppDriverName.Desktop,
        ["completion"] = Completion, ["reason"] = Reason, ["observations"] = Assertions.Count,
    };
}

internal sealed class AppDesktopDriver(AppPinned pin,
    Func<DesktopRequest, AppBound, CancellationToken, Task<DesktopReply?>>? invoke = null)
{
    public const int Version = 1;
    public AppDesktopDelivery? Delivery { get; private set; }
    private int driven;

    public async Task DriveAsync(AppBound bound, CancellationToken ct)
    {
        if (Interlocked.Exchange(ref driven, 1) != 0) throw new InvalidOperationException("Each go needs a new window.");
        ct.ThrowIfCancellationRequested();
        Delivery = new(pin, AppCompletion.Unavailable, [], "unavailable");
        var spec = pin.Spec;
        if (!spec.Pinned || !new AppDesktopStatus(pin.Driver.Build, null).Supports(pin) ||
            AppActions.Problem(spec) != null || bound.Origin != null || bound.Desktop is not { } target ||
            !DesktopRequest.PrivateName(target.Desktop) || target.Pid <= 0 || target.Pid != bound.ProcessId ||
            target.Start != bound.StartedAt?.Ticks || !Path.IsPathFullyQualified(target.Image) ||
            !Canonical.IsDigest(target.Digest) || !bound.Owns(target.Pid)) return;

        var expected = AppActions.Expected(spec);
        if (expected.Count is 0 or > AppEvidence.MaxAssertions) return;
        var byStep = expected.ToLookup(e => e.Step);
        var request = new DesktopRequest(DesktopRequest.Version, bound.InvocationId, DesktopRequest.Challenge(),
            target.Desktop, target, pin.Driver.Build, spec.TimeoutSeconds, [.. spec.Steps.Select(s =>
                new DesktopStep(s.Id, s.Action, JsonSerializer.Deserialize<JsonElement>(s.Arguments),
                    [.. byStep[s.Id].Select(e => e.Id)]))]);
        var reply = await (invoke ?? AppDesktopPackage.InvokeAsync)(request, bound, ct);
        ct.ThrowIfCancellationRequested();
        Delivery = new(pin, AppCompletion.Unreliable, [], "invalidResponse");
        if (reply == null || !reply.Matches(request) || reply.Build != pin.Driver.Build || !bound.Owns(target.Pid)) return;
        if (reply.State != "complete")
        {
            var why = reply.State switch
            {
                "unavailable" or "dialog" or "focus" or "ambiguous" or "timeout" or "wrongWindow" or
                "unsupported" or "locked" or "detached" => reply.State,
                _ => "invalidResponse",
            };
            Delivery = new(pin, why is "unavailable" or "locked" or "unsupported" ? AppCompletion.Unavailable :
                AppCompletion.Incomplete, [], why);
            return;
        }

        if (reply.Steps != spec.Steps.Count || reply.Reads.Length != expected.Count) return;
        var assertions = new List<AppAssertion>();
        for (var i = 0; i < expected.Count; ++i)
        {
            var (step, id, wanted) = expected[i];
            var read = reply.Reads[i];
            if (read.Step != step || read.Id != id) return;
            string actual;
            if (id.StartsWith("value.", StringComparison.Ordinal))
            {
                if (read.Visible != null || read.Value is not { Length: <= AppActions.MaxValue }) return;
                actual = JsonSerializer.Serialize(read.Value);
            }
            else
            {
                if (read.Value != null || read.Visible is not bool visible) return;
                actual = visible == id.StartsWith("visible.", StringComparison.Ordinal) ? "true" : "false";
            }
            var outcome = AppJudge.Compare(spec.Driver, id, wanted, actual);
            if (outcome is not (AppCompare.Held or AppCompare.Failed)) return;
            assertions.Add(new(step, id, i + 1, outcome, wanted, actual));
        }
        // The session still has to confirm termination of the owned job and disposal of the desktop.
        Delivery = new(pin, AppCompletion.Complete, assertions,
            assertions.Any(a => a.Outcome == AssertionOutcome.Failed) ? "mismatch" : "observed");
    }
}
