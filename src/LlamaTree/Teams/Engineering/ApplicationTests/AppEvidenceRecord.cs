using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>Something kept of a go, as a record says it: what it is and whether it is there, and never where.</summary>
/// <param name="Presence">An <see cref="AppPresence"/>, as it was found when the record was made.</param>
/// <param name="Went">When it was removed, where it was.</param>
/// <param name="WholeBytes">For a text that was cut when it was kept and looked through whole: how long all of it was after the pass, as <paramref name="Bytes"/> is measured.</param>
internal sealed record AppEvidenceAttachment(string Id, string Kind, string MediaType, long Bytes, string Digest, string Redaction, string Presence, bool Required, bool Complete, long? WholeBytes, string? Went,
    string? Title, string? Url, string? FileName, string? Sample)
{
    /// <summary>For what is not complete: how many bytes were handed over, before the pass, or how many its taker said there were.</summary>
    public long? OfferedBytes { get; init; }
}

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

/// <summary>
/// The part of a run's record that says what its application tests came to (<see cref="Member"/>): made from the
/// judgment and from what the artifact store finds, written as JSON, and written for a person from that JSON and
/// from nothing else, so the two can't say different things.
/// </summary>
/// <remarks>
/// <para>What is in it is what may be read by whoever is given the record: every value is as the judgment shows
/// it (masked by the scenario's own rules, bounded), and goes through the pass again here
/// (<see cref="AppArtifactText.Label"/>): what an application answered under a name that says nothing can still
/// be a credential. An evidence record's values as they were sent are never in it, and neither is where anything
/// is kept: an artifact is named by its id and digest.</para>
/// <para>A part read from somewhere else (a record brought in, a copy someone edited) is display text. It is read
/// by shape (<see cref="Read"/>): a member that is none of this part's is dropped, so nothing in it can carry a
/// path; a word that is none of those there are is "unknown"; an id that is not one the store makes is "unknown";
/// and nothing in it is opened, fetched or looked for. Whether something it names is kept here is asked of this
/// run's own store, by the id alone (<see cref="Resolve"/>).</para>
/// <para>For a person (<see cref="Text"/>) every value is written as a JSON text in a code span, the mark that
/// ends a span written out: whatever a name or a value holds, it is shown as that text and is no link, picture or
/// heading.</para>
/// <para>How much is read of a part is bounded (<see cref="MaxScenarios"/> and the rest), each list for itself:
/// the largest part that is read whole is large, and reading one through the pass takes time in proportion.</para>
/// </remarks>
internal static class AppEvidenceRecord
{
    /// <summary>The name this part has in a run's record.</summary>
    public const string Member = "applicationEvidence";

    /// <summary>What stands where a word, an id or a digest is none of those there are.</summary>
    public const string Unknown = "unknown";

    /// <summary>The outcome of a delivery that was not gone by.</summary>
    public const string NotGoneBy = "notGoneBy";

    /// <summary>The most scenarios, goes of one, things seen in one go, things kept of one go, and reasons that are written; and the longest a name, a shown value and a sentence may be.</summary>
    public const int MaxScenarios = 500, MaxGoes = 100, MaxThings = AppEvidence.MaxAssertions, MaxAttachments = 50, MaxReasons = 50, MaxName = 400, MaxShown = 600, MaxWords = 1400;

    private static readonly IReadOnlyList<string> States = [AppFact.NotConfigured, AppFact.Pending, AppFact.Passed, AppFact.Failed, AppFact.Inconclusive, AppFact.Cancelled, AppFact.Stale, AppFact.NoneRequired];
    private static readonly IReadOnlyList<string> Compared =
        [AppCompare.Held, AppCompare.Failed, AppCompare.NotObserved, AppCompare.Missing, AppCompare.NotComparable, AppCompare.Disputed, AppCompare.NotCounted, AppCompare.Unconfirmed];

    /// <summary>A text as it stands in the part: through the pass, with the scenario's own secret values (<paramref name="secrets"/>) taken out wherever they stand, however short.</summary>
    private static string T(string? text, int max, MachineDetails? machine, IReadOnlyCollection<string>? secrets = null) => AppArtifactText.Label(text ?? "", max, secrets, machine) ?? "";

