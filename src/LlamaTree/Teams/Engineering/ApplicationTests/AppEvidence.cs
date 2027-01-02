using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>What was seen for one thing a scenario expects. Three things, and never two: not having looked is neither.</summary>
internal static class AssertionOutcome
{
    /// <summary>What was seen is what was expected.</summary>
    public const string Held = "held";
    /// <summary>What was seen is something else, on the build that was asked about.</summary>
    public const string Failed = "failed";
    /// <summary>It wasn't looked at (the go ended before it, or the step before it failed).</summary>
    public const string NotObserved = "notObserved";

    public static readonly IReadOnlyList<string> All = [Held, Failed, NotObserved];
}

/// <summary>How a go at a scenario ended, apart from what it saw. Only <see cref="Complete"/> leaves what it saw to be gone by as a whole.</summary>
internal static class AppCompletion
{
    /// <summary>Every step was done, in order, to the end.</summary>
    public const string Complete = "complete";
    /// <summary>It ended before the end, and says so.</summary>
    public const string Incomplete = "incomplete";
    /// <summary>It was stopped: by the person, a time limit or the host closing.</summary>
    public const string Interrupted = "interrupted";
    /// <summary>What it needs wasn't there (no browser, a locked desktop, a port already taken): nothing was tried.</summary>
    public const string Unavailable = "unavailable";
    /// <summary>What it reported can't be relied on (cut short, out of order, of another go).</summary>
    public const string Unreliable = "unreliable";

    public static readonly IReadOnlyList<string> All = [Complete, Incomplete, Interrupted, Unavailable, Unreliable];
}

/// <summary>Whether what a go started was put away again.</summary>
internal static class AppCleanup
{
    /// <summary>Everything it started was seen to have ended, and what it reserved was given back.</summary>
    public const string Complete = "complete";
    /// <summary>Something it started is known to be still there.</summary>
    public const string Failed = "failed";
    /// <summary>Whether everything ended isn't known.</summary>
    public const string Uncertain = "uncertain";
    /// <summary>Nothing was started, so there was nothing to put away.</summary>
    public const string NotRun = "notRun";

    public static readonly IReadOnlyList<string> All = [Complete, Failed, Uncertain, NotRun];
}

/// <summary>
/// What the driver that wrote a piece of evidence can say, beyond what every driver says. Evidence lists the words
/// that hold for its driver (<see cref="AppEvidence.Says"/>); a word that isn't listed is something that driver
/// can't say, so its silence about it says nothing.
/// </summary>
internal static class AppSays
{
    /// <summary>
    /// It tells a field that is not there from one that is there and null, and says so of each thing it saw
    /// (<see cref="AppAssertion.Absent"/>). From such a driver a null with no "absent" is a field that was there.
    /// </summary>
    public const string Absent = "absent";

    public static readonly IReadOnlyList<string> All = [Absent];
}

/// <summary>
/// That what is kept of a text that was seen is only its beginning, with what tells the whole apart: the text was
/// too long to keep whole (<see cref="AppEvidence.MaxValue"/> characters as it is written). A text that fits is
/// kept whole, so that what it comes to can be worked out from the evidence again; the beginning of one that is
/// cut is as long as any other text of a record may be (<see cref="FactObject.MaxText"/>), which is what is shown of it.
/// <para>What a driver that cuts a text holds to:</para>
/// <list type="bullet">
/// <item>What is kept of a text that is cut is <see cref="FactObject.MaxText"/> characters of the beginning as it is written in the
/// canonical form: its two quotes counted, and each character as it is written there (a quote or a backslash as two,
/// a control character as six, anything else as itself). So a plain text is cut at 3998 characters or fewer, and a
/// text full of control characters far sooner.</item>
/// <item>As much is kept as may be: the beginning as written is at least <see cref="LeastKept"/> characters
/// (<see cref="FactObject.MaxText"/> less <see cref="Slack"/>). A driver that adds characters until the next would
/// go past the bound always ends within that, since no character adds more than six. A shorter beginning is refused,
/// so nobody is shown one character and a digest of something that failed.</item>
/// <item>It is cut between two characters, never inside one: a beginning that ends in half of a surrogate pair is
/// no text, and is refused.</item>
/// <item><see cref="Characters"/> counts the whole text in UTF-16 code units, as a .NET or a JavaScript string
/// counts its length: a character outside the first plane is two.</item>
/// <item><see cref="Sha256"/> is the SHA-256 of the whole text in UTF-8, with no mark before it.</item>
/// <item>Nothing is normalised, here or there: the text is counted, cut and digested as the application gave it.
/// The same letters composed (NFC) and decomposed (NFD) are two texts, with two lengths and two digests.</item>
/// </list>
/// </summary>
/// <param name="Characters">How long the whole text was, in UTF-16 code units. More than the beginning that is kept.</param>
/// <param name="Sha256">The SHA-256 of the whole text as the driver had it, in UTF-8, as "sha256:" and lowercase hex.</param>
internal sealed record AppCut(long Characters, string Sha256)
{
    /// <summary>How far short of <see cref="FactObject.MaxText"/> the beginning of a cut text may be, as it is written: room for the one character that would have gone past it.</summary>
    public const int Slack = 8;
    /// <summary>The least that is kept of a cut text, as it is written in the canonical form with its quotes.</summary>
    public const int LeastKept = FactObject.MaxText - Slack;
}

