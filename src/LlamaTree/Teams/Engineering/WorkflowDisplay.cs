using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering;

// Display only. Never persisted with the run or consulted for a decision or authority.
internal sealed record WorkflowReading(string Link, string State, string Explanation, string Why, string Next,
    string? Head = null, string? Base = null, DateTimeOffset? At = null, bool Uncertain = false);

internal sealed class WorkflowDisplay
{
    internal volatile WorkflowReading? Reading;
    private static readonly string[] Fields = ["project", "application", "github", "publication", "next"];

    internal static JsonObject? Of(EngineeringRun run)
    {
        bool apps = EngineeringApplications.Configured(run);
        var link = run.References?.Link;
        if (!apps && link == null) return null;
        var decision = ResultDecision.Of(run);
        var pr = run.Workflows.Reading;
        if (pr?.Link != link) pr = null;
        var hosted = link == null ? HostedState.NotLinked : pr == null
            ? new HostedState(HostedFact.Unknown, "Refresh the linked pull request.")
            : new HostedState(pr.State, pr.Explanation);
        var assessment = EngineeringApplications.Current(run);
        bool passed = EngineeringApplications.Passed(run);
        var facts = FactsDecision.Of(new(LocalResult.Of(decision), new(apps, [.. EngineeringReferences.Approved(run).Select(s =>
        {
            var finding = assessment?.Scenarios.FirstOrDefault(x => x.Id == s.Id && x.Identity == s.Identity);
            string state = finding?.State ?? AppFact.Pending;
            if (!passed && state == AppFact.Passed) state = AppFact.Stale;
            return new ScenarioFact(AppCollection.Of(s.Id) == AppCollection.Withheld ? AppInvalidation.Unnamed : s.Id, s.Required, state);
        })]), hosted, null));
        var blocked = decision.Label != ResultLabel.Verified || !passed;
        return new()
        {
            ["project"] = decision.Checks switch
            {
                CheckFact.Passed => "Project checks passed.",
                CheckFact.Failed => "Project checks failed.",
                CheckFact.Pending => "Project checks are pending.",
                _ => "Project checks have no current passing result."
            },
            ["application"] = facts.AppText ?? "No application scenario is configured.",
            ["github"] = link == null ? "No pull request is linked." : "GitHub — " + hosted.Why,
            ["publication"] = pr?.Uncertain == true ? "Publication not confirmed. Read the remote state before continuing."
                : blocked ? "Publishing is blocked. A verified result and clean review are required."
                : pr?.Why ?? "Publishing is blocked until the branch, permissions and change are reviewed.",
            ["next"] = apps && !passed ? "Inspect the current application checks and run them again."
                : pr?.Next ?? (link != null ? "Refresh the pull request." : "Inspect the local result."),
            ["observedHead"] = pr?.Head, ["observedBase"] = pr?.Base, ["observedAt"] = pr?.At?.ToString("o")
        };
    }

    internal static void Add(JsonObject target, EngineeringRun run)
    {
        if (Of(run) is { } facts) target["workflows"] = facts;
    }

    internal static void Text(StringBuilder text, JsonNode? member)
    {
        if (member is not JsonObject w) return;
        foreach (var field in Fields)
            if (w[field] is JsonValue node && node.TryGetValue<string>(out var line)) text.Append("- ").AppendLine(line);
        if (w["profiles"] is JsonArray profiles)
            foreach (var p in profiles) text.Append("- Application profile ").AppendLine(p?.ToString());
    }

    // Replay has no authority. Restrict imported content to historical display fields.
    internal static JsonObject History(JsonObject record)
    {
        var safe = new JsonObject { ["publication"] = "Historical only. No authority is restored.",
            ["next"] = "Use a trusted local profile and start a fresh run to compare application results.",
            ["shared"] = record["shared"] is JsonValue v && v.TryGetValue<bool>(out var shared) && shared };
        if (record["workflows"] is JsonObject w)
            foreach (var field in new[] { "project", "application", "github", "observedHead", "observedBase", "observedAt" })
                if (w[field] is JsonValue part && part.TryGetValue<string>(out var value))
                    safe[field] = AppArtifactText.Label(value, 600);
        if (record["workflows"] is JsonObject facts && facts["profiles"] is JsonArray profiles)
            safe["profiles"] = new JsonArray([.. profiles.OfType<JsonValue>().Take(RunReferences.MaxScenarios)
                .Select(p => p.TryGetValue<string>(out var name) ? (JsonNode?)AppArtifactText.Label(name, 400) : null)]);
        if (record[AppEvidenceRecord.Member] is { } summaries)
            safe[AppEvidenceRecord.Member] = AppEvidenceRecord.Protected(summaries);
        return safe;
    }
}