    private static string? Maybe(string? text, int max, MachineDetails? machine, IReadOnlyCollection<string>? secrets = null) => text == null ? null : T(text, max, machine, secrets);

    private static AppEvidenceAttachment Kept(AppArtifactState s) => new(s.Artifact.Id, s.Artifact.Kind, s.Artifact.MediaType, s.Artifact.Bytes, s.Artifact.Digest, s.Artifact.Redaction, s.Presence,
        s.Artifact.Required, s.Artifact.Complete, s.Artifact.WholeBytes, s.Artifact.Gone is { } gone ? FactRules.Time(gone.At) : null,
        s.Artifact.Labels.Title, s.Artifact.Labels.Url, s.Artifact.Labels.FileName, s.Artifact.Labels.Sample) { OfferedBytes = s.Artifact.OfferedBytes };

    /// <summary>
    /// What <paramref name="result"/> came to, for the record of the run <paramref name="store"/> is of.
    /// </summary>
    /// <param name="target">What was asked about: the commit is said from it.</param>
    /// <param name="spec">The scenario as it was pinned: the driver and its version are said from it.</param>
    /// <param name="role">Who the record is for (an <see cref="AppActorRole"/>): of a scenario that reader is not given, only the name it goes by, its state and its goes' outcomes are said.</param>
    public static AppEvidenceSummary Of(AppScenarioResult result, AppTarget target, AppSpec spec, AppArtifacts store, string role = AppActorRole.Owner, MachineDetails? machine = null)
    {
        var given = AppCollection.Given(result.Id, role);
        // What the scenario itself sends or expects under a name that says a secret: taken out of every text of the part, wherever a judgment or an application repeated it.
        var secrets = AppArtifactText.Secrets(spec);
        var goes = new List<AppEvidenceGo>();
        foreach (var attempt in result.Attempts.OrderBy(a => a.Sequence).ThenBy(a => a.InvocationId, StringComparer.Ordinal).Take(MaxGoes))
        {
            var asked = store.Proof(target.RunId, attempt.InvocationId);
            var (proof, why) = asked.Value is { } p ? (p.State, p.Why) : (Unknown, asked.Why);
            var kept = asked.Value is { } found ? found.Records.Concat(found.Attachments).ToList() : [];
            goes.Add(new AppEvidenceGo(T(attempt.InvocationId, MaxName, machine, secrets), T(attempt.EvidenceId, MaxName, machine, secrets), attempt.Outcome,
                kept.FirstOrDefault(k => k.Artifact.Kind == AppArtifactKind.Evidence)?.Artifact.Digest, attempt.Fingerprint, proof, Maybe(why, MaxWords, machine, secrets),
                given ? [.. attempt.Assertions.Take(MaxThings).Select(c => new AppEvidenceThing(T(c.Name, MaxName, machine, secrets), c.Result, T(c.Expected, MaxShown, machine, secrets), Maybe(c.Actual, MaxShown, machine, secrets)))] : [],
                given ? [.. kept.Take(MaxAttachments).Select(Kept)] : []));
        }
        foreach (var rejected in result.Rejected.Where(r => r.InvocationId != null && result.Attempts.All(a => a.InvocationId != r.InvocationId)).OrderBy(r => r.InvocationId, StringComparer.Ordinal).ThenBy(r => r.Code, StringComparer.Ordinal).Take(Math.Max(0, MaxGoes - goes.Count)))
            goes.Add(new AppEvidenceGo(T(rejected.InvocationId, MaxName, machine, secrets), Maybe(rejected.EvidenceId, MaxName, machine, secrets), NotGoneBy, null, null, AppProofState.NotKept,
                given ? T(rejected.Code + ": " + rejected.Why, MaxWords, machine, secrets) : AppReason.Text(rejected.Code), [], []));
        var counted = goes.Where(g => g.Outcome != NotGoneBy).ToList();
        var stands = counted.Count == 0 ? AppProofState.NotKept : counted.All(g => g.Proof == AppProofState.Stands) ? AppProofState.Stands : counted.Any(g => g.Proof is AppProofState.Invalid or AppProofState.NotKept) ? AppProofState.Invalid : Unknown;
        return new AppEvidenceSummary(given ? result.Id : result.Handle, result.Version, result.Required, result.State, stands, target.Commit, spec.Driver, spec.DriverVersion ?? 0,
            [.. result.Reasons.Take(MaxReasons).Select(r => new AppWhy(r.Code, given ? T(r.Why, MaxWords, machine, secrets) : AppReason.Text(r.Code)))], goes);
    }