/// <summary>One thing a scenario expects, and what was seen for it.</summary>
/// <param name="Step">The step it belongs to (<see cref="AppStep.Id"/>).</param>
/// <param name="Id">Its name within the step ("status", "json.count").</param>
/// <param name="Ordinal">Where it came in what the driver did, from 1: the order things were done in, which is not the order they were delivered or are kept in.</param>
/// <param name="Outcome">An <see cref="AssertionOutcome"/>.</param>
/// <param name="Expected">What the approved scenario expects, as canonical JSON.</param>
/// <param name="Actual">What was seen, as canonical JSON: "null" for something that was there and null, for one that wasn't there (<paramref name="Absent"/>), and for one that wasn't looked at (<see cref="AssertionOutcome.NotObserved"/>).</param>
/// <param name="Absent">
/// It was looked for and was not there: no such field, which is neither a field that is null nor not having looked.
/// So it is said only of something looked at, with "null" as what was seen. Written as "absent": true and left out
/// otherwise, so a record that doesn't say it is the record it was before this could be said; where it is said it is
/// part of what the evidence says, and of its fingerprint. Only a driver that says it can tell says it
/// (<see cref="AppSays.Absent"/> in <see cref="AppEvidence.Says"/>).
/// </param>
/// <param name="Cut">
/// There when <paramref name="Actual"/> is only the beginning of a text that was too long to keep: how long the
/// whole was and its digest. Only a text has a beginning, so it is said of a text that was seen and of nothing else,
/// never of something not looked at or not there. Written as "cut": {"characters": N, "sha256": "sha256:…"} and left
/// out otherwise; where it is said it is part of what the evidence says, and of its fingerprint. A text too long
/// that isn't said to be cut is refused, as it was.
/// </param>
internal sealed record AppAssertion(string Step, string Id, int Ordinal, string Outcome, string Expected, string Actual, bool Absent = false, AppCut? Cut = null)
{
    /// <summary>The text <see cref="Actual"/> holds, when it is a text; null when it is anything else.</summary>
    public string? ActualText
    {
        get
        {
            if (!Actual.StartsWith('"') || !Canonical.IsCanonical(Actual)) return null;
            try { return JsonNode.Parse(Actual)?.GetValue<string>(); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException) { return null; }
        }
    }
}

/// <summary>What the host itself saw of what was run. Each is null where it wasn't seen, which is never taken for a match.</summary>
/// <param name="Process">The identity of the process that answered (what it was started from and when), as a digest.</param>
/// <param name="Build">The digest of what was built and started.</param>
internal sealed record AppObserved(string? Process, string? Build);

/// <summary>Something kept beside the evidence (a screenshot, a trace), by the id it was given and the digest of its contents.</summary>
internal sealed record ArtifactRef(string Id, string Digest);

