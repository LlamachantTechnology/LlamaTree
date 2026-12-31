using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>Something kept of a go, as a record says it: what it is and whether it is there, and never where.</summary>
/// <param name="Presence">An <see cref="AppPresence"/>, as it was found when the record was made.</param>
/// <param name="Went">When it was removed, where it was.</param>
internal sealed record AppEvidenceAttachment(string Id, string Kind, string MediaType, long Bytes, string Digest, string Redaction, string Presence, bool Required, bool Complete, long? WholeBytes, string? Went,
    string? Title, string? Url, string? FileName, string? Sample);

/// <summary>One thing a scenario expects, as a record says it: its name, what comparing came to, and what was expected and seen as they are shown.</summary>
/// <param name="Outcome">An <see cref="AppCompare"/>.</param>
internal sealed record AppEvidenceThing(string Name, string Outcome, string Expected, string? Seen);

/// <summary>One go of a driver, as a record says it.</summary>
/// <param name="Outcome">What the go alone came to (an <see cref="AppFact"/>), or <see cref="AppEvidenceRecord.NotGoneBy"/> for a delivery that was not gone by.</param>
/// <param name="Digest">The digest of the evidence record as it is kept; null where none is.</param>
/// <param name="Fingerprint">The evidence's own fingerprint (<see cref="AppEvidence.Fingerprint"/>), as the judgment had it.</param>
/// <param name="Proof">An <see cref="AppProofState"/>, or <see cref="AppEvidenceRecord.Unknown"/>.</param>
/// <param name="Why">Why the proof does not stand, or why the delivery was not gone by.</param>
internal sealed record AppEvidenceGo(string Invocation, string? EvidenceId, string Outcome, string? Digest, string? Fingerprint, string Proof, string? Why,
    IReadOnlyList<AppEvidenceThing> Things, IReadOnlyList<AppEvidenceAttachment> Attachments);

/// <summary>
/// What one scenario came to, as a run's record says it: the judge's state and reasons, each go with what it saw
/// as it is shown, where it all came from (the commit, the goes, the driver, the digests), and what is kept of
/// each go with whether it is still there. No path, and no value as it was sent.
/// </summary>
/// <param name="State">An <see cref="AppFact"/>, as it was judged.</param>
/// <param name="Proof">
/// An <see cref="AppProofState"/> for the scenario as a whole: it stands only while every go the judgment was made
/// from still has its records as they were kept. Where it does not, the state is what was judged then and is not
/// something to go by now.
/// </param>
internal sealed record AppEvidenceSummary(string Scenario, int Version, bool Required, string State, string Proof, string Commit, string Driver, int DriverVersion,
    IReadOnlyList<AppWhy> Reasons, IReadOnlyList<AppEvidenceGo> Goes);

/// <summary>The part of a run's record that says what its application tests came to. A shape only: it says nothing yet.</summary>
internal static class AppEvidenceRecord
{
    public const string Member = "applicationEvidence";
    public const string Unknown = "unknown";
    public const string NotGoneBy = "notGoneBy";
    public const int MaxScenarios = 500, MaxGoes = 100, MaxThings = 500, MaxAttachments = 50, MaxReasons = 50, MaxName = 400, MaxShown = 600, MaxWords = 1400;

    public static AppEvidenceSummary Of(AppScenarioResult result, AppTarget target, AppSpec spec, AppArtifacts store, string role = AppActorRole.Owner, MachineDetails? machine = null) =>
        new("", 0, false, "", "", "", "", 0, [], []);

    public static JsonArray Json(IEnumerable<AppEvidenceSummary> summaries) => [];

    public static IReadOnlyList<AppEvidenceSummary> Read(JsonNode? node, bool protect = true, MachineDetails? machine = null) => [];

    public static JsonArray Protected(JsonNode? node, MachineDetails? machine = null) => [];

    public static AppOutcome<AppArtifactState> Resolve(AppArtifacts store, AppEvidenceAttachment named) => store.Look(new AppArtifactRef(store.Run, named.Id, named.Digest));

    public static void Text(StringBuilder text, JsonNode? node)
    {
    }
}