    /// <summary>The part as it is written in a record: every member always there, what is absent as null, in one order.</summary>
    public static JsonArray Json(IEnumerable<AppEvidenceSummary> summaries) => new([.. summaries.Take(MaxScenarios).Select(s => (JsonNode)new JsonObject
    {
        ["scenario"] = s.Scenario, ["version"] = s.Version, ["required"] = s.Required, ["state"] = s.State, ["proof"] = s.Proof, ["commit"] = s.Commit, ["driver"] = s.Driver, ["driverVersion"] = s.DriverVersion,
        ["reasons"] = new JsonArray([.. s.Reasons.Take(MaxReasons).Select(r => (JsonNode)new JsonObject { ["code"] = r.Code, ["why"] = r.Why })]),
        ["goes"] = new JsonArray([.. s.Goes.Take(MaxGoes).Select(g => (JsonNode)new JsonObject
        {
            ["invocation"] = g.Invocation, ["evidenceId"] = g.EvidenceId, ["outcome"] = g.Outcome, ["digest"] = g.Digest, ["fingerprint"] = g.Fingerprint, ["proof"] = g.Proof, ["why"] = g.Why,
            ["things"] = new JsonArray([.. g.Things.Take(MaxThings).Select(t => (JsonNode)new JsonObject { ["name"] = t.Name, ["outcome"] = t.Outcome, ["expected"] = t.Expected, ["seen"] = t.Seen })]),
            ["attachments"] = new JsonArray([.. g.Attachments.Take(MaxAttachments).Select(a => (JsonNode)new JsonObject
            {
                ["id"] = a.Id, ["kind"] = a.Kind, ["mediaType"] = a.MediaType, ["bytes"] = a.Bytes, ["digest"] = a.Digest, ["redaction"] = a.Redaction, ["presence"] = a.Presence,
                ["required"] = a.Required, ["complete"] = a.Complete, ["wholeBytes"] = a.WholeBytes, ["offeredBytes"] = a.OfferedBytes, ["went"] = a.Went,
                ["title"] = a.Title, ["url"] = a.Url, ["fileName"] = a.FileName, ["sample"] = a.Sample,
            })]),
        })]),
    })]);