/// <summary>
/// What one go at a scenario saw, and exactly what it was a go at: the run, task and go at the task, what it was for,
/// the commit and its tree, the base, the target and landing where it is of something to land, the scenario by its
/// digest and its versions, the environment, the profile and driver by version, and the build that was observed.
/// It holds facts and no verdict: what they come to is worked out from them each time, by the host, and a driver or
/// the application under test has nowhere here to say "passed".
/// <para>What a driver that writes one holds to, beyond a value for every member:</para>
/// <list type="bullet">
/// <item>Three members may be left out, and each left out, or null, is not said: "says" of the evidence, and
/// "absent" and "cut" of a thing seen. Said or not, the record is one thing with one fingerprint: "says" that is
/// empty and "absent" that is false are written back as nothing.</item>
/// <item>"says" lists what the driver can say (<see cref="AppSays"/>), each word once. A driver says a field was
/// not there ("absent": true, with "actual": null) only if it lists "absent"; from one that does, null with no
/// "absent" is a field that was there.</item>
/// <item>What was seen ("actual") is kept whole, as it was read: <see cref="MaxValue"/> characters at most as it is
/// written in the canonical form (a list of many rows, a row with a long note in it), so that what it comes to is
/// worked out from the evidence again and never taken from the driver. A text longer than that is kept as its
/// beginning with "cut" (<see cref="AppCut"/>, which says how it is cut, counted and digested); anything else that
/// long is not evidence, and is refused. What the scenario expects ("expected"), and every other text, is
/// <see cref="FactObject.MaxText"/> at most, and a number is kept by its digits, 28 at most, however long the
/// value it stands in.</item>
/// <item>The file as a whole is <see cref="FactObject.MaxBytes"/> bytes at most as UTF-8, whatever is in it: some
/// sixteen things seen of the greatest length. One that is larger is refused whole when it is read, as no record
/// (<see cref="FactProblem.NotJson"/>, with the number of bytes a file may be). It is counted as the file is
/// written (<see cref="ToJson"/> and <c>ToJsonString()</c>), where a quote inside a text and every character
/// outside ASCII are six characters: sixteen long things of plain characters go in, some five full of quotes, two
/// of accented letters. Evidence made here says so in <see cref="Problem"/> before it is written, which writes
/// and reads it to say: one that is whole here is read back, and one that isn't would be refused.</item>
/// <item>How much it holds can be asked before a go starts: <see cref="MaxAssertions"/> things seen and
/// <see cref="MaxArtifacts"/> kept beside it, one thing seen of <see cref="MaxValue"/> characters and
/// <see cref="MaxValueDepth"/> lists and objects inside one another, in a file of <see cref="MaxFileBytes"/> bytes.</item>
/// <item>Anything quoted from it in why it was refused is written so that nothing in it acts: a line break as a
/// space, and a character that isn't seen or turns the direction of text as its number.</item>
/// </list>
/// </summary>
/// <param name="EvidenceId">The host's id for this piece of evidence.</param>
/// <param name="InvocationId">The id the host gave this one go of the driver: another go that saw the same is other evidence.</param>
/// <param name="Purpose">A <see cref="CheckPurpose"/>: the same words as the checks' goes.</param>
/// <param name="Commit">The commit that was built and run, in full. The same files under another commit are not this.</param>
/// <param name="Tree">Its tree, in full.</param>
/// <param name="Base">The commit the run started from, in full.</param>
/// <param name="Target">The tip of the branch the result is to land on as it was, in full; null where the go isn't of something to land.</param>
/// <param name="LandingId">Which landing it was a go at; there exactly for <see cref="CheckPurpose.Landing"/>.</param>
/// <param name="Scenario">The scenario's <see cref="AppSpec.Id"/> and <paramref name="ScenarioVersion"/> its version, and <paramref name="Spec"/> its <see cref="AppSpec.Digest"/> as it was pinned.</param>
/// <param name="Environment">A digest of what it ran in: the driver's own build, the fixture's contents, what the profile resolved to.</param>
/// <param name="Assertions">What was seen. A set, by step and name; each carries where it came in the order of doing.</param>
/// <param name="Completion">An <see cref="AppCompletion"/>.</param>
/// <param name="Cleanup">An <see cref="AppCleanup"/>.</param>
/// <param name="Artifacts">What is kept beside it. A set, by id.</param>
/// <param name="ObservedAt">When the go ended, in UTC. Not part of the fingerprint.</param>
internal sealed record AppEvidence(string EvidenceId, string RunId, string TaskId, string AttemptId, string InvocationId, string Purpose, string Commit, string Tree, string Base, string? Target, string? LandingId,
    string Scenario, int ScenarioVersion, string Spec, string Environment, string Profile, int ProfileVersion, string Driver, int DriverVersion, AppObserved Observed,
    IReadOnlyList<AppAssertion> Assertions, string Completion, string Cleanup, IReadOnlyList<ArtifactRef> Artifacts, DateTime ObservedAt)
{
    /// <summary>The version of this record that is written, and the newest that is read.</summary>
    public const int Schema = 1;
    /// <summary>What kind of record this is, in its fingerprint.</summary>
    public const string Record = "appEvidence";
    /// <summary>
    /// The most that is kept of one thing that was seen (<see cref="AppAssertion.Actual"/>), in characters of its
    /// canonical form: 256 KiB. Everything else in the record keeps <see cref="FactObject.MaxText"/>.
    /// </summary>
    public const int MaxValue = 256 * 1024;
    /// <summary>The most things seen one piece of evidence holds, and the most things kept beside it: what any list of a record holds.</summary>
    public const int MaxAssertions = FactObject.MaxItems, MaxArtifacts = FactObject.MaxItems;
    /// <summary>
    /// How deep one thing that was seen may be: the lists and objects inside one another, where a text or a number
    /// alone is none and <c>[[1]]</c> is two. It is what is left of the depth a record is read to
    /// (<see cref="FactObject.MaxDepth"/>) under the record, its list of things seen and the thing itself.
    /// </summary>
    public const int MaxValueDepth = FactObject.MaxDepth - 3;
    /// <summary>The most the file of one piece of evidence may be, in bytes as it is written (<see cref="ToJson"/>, <c>ToJsonString()</c>).</summary>
    public const int MaxFileBytes = FactObject.MaxBytes;

    /// <summary>
    /// What keeps this from being whole evidence, in words; null when it is. It never throws, whatever the record
    /// was made of (a member that is null, a text that ends in half a pair), and it is null exactly where this,
    /// written as it is kept (<see cref="ToJson"/>, <c>ToJsonString()</c>), is read back by <see cref="Read"/> as
    /// what it is (a value held here in another spelling than the canonical one would be read back as another text,
    /// and is not whole):
    /// after the rules of the record itself (<see cref="Rules"/>, the same ones a reading is held to), it is
    /// written and read, so whatever a reading refuses (a value too deep, a name twice in what was seen, more
    /// things than a list holds, a file too large, an id that is only white space) is refused here for the same
    /// reason and in the same words, and the two can't come apart. Asking costs one writing and one reading.
    /// </summary>
    public string? Problem
    {
        get
        {
            try
            {
                if (Rules is { } rule) return rule;
                var read = Strictly(ToJson().ToJsonString());
                return read.Value == null ? AppText.Shown(read.Why ?? "It is not read back as it is written.", 2000)
                    : read.Value.Fingerprint != Fingerprint ? "It is not read back as what it is: written and read, it says something else."
                    : null;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return $"It can't be written as a record ({ex.GetType().Name}): something in it is missing where a value belongs, or a text in it is not Unicode (half of a pair).";
            }
        }
    }

    /// <summary>Whether <paramref name="text"/> holds no half of a surrogate pair standing alone.</summary>
    private static bool Paired(string text)
    {
        for (var i = 0; i < text.Length; i++)
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            else if (char.IsSurrogate(text[i])) return false;
        return true;
    }

    /// <summary>What the record itself has to be, read or made here: one set of rules for both. Of evidence made here it may throw, which <see cref="Problem"/> takes for not whole.</summary>
    private string? Rules =>
        new[] { EvidenceId, RunId, TaskId, AttemptId, InvocationId, LandingId }.Concat(Artifacts.Select(a => a.Id)).Any(id => id != null && !Paired(id)) ? "An id in it is not Unicode: it holds half of a pair, which no file keeps as it is."
        : !FactRules.Id(EvidenceId) || !FactRules.Id(RunId) || !FactRules.Id(TaskId) || !FactRules.Id(AttemptId) || !FactRules.Id(InvocationId) ? "The evidence, the run, the task, the go at the task and the driver's go are each named by an id."
        : !CheckPurpose.All.Contains(Purpose) ? $"\"{AppText.Shown(Purpose, 80)}\" is not something a go is for."
        : !GitIds.Full(Commit) || !GitIds.Full(Tree) || !GitIds.Full(Base) || Target != null && !GitIds.Full(Target) ? "The commit, its tree, the base and the target are full object ids: a short name or a branch is not an identity."
        : Purpose == CheckPurpose.Landing != (LandingId != null) ? "Which landing it is of is said exactly for a go at what would land."
        : LandingId != null && (!FactRules.Id(LandingId) || Target == null) ? "A go at what would land names the landing and the tip of the branch it would land on."
        : !FactRules.Name(Scenario) || ScenarioVersion <= 0 || !FactRules.Name(Profile) || ProfileVersion <= 0 || !FactRules.Name(Driver) || DriverVersion <= 0 ? "The scenario, the profile and the driver are each named with a version of 1 or more."
        : !Canonical.IsDigest(Spec) || !Canonical.IsDigest(Environment) ? "The scenario and the environment are named by their digests: a name alone can come to mean another thing."
        : Observed.Process != null && !Canonical.IsDigest(Observed.Process) || Observed.Build != null && !Canonical.IsDigest(Observed.Build) ? "The process and the build that were observed are named by digests."
        : Assertions.Any(a => !FactRules.Name(a.Step) || !FactRules.Name(a.Id) || a.Ordinal <= 0 || !AssertionOutcome.All.Contains(a.Outcome)) ? "Each thing seen names its step and itself, where it came in order, and whether it held, failed or wasn't looked at."
        : FactRules.Twice(Assertions, a => a.Step + "/" + a.Id) is { } twice ? $"{AppText.Shown(twice, 80)} is reported twice: which of the two was seen isn't known."
        : FactRules.Twice(Assertions, a => a.Ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture)) is { } place ? $"Two things are said to have come at {place} in the order of doing."
        : Assertions.Any(a => !Canonical.IsCanonical(a.Expected) || !Canonical.IsCanonical(a.Actual)) ? $"What was expected and what was seen are each kept as JSON in the canonical form, with no number that can't be kept exactly: {Canonical.NumberRule}"
        : Assertions.Any(a => a.Expected.Length > FactObject.MaxText) ? $"What a scenario expects of one thing is {FactObject.MaxText} characters at most as it is kept."
        : Assertions.Any(a => a.Actual.Length > MaxValue) ? $"What was seen of one thing is {MaxValue} characters at most as it is kept; a text longer than that is kept as its beginning, and said to be cut."
        : Assertions.Any(a => a.Outcome == AssertionOutcome.NotObserved && a.Actual != "null") ? "Something that wasn't looked at has nothing that was seen for it."
        : Assertions.Any(a => a.Absent && a.Outcome == AssertionOutcome.NotObserved) ? "Something that wasn't looked at can't have been found not to be there."
        : Assertions.Any(a => a.Absent && a.Actual != "null") ? "Something that was not there has nothing that was seen for it."
        : Says.FirstOrDefault(w => !AppSays.All.Contains(w)) is { } word ? $"\"{AppText.Shown(word, 80)}\" is not something this LlamaTree knows a driver to say."
        : FactRules.Twice(Says, w => w) is { } again ? $"The driver is said twice to say \"{AppText.Shown(again, 80)}\"."
        : !Says.Contains(AppSays.Absent) && Assertions.Any(a => a.Absent) ? "Something is said not to have been there by a driver that doesn't say it can tell that from null (\"says\" has no \"absent\")."
        : Assertions.Any(a => a.Cut != null && (a.Outcome == AssertionOutcome.NotObserved || a.Absent)) ? "Something that wasn't looked at, or was not there, has nothing that was cut."
        : Assertions.Any(a => a.Cut != null && a.ActualText == null) ? "Only a text is kept as its beginning: what was cut is seen as a text."
        : Assertions.Any(a => a.Cut != null && a.Cut.Characters <= a.ActualText!.Length) ? "A text that was cut was longer than the beginning that is kept of it."
        : Assertions.Any(a => a.Cut != null && (a.Actual.Length < AppCut.LeastKept || a.Actual.Length > FactObject.MaxText)) ? $"A text that was cut is kept as far as may be: its beginning, as it is written with its quotes, is {AppCut.LeastKept} to {FactObject.MaxText} characters."
        : Assertions.Any(a => a.Cut != null && !Canonical.IsDigest(a.Cut.Sha256)) ? "A text that was cut is named by the digest of the whole of it."
        : !AppCompletion.All.Contains(Completion) ? $"\"{AppText.Shown(Completion, 80)}\" is not a way a go ends."
        : !AppCleanup.All.Contains(Cleanup) ? $"\"{AppText.Shown(Cleanup, 80)}\" is not something that can be said of what was put away."
        : Artifacts.Any(a => !FactRules.Id(a.Id) || !Canonical.IsDigest(a.Digest)) || FactRules.Twice(Artifacts, a => a.Id) != null ? "Each thing kept beside it is named by an id, once, and the digest of its contents."
        : null;

    /// <summary>
    /// What the driver that wrote this can say, each an <see cref="AppSays"/>. A set. Empty for a driver that says
    /// none of them, which is every record written before there were any: it is written as "says" only when there
    /// is something in it, so such a record keeps the bytes and the fingerprint it had.
    /// </summary>
    public IReadOnlyList<string> Says { get; init; } = [];

    /// <summary>What it says, without when: every set in one order.</summary>
    private JsonObject Said()
    {
        var said = Written();
        if (Says.Count > 0) said["says"] = new JsonArray([.. Says.Order(StringComparer.Ordinal).Select(w => (JsonNode)w)]);
        return said;
    }

    private JsonObject Written() => new()
    {
        ["schema"] = Schema, ["evidenceId"] = EvidenceId, ["run"] = RunId, ["task"] = TaskId, ["attempt"] = AttemptId, ["invocation"] = InvocationId, ["purpose"] = Purpose,
        ["commit"] = Commit, ["tree"] = Tree, ["base"] = Base, ["target"] = Target, ["landingId"] = LandingId,
        ["scenario"] = Scenario, ["scenarioVersion"] = ScenarioVersion, ["spec"] = Spec, ["environment"] = Environment,
        ["profile"] = Profile, ["profileVersion"] = ProfileVersion, ["driver"] = Driver, ["driverVersion"] = DriverVersion,
        ["observed"] = new JsonObject { ["process"] = Observed.Process, ["build"] = Observed.Build },
        ["assertions"] = new JsonArray([.. Assertions.OrderBy(a => a.Step, StringComparer.Ordinal).ThenBy(a => a.Id, StringComparer.Ordinal).Select(a =>
        {
            var seen = new JsonObject { ["step"] = a.Step, ["id"] = a.Id, ["ordinal"] = a.Ordinal, ["outcome"] = a.Outcome, ["expected"] = FactRules.Node(a.Expected), ["actual"] = FactRules.Node(a.Actual) };
            // Only where it is so: a record that doesn't say it keeps the bytes and the fingerprint it had.
            if (a.Absent) seen["absent"] = true;
            if (a.Cut != null) seen["cut"] = new JsonObject { ["characters"] = a.Cut.Characters, ["sha256"] = a.Cut.Sha256 };
            return (JsonNode)seen;
        })]),
        ["completion"] = Completion, ["cleanup"] = Cleanup,
        ["artifacts"] = new JsonArray([.. Artifacts.OrderBy(a => a.Id, StringComparer.Ordinal).Select(a => (JsonNode)new JsonObject { ["id"] = a.Id, ["digest"] = a.Digest })]),
    };

    /// <summary>
    /// What duplicates are found by: a digest of everything it says (<see cref="Canonical.Digest"/>), without
    /// <see cref="ObservedAt"/> and with every set in one order. The same go delivered twice is one piece of evidence.
    /// </summary>
    public string Fingerprint => Canonical.Digest(Record, Said());

    /// <summary>As it is kept: every property written, what is absent as null, every set in one order.</summary>
    public JsonObject ToJson()
    {
        var o = Said();
        o["observedAt"] = FactRules.Time(ObservedAt);
        return o;
    }

    /// <summary>
    /// Whether one thing seen says it was not there: "absent", which may be left out (or null, as "says" and "cut"
    /// may) and is otherwise true or false and nothing like them. Anything else left in it is no part of this
    /// version of the record, and is refused as that.
    /// </summary>
    private static bool NotThere(FactObject seen)
    {
        var absent = false;
        foreach (var p in seen.Rest())
            if (p.Name != "absent") throw new FactRefused(FactProblem.Unknown, $"The application evidence: \"{AppText.Shown(p.Name, 80)}\", said of something that was seen, is not part of this version of the record.");
            else if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Null) absent = false;
            else if (p.Value.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False) absent = p.Value.GetBoolean();
            else throw seen.Invalid("absent", "is neither true nor false.");
        return absent;
    }

    /// <summary>What one thing seen says was cut: "cut", which may be left out (or null) and is otherwise an object with how long the whole was and its digest, and nothing else.</summary>
    private static AppCut? WasCut(FactObject seen)
    {
        if (seen.ObjectIfAny("cut") is not { } cut) return null;
        var whole = new AppCut(cut.Long("characters", 1), cut.Text("sha256"));
        cut.Done();
        return whole;
    }

    /// <summary>The evidence kept as <paramref name="json"/>, or why it isn't read.</summary>
    public static FactRead<AppEvidence> Read(string? json)
    {
        var read = Strictly(json);
        // Why it was refused quotes what was written (a name, a word, a number as it stood): nothing in it is left to act.
        return read.Why == null ? read : read with { Why = AppText.Shown(read.Why, int.MaxValue) };
    }

    private static FactRead<AppEvidence> Strictly(string? json) => FactObject.Read(json, "The application evidence", Schema, o =>
    {
        var (id, run, task, attempt, invocation, purpose) = (o.Text("evidenceId"), o.Text("run"), o.Text("task"), o.Text("attempt"), o.Text("invocation"), o.Text("purpose"));
        var (commit, tree, @base, target, landing) = (o.Text("commit"), o.Text("tree"), o.Text("base"), o.TextOrNull("target"), o.TextOrNull("landingId"));
        var (scenario, scenarioVersion, spec, environment) = (o.Text("scenario"), o.Int("scenarioVersion", int.MinValue), o.Text("spec"), o.Text("environment"));
        var (profile, profileVersion, driver, driverVersion) = (o.Text("profile"), o.Int("profileVersion", int.MinValue), o.Text("driver"), o.Int("driverVersion", int.MinValue));
        var seen = o.Object("observed");
        var observed = new AppObserved(seen.TextOrNull("process"), seen.TextOrNull("build"));
        seen.Done();
        var assertions = o.List("assertions", a => new AppAssertion(a.Text("step"), a.Text("id"), a.Int("ordinal", int.MinValue), a.Text("outcome"), a.Json("expected"), a.Json("actual", MaxValue), Cut: WasCut(a), Absent: NotThere(a)));
        var (completion, cleanup) = (o.Text("completion"), o.Text("cleanup"));
        var artifacts = o.List("artifacts", a => new ArtifactRef(a.Text("id"), a.Text("digest")));
        var at = o.Time("observedAt");
        var says = o.Texts("says", optional: true);
        o.Done();
        var evidence = new AppEvidence(id, run, task, attempt, invocation, purpose, commit, tree, @base, target, landing, scenario, scenarioVersion, spec, environment, profile, profileVersion, driver, driverVersion,
            observed, assertions, completion, cleanup, artifacts, at) { Says = says };
        return evidence.Rules is { } problem ? throw o.NotWhole(problem) : evidence;
    });
}

/// <summary>
/// What evidence is asked for now: exactly what a go would have to have been a go at to say anything of it. Every
/// part of it is compared (<see cref="AppFreshness.Of"/>): the same files are not enough.
/// </summary>
/// <param name="Build">The digest of what is built and would be started now; null while that isn't known.</param>
internal sealed record AppNeed(string RunId, string TaskId, string AttemptId, string Purpose, string Commit, string Tree, string Base, string? Target, string? LandingId,
    string Scenario, int ScenarioVersion, string Spec, string Environment, string Profile, int ProfileVersion, string Driver, int DriverVersion, string? Build)
{
    /// <summary>What <paramref name="e"/> was itself a go at.</summary>
    public static AppNeed Of(AppEvidence e) => new(e.RunId, e.TaskId, e.AttemptId, e.Purpose, e.Commit, e.Tree, e.Base, e.Target, e.LandingId, e.Scenario, e.ScenarioVersion, e.Spec, e.Environment,
        e.Profile, e.ProfileVersion, e.Driver, e.DriverVersion, e.Observed.Build);
}

/// <summary>What moved between a go and what is asked for now. Any one of them, and the go says nothing of it.</summary>
internal static class AppStale
{
    public const string Commit = "commit", Tree = "tree", Base = "base", Target = "target", Landing = "landing", Profile = "profile", Driver = "driver", Scenario = "scenario", Spec = "spec",
        Environment = "environment", Run = "run", Task = "task", Attempt = "attempt", Purpose = "purpose", Build = "build";
    /// <summary>The build wasn't observed by the go, or isn't known for what is asked now: unknown is never taken for the same.</summary>
    public const string BuildUnknown = "buildUnknown";
}