    /// <summary>
    /// The part as <paramref name="node"/> writes it, read by shape and never trusted: see the remarks of the
    /// class. With <paramref name="protect"/>, every text in it goes through the pass and is made safe to show
    /// (what a copy made to share, and a record brought in, are held to); without, a text is only bounded, so that
    /// a part this LlamaTree wrote reads back exactly as it was written. It never throws, and reads nothing but
    /// <paramref name="node"/>.
    /// </summary>
    public static IReadOnlyList<AppEvidenceSummary> Read(JsonNode? node, bool protect = true, MachineDetails? machine = null)
    {
        static string? Said(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
        // As it is written, so that a number reads the same whether it came from a file or was made here.
        static long Number(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number && long.TryParse(v.ToJsonString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;
        static bool Flag(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.True;
        static IEnumerable<JsonObject> Items(JsonNode? n, int most) => n is JsonArray a ? a.OfType<JsonObject>().Take(most) : [];
        static string Word(JsonNode? n, IReadOnlyList<string> of) => Said(n) is { } word && of.Contains(word) ? word : Unknown;
        static string? Digest(JsonNode? n) => n == null ? null : Said(n) is { } digest && Canonical.IsDigest(digest) ? digest : Unknown;
        string Shown(JsonNode? n, int max) => Said(n) is not { } text ? "" : protect ? T(text, max, machine) : Cut(text, max);
        string? ShownOrNone(JsonNode? n, int max) => n == null ? null : Shown(n, max);
        try
        {
            return
            [
                .. Items(node, MaxScenarios).Select(s => new AppEvidenceSummary(Shown(s["scenario"], MaxName), (int)Math.Min(Number(s["version"]), int.MaxValue), Flag(s["required"]), Word(s["state"], States),
                    Word(s["proof"], AppProofState.All), Said(s["commit"]) is { } commit && GitIds.Full(commit) ? commit : Unknown, Shown(s["driver"], MaxName), (int)Math.Min(Number(s["driverVersion"]), int.MaxValue),
                    [.. Items(s["reasons"], MaxReasons).Select(r => new AppWhy(Said(r["code"]) is { Length: <= 80 } code && FactRules.Name(code) ? code : Unknown, Shown(r["why"], MaxWords)))],
                    [
                        .. Items(s["goes"], MaxGoes).Select(g => new AppEvidenceGo(Shown(g["invocation"], MaxName), ShownOrNone(g["evidenceId"], MaxName), Word(g["outcome"], [.. States, NotGoneBy]), Digest(g["digest"]), Digest(g["fingerprint"]),
                            Word(g["proof"], AppProofState.All), ShownOrNone(g["why"], MaxWords),
                            [.. Items(g["things"], MaxThings).Select(t => new AppEvidenceThing(Shown(t["name"], MaxName), Word(t["outcome"], Compared), Shown(t["expected"], MaxShown), ShownOrNone(t["seen"], MaxShown)))],
                            [
                                .. Items(g["attachments"], MaxAttachments).Select(a => new AppEvidenceAttachment(Said(a["id"]) is { } id && AppArtifacts.IsId(id) ? id : Unknown, Word(a["kind"], AppArtifactKind.All),
                                    AppArtifactKind.MediaType(Said(a["kind"])) is { } media && Said(a["mediaType"]) == media ? media : Unknown, Number(a["bytes"]), Digest(a["digest"]) ?? Unknown, Word(a["redaction"], AppRedaction.All),
                                    Word(a["presence"], AppPresence.All), Flag(a["required"]), Flag(a["complete"]), a["wholeBytes"] == null ? null : Number(a["wholeBytes"]),
                                    a["went"] == null ? null : Said(a["went"]) is { } went && DateTime.TryParse(went, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? FactRules.Time(at) : Unknown,
                                    ShownOrNone(a["title"], AppArtifactText.MaxLabel), ShownOrNone(a["url"], AppArtifactText.MaxLabel), ShownOrNone(a["fileName"], AppArtifactText.MaxLabel), ShownOrNone(a["sample"], AppArtifactText.MaxLabel))
                                    { OfferedBytes = a["offeredBytes"] == null ? null : Number(a["offeredBytes"]) }),
                            ])),
                    ])),
            ];
        }
        // Whatever it was: nothing of it is shown.
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException or JsonException or OverflowException) { return []; }
    }

    private static string Cut(string text, int max)
    {
        if (text.Length <= max) return text;
        var cut = Math.Max(0, max - 1);
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut] + "…";
    }

    /// <summary>The part as it may be given to someone else, or shown where it came from elsewhere: read by shape, every text through the pass, and written again (<see cref="Read"/>, <see cref="Json"/>).</summary>
    public static JsonArray Protected(JsonNode? node, MachineDetails? machine = null) => Json(Read(node, protect: true, machine));

    /// <summary>
    /// What this run keeps under the id a record's part names, asked of the run's own store by the id alone: the one
    /// thing a reference in a record is ever used for. What is answered is the STORE's entry (its kind, what was
    /// done to it, the go and the scenario it is of, whether it is there), never the record's word for any of that;
    /// and in what the record's claim differs from it (<see cref="AppResolved.Differs"/>): a record from elsewhere
    /// may name an id of this run under another go, as another kind, or as something that went through the pass
    /// when it is kept raw. Whoever shows it shows the store's entry, and says that the record differs. A reference
    /// that is no id (a path, an address), one to something this run does not keep, and one whose digest is another
    /// than what is kept, are refused, and nothing is read, opened or fetched for any of them.
    /// </summary>
    /// <param name="scenario">The scenario the record says the thing is of.</param>
    /// <param name="go">The go the record says it is of.</param>
    public static AppOutcome<AppResolved> Resolve(AppArtifacts store, AppEvidenceSummary scenario, AppEvidenceGo go, AppEvidenceAttachment named)
    {
        var looked = store.Look(new AppArtifactRef(store.Run, named.Id, named.Digest));
        if (looked.Value is not { } kept) return AppOutcome<AppResolved>.No(looked.Code!, looked.Why!);
        var entry = kept.Artifact;
        var differs = new List<string>();
        if (named.Kind != entry.Kind || named.MediaType != entry.MediaType) differs.Add("kind");
        if (named.Redaction != entry.Redaction) differs.Add("redaction");
        if (named.Bytes != entry.Bytes) differs.Add("bytes");
        if (named.Required != entry.Required) differs.Add("required");
        if (go.Invocation != entry.Invocation) differs.Add("invocation");
        if (scenario.Scenario != entry.Scenario) differs.Add("scenario");
        return new AppOutcome<AppResolved>(new AppResolved(kept, differs));
    }

    private static readonly JsonSerializerOptions Spans = new();

    /// <summary>A value as it stands in what a person reads: as JSON, in a code span that nothing in it can end.</summary>
    /// <remarks>The mark that ends a span never stands in a JSON text written here: the writer spells it "\u0060", as it does "&lt;", "&gt;" and "&amp;".</remarks>
    private static string V(JsonNode? value) => "`" + (value?.ToJsonString(Spans) ?? "null") + "`";

    private static string V(string? value) => V(value == null ? null : JsonValue.Create(value));
    private static string V(long? value) => V(value == null ? null : JsonValue.Create(value.Value));
    private static string V(bool value) => V(JsonValue.Create(value));

    /// <summary>
    /// The part for a person to read, added to a record's text: made from <paramref name="node"/> as
    /// <see cref="Read"/> reads it and from nothing else, every value in the order <see cref="Json"/> writes them.
    /// Nothing is said for a record that has no such part.
    /// </summary>
    public static void Text(StringBuilder text, JsonNode? node)
    {
        if (node is not JsonArray) return;
        text.Append("\n## The running application, scenario by scenario\n\n");
        var scenarios = Read(node, protect: false);
        if (scenarios.Count == 0) text.Append("- No scenario of the running application was judged for this run.\n");
        foreach (var s in scenarios)
        {
            text.Append($"- Scenario {V(s.Scenario)} version {V(s.Version)}, required {V(s.Required)}: state {V(s.State)}, proof {V(s.Proof)}, commit {V(s.Commit)}, driver {V(s.Driver)} version {V(s.DriverVersion)}.\n");
            if (s.Proof == AppProofState.Invalid) text.Append("  - Its proof is invalid: a record this result was judged from is lost or was altered after it was kept. The state above is what was judged then, and is nothing to go by now: the scenario is to be run again.\n");
            else if (s.Proof != AppProofState.Stands) text.Append("  - Its proof does not stand: no evidence record is kept that this result could rest on, or what is kept could not be read when this was written.\n");
            foreach (var r in s.Reasons) text.Append($"  - Reason {V(r.Code)}: {V(r.Why)}\n");
            foreach (var g in s.Goes)
            {
                text.Append($"  - Go {V(g.Invocation)}: evidence {V(g.EvidenceId)}, outcome {V(g.Outcome)}, digest {V(g.Digest)}, fingerprint {V(g.Fingerprint)}, proof {V(g.Proof)}, note {V(g.Why)}.\n");
                foreach (var t in g.Things) text.Append($"    - Expected {V(t.Name)}: {V(t.Outcome)}, expected {V(t.Expected)}, seen {V(t.Seen)}\n");
                foreach (var a in g.Attachments)
                {
                    text.Append($"    - Kept {V(a.Id)}: kind {V(a.Kind)}, type {V(a.MediaType)}, bytes {V(a.Bytes)}, digest {V(a.Digest)}, redaction {V(a.Redaction)}, now {V(a.Presence)}, required {V(a.Required)}, complete {V(a.Complete)}, of {V(a.WholeBytes)} bytes in all after the pass, {V(a.OfferedBytes)} bytes handed over, removed {V(a.Went)}, title {V(a.Title)}, address {V(a.Url)}, file {V(a.FileName)}, sample {V(a.Sample)}\n");
                    if (a.Presence != AppPresence.Present)
                        text.Append(a.Required ? "      - This is a record the go's proof rests on, and it is not there as it was kept: the go's proof is invalid.\n"
                            : "      - It is no longer there. It was optional: what it was is said above, and the result does not rest on it.\n");
                    if (!a.Complete) text.Append("      - What is kept of it is its beginning only: it was cut, and is not all there was.\n");
                }
            }
        }
    }
}