/// <summary>
/// Whether evidence still says anything of what is asked for now. Stricter than the same files: a new target,
/// profile, driver, version of the scenario, go at the task or build needs a new observation, and so does another
/// commit that happens to hold the same tree, which takes nothing over from the one that was observed.
/// </summary>
/// <param name="Changed">What moved, each an <see cref="AppStale"/>, in one order. Empty when the evidence applies.</param>
/// <param name="Why">The same in words for the person; null when the evidence applies.</param>
internal sealed record AppFreshness(IReadOnlyList<string> Changed, string? Why)
{
    /// <summary>Whether the evidence is of exactly what is asked for.</summary>
    public bool Applies => Changed.Count == 0;

    /// <summary>How <paramref name="e"/> stands to what is asked for <paramref name="now"/>.</summary>
    public static AppFreshness Of(AppEvidence e, AppNeed now)
    {
        var changed = new List<string>();
        var why = new List<string>();
        void Moved(bool moved, string what, string words)
        {
            if (!moved) return;
            changed.Add(what);
            why.Add(words);
        }
        Moved(e.Commit != now.Commit, AppStale.Commit, e.Tree == now.Tree
            ? $"It was of the commit {GitIds.Short(e.Commit)}, and what is asked about is {GitIds.Short(now.Commit)}: the same files, and another commit, which takes nothing over from the one that was observed."
            : $"It was of the commit {GitIds.Short(e.Commit)}, and what is asked about is {GitIds.Short(now.Commit)}.");
        Moved(e.Tree != now.Tree, AppStale.Tree, "The files are not the ones it ran against.");
        Moved(e.Base != now.Base, AppStale.Base, "The commit the work started from is another.");
        Moved(e.Target != now.Target, AppStale.Target, "The branch it is to land on has moved, or is another.");
        Moved(e.LandingId != now.LandingId, AppStale.Landing, "It was of another landing.");
        Moved(e.Profile != now.Profile || e.ProfileVersion != now.ProfileVersion, AppStale.Profile, $"The profile is {now.Profile} version {now.ProfileVersion}, and it ran with {e.Profile} version {e.ProfileVersion}.");
        Moved(e.Driver != now.Driver || e.DriverVersion != now.DriverVersion, AppStale.Driver, $"The driver is {now.Driver} version {now.DriverVersion}, and it ran with {e.Driver} version {e.DriverVersion}.");
        Moved(e.Scenario != now.Scenario || e.ScenarioVersion != now.ScenarioVersion, AppStale.Scenario, $"The scenario is {now.Scenario} version {now.ScenarioVersion}, and it was a go at {e.Scenario} version {e.ScenarioVersion}.");
        Moved(e.Spec != now.Spec, AppStale.Spec, "The scenario as it is approved now is not the one it was a go at.");
        Moved(e.Environment != now.Environment, AppStale.Environment, "What it ran in (the driver's build, the fixture, what the profile resolves to) has changed.");
        Moved(e.RunId != now.RunId, AppStale.Run, "It belongs to another run.");
        Moved(e.TaskId != now.TaskId, AppStale.Task, "It belongs to another task.");
        Moved(e.AttemptId != now.AttemptId, AppStale.Attempt, "The task has been done again since: it was of an earlier go.");
        Moved(e.Purpose != now.Purpose, AppStale.Purpose, $"It was run for something else ({e.Purpose}, and {now.Purpose} is asked for).");
        if (e.Observed.Build == null || now.Build == null) Moved(true, AppStale.BuildUnknown, e.Observed.Build == null ? "Which build it ran against wasn't observed." : "What is built now isn't known yet, so nothing says it ran against that.");
        else Moved(e.Observed.Build != now.Build, AppStale.Build, "What is built now is not what it ran against.");
        return new AppFreshness(changed, changed.Count == 0 ? null : string.Join(" ", why));
    }
}
