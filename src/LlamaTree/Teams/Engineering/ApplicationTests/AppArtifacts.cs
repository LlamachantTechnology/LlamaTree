using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// The kinds of thing kept of a go at a scenario. The list is fixed: each kind has one media type, and nothing of
/// another kind or type is kept (no archive, no page, no program, no video).
/// </summary>
internal static class AppArtifactKind
{
    /// <summary>The evidence record of a go (<see cref="AppEvidence"/>): what a judgment is made from. Required, kept raw, never given out.</summary>
    public const string Evidence = "evidence";
    /// <summary>What a driver kept beside a go for a person to read (<see cref="AppHttpDelivery.ToJson"/>). Required for a go that has one.</summary>
    public const string Trace = "trace";
    /// <summary>A part of what the application or its driver printed. Optional.</summary>
    public const string Console = "console";
    /// <summary>A picture of the application's own window, taken with masking on. Optional.</summary>
    public const string Screenshot = "screenshot";
    /// <summary>What was said of a crash, in words. Optional. Never a dump.</summary>
    public const string Crash = "crash";

    public static readonly IReadOnlyList<string> All = [Evidence, Trace, Console, Screenshot, Crash];

    public const string Json = "application/json", Text = "text/plain; charset=utf-8", Png = "image/png";

    /// <summary>The one media type of <paramref name="kind"/>; null for what is no kind.</summary>
    public static string? MediaType(string? kind) => kind switch { Evidence or Trace => Json, Console or Crash => Text, Screenshot => Png, _ => null };

    /// <summary>Whether a go's proof rests on it: such a record does not expire, is not deleted while the run is kept, and its loss is the proof's.</summary>
    public static bool Required(string? kind) => kind is Evidence or Trace;
}

/// <summary>What was done to an artifact's contents before they were kept.</summary>
internal static class AppRedaction
{
    /// <summary>Kept as it was handed over, secrets and all, because a judgment compares from the values themselves. Never given out.</summary>
    public const string Raw = "raw";
    /// <summary>A text that went through the pass (<see cref="AppArtifactText"/>).</summary>
    public const string Redacted = "redacted";
    /// <summary>A picture whose taker said masking was on when it was taken. Its points can't be looked at here: that word is all there is.</summary>
    public const string MaskedByCapture = "masked-by-capture";
    /// <summary>Nothing in it could be anyone's secret. No kind there is today is kept so.</summary>
    public const string NotApplicable = "not-applicable";

    public static readonly IReadOnlyList<string> All = [Raw, Redacted, MaskedByCapture, NotApplicable];

    /// <summary>Whether something kept so may be given out by an explicit export.</summary>
    public static bool Exportable(string? state) => state is Redacted or MaskedByCapture or NotApplicable;
}

/// <summary>Whether what an artifact's entry names is there.</summary>
internal static class AppPresence
{
    public const string Present = "present";
    /// <summary>Its time was up, and it was removed. What it was is still said.</summary>
    public const string Expired = "expired";
    /// <summary>The person removed it.</summary>
    public const string Deleted = "deleted";
    /// <summary>It should be there and is not.</summary>
    public const string Missing = "missing";
    /// <summary>What is there is not what was kept: another length, another digest, or a link to somewhere else.</summary>
    public const string Altered = "altered";

    public static readonly IReadOnlyList<string> All = [Present, Expired, Deleted, Missing, Altered];
}

/// <summary>Why the artifact store refused something, beyond what every store refuses for (<see cref="AppRefused.Busy"/>, <see cref="AppRefused.Unreadable"/>, <see cref="AppRefused.NotAllowed"/>, <see cref="AppRefused.Misplaced"/>).</summary>
internal static class AppArtifactRefused
{
    /// <summary>The kind is none there is.</summary>
    public const string UnknownKind = "unknown_kind";
    /// <summary>What it is said to be of (the go, the scenario) is not named as those are, or something given with it is not as it has to be.</summary>
    public const string Invalid = "invalid_artifact";
    /// <summary>It is of another run, the store's folder is, or this run keeps nothing by that id.</summary>
    public const string NotThisRuns = "not_this_runs";
    /// <summary>What was given as an id is none: a path, an address, a name. Nothing is looked for by it.</summary>
    public const string NotAnId = "not_an_id";
    /// <summary>A folder or file of the store is a link to somewhere else, or has another name somewhere else.</summary>
    public const string Linked = "linked";
    /// <summary>The contents are an archive, a program, a script or markup, whatever they are called.</summary>
    public const string ActiveContent = "active_content";
    /// <summary>The contents are not what the kind says: no PNG, no text, no evidence of this go.</summary>
    public const string NotAsDeclared = "not_as_declared";
    /// <summary>There is nothing in it.</summary>
    public const string Empty = "empty";
    /// <summary>It is more than one thing of its kind may be, and its kind is not one that is kept cut.</summary>
    public const string TooLarge = "too_large";
    /// <summary>The go already has as many of that kind as a go may.</summary>
    public const string QuotaKind = "quota_kind";
    /// <summary>The go already has as much beside its records as a go may.</summary>
    public const string QuotaInvocation = "quota_invocation";
    /// <summary>The run already has as much as a run may: of what is optional, or of records.</summary>
    public const string QuotaRun = "quota_run";
    /// <summary>A picture is taken only when masking was on and the person allowed pictures for the run.</summary>
    public const string CaptureDisabled = "capture_disabled";
    /// <summary>The go has such a record already, with other contents: a record is never replaced.</summary>
    public const string AlreadyKept = "already_kept";
    /// <summary>What was staged under that id is kept already: nothing is kept twice under one id.</summary>
    public const string AlreadyFinal = "already_final";
    /// <summary>Nothing is staged under that id (it was cleared away, or never was).</summary>
    public const string NotStaged = "not_staged";
    /// <summary>What is there is not what was kept, or not what the reference names.</summary>
    public const string Altered = "altered";
    public const string Expired = "expired", Deleted = "deleted", Missing = "missing";
    /// <summary>The list of what is kept does not carry the host's check value, or not the one its contents come to.</summary>
    public const string IndexAltered = "index_altered";
    /// <summary>It is kept raw, and what is kept raw is never given out.</summary>
    public const string RawNotExported = "raw_not_exported";
    /// <summary>A record a proof rests on is removed only with its run.</summary>
    public const string RequiredRecord = "required_record";
}

/// <summary>
/// How much is kept. Every number has a name; a test may make a store with smaller ones.
/// </summary>
/// <remarks>
/// Records and what is optional are counted apart, for a go and for a run: nothing optional is ever counted against
/// the room records have, so no number of pictures or printed lines keeps a go's evidence from being kept. What was
/// removed (expired or deleted) still counts as one thing, since its entry is still kept; its bytes no longer count.
/// </remarks>
internal sealed record AppArtifactLimits
{
    /// <summary>The most one thing of each kind may be, in bytes. Evidence: what a record's file may be (<see cref="FactObject.MaxBytes"/>).</summary>
    public const int MaxEvidenceBytes = FactObject.MaxBytes, MaxTraceBytes = 1024 * 1024, MaxConsoleBytes = 256 * 1024, MaxScreenshotBytes = 2 * 1024 * 1024, MaxCrashBytes = 64 * 1024;
    /// <summary>The most that is looked at of anything handed over: a text longer than its kind keeps is kept cut, from at most this.</summary>
    public const int MaxOffered = 16 * 1024 * 1024;
    /// <summary>How many times what a text's kind keeps is looked through of a text that is longer: what is beyond is not looked at, and the text is kept as cut.</summary>
    public const int LookedTimes = 4;
    /// <summary>How many of each kind one go may have.</summary>
    public const int EvidenceEach = 1, TraceEach = 1, ConsoleEach = 2, ScreenshotEach = 4, CrashEach = 1;
    /// <summary>What one go may have beside its records, in all.</summary>
    public const int InvocationOptionalCount = 6;
    public const long InvocationOptionalBytes = 8L * 1024 * 1024;
    /// <summary>What one run may have beside its records, in all.</summary>
    public const int RunOptionalCount = 2000;
    public const long RunOptionalBytes = 256L * 1024 * 1024;
    /// <summary>The room a run's records have to themselves.</summary>
    public const int RunRequiredCount = 4000;
    public const long RunRequiredBytes = 1024L * 1024 * 1024;
    /// <summary>How long what is optional is kept, in days, by kind.</summary>
    public const int ConsoleDays = 30, ScreenshotDays = 14, CrashDays = 30;
    /// <summary>How long something staged and not kept is left before it is cleared away, in minutes.</summary>
    public const int StagingMinutes = 60;
    /// <summary>The most entries of one folder that clearing away looks at in one go.</summary>
    public const int MaxSwept = 10000;

    public static readonly AppArtifactLimits Default = new();

    public int EvidenceBytes { get; init; } = MaxEvidenceBytes;
    public int TraceBytes { get; init; } = MaxTraceBytes;
    public int ConsoleBytes { get; init; } = MaxConsoleBytes;
    public int ScreenshotBytes { get; init; } = MaxScreenshotBytes;
    public int CrashBytes { get; init; } = MaxCrashBytes;
    public int Offered { get; init; } = MaxOffered;
    public int ConsoleCount { get; init; } = ConsoleEach;
    public int ScreenshotCount { get; init; } = ScreenshotEach;
    public int CrashCount { get; init; } = CrashEach;
    public int GoOptionalCount { get; init; } = InvocationOptionalCount;
    public long GoOptionalBytes { get; init; } = InvocationOptionalBytes;
    public int OptionalCount { get; init; } = RunOptionalCount;
    public long OptionalBytes { get; init; } = RunOptionalBytes;
    public int RequiredCount { get; init; } = RunRequiredCount;
    public long RequiredBytes { get; init; } = RunRequiredBytes;
    public TimeSpan ConsoleLifetime { get; init; } = TimeSpan.FromDays(ConsoleDays);
    public TimeSpan ScreenshotLifetime { get; init; } = TimeSpan.FromDays(ScreenshotDays);
    public TimeSpan CrashLifetime { get; init; } = TimeSpan.FromDays(CrashDays);
    public TimeSpan StagingLifetime { get; init; } = TimeSpan.FromMinutes(StagingMinutes);

    /// <summary>The most one thing of <paramref name="kind"/> may be, and how many of them one go may have.</summary>
    public (int Bytes, int Each) Of(string kind) => kind switch
    {
        AppArtifactKind.Evidence => (EvidenceBytes, EvidenceEach),
        AppArtifactKind.Trace => (TraceBytes, TraceEach),
        AppArtifactKind.Console => (ConsoleBytes, ConsoleCount),
        AppArtifactKind.Screenshot => (ScreenshotBytes, ScreenshotCount),
        AppArtifactKind.Crash => (CrashBytes, CrashCount),
        _ => (0, 0),
    };

    /// <summary>How long something of <paramref name="kind"/> is kept; null for a record, which is kept as long as its run.</summary>
    public TimeSpan? Lifetime(string kind) => kind switch
    {
        AppArtifactKind.Console => ConsoleLifetime, AppArtifactKind.Screenshot => ScreenshotLifetime, AppArtifactKind.Crash => CrashLifetime, _ => null,
    };
}

/// <summary>
/// What travels with an artifact for a person to tell it by: display text and nothing else. Each is kept only as
/// <see cref="AppArtifactText.Label"/> gives it (through the pass, on one line, with nothing in it left to act,
/// bounded), and nothing is ever opened, fetched or found by one.
/// </summary>
/// <param name="Title">The window's or the page's title.</param>
/// <param name="Url">The address the application was at.</param>
/// <param name="FileName">What the driver called the file. Never where it is kept.</param>
/// <param name="Sample">The name of the sample or fixture it was taken with.</param>
internal sealed record AppArtifactLabels(string? Title = null, string? Url = null, string? FileName = null, string? Sample = null)
{
    public static readonly AppArtifactLabels None = new();
}

/// <summary>That an artifact's contents were removed, when and why. Its entry stays, so that a record that names it still reads.</summary>
/// <param name="Why"><see cref="AppPresence.Expired"/> or <see cref="AppPresence.Deleted"/>.</param>
internal sealed record AppArtifactGone(DateTime At, string Why);

/// <summary>
/// One thing kept of a go, as the list of what is kept says it.
/// </summary>
/// <param name="Id">The id the host made for it: 32 hexadecimal digits at random, made from nothing anyone gave.</param>
/// <param name="Kind">An <see cref="AppArtifactKind"/>.</param>
/// <param name="Bytes">How many bytes are kept.</param>
/// <param name="Digest">"sha256:" and the SHA-256 of the bytes that are kept.</param>
/// <param name="Redaction">An <see cref="AppRedaction"/>.</param>
/// <param name="Expires">When it is removed; null for a record, which is kept as long as its run.</param>
/// <param name="Invocation">The go it is of, as the host names it.</param>
/// <param name="Complete">
/// Whether what is kept is all there was. False for a text that was cut to what its kind keeps, and for one whose
/// taker said it was cut already: then <paramref name="WholeBytes"/> says how long all of it was.
/// </param>
/// <param name="WholeBytes">For what is not complete: how many bytes were handed over, or how many its taker said there were.</param>
/// <param name="WholeDigest">For a text cut here: the digest of all of it as it was after the pass, of which what is kept is the beginning. Null where it was cut before it came, and where it was longer than is looked through (<see cref="AppArtifactLimits.LookedTimes"/>).</param>
internal sealed record AppArtifact(string Id, string Kind, string MediaType, long Bytes, string Digest, string Redaction, DateTime Created, DateTime? Expires, string Invocation, string Scenario,
    bool Required, bool Complete, long? WholeBytes, string? WholeDigest, AppArtifactLabels Labels, AppArtifactGone? Gone = null);

/// <summary>Something handed over to be kept.</summary>
/// <param name="Kind">An <see cref="AppArtifactKind"/>.</param>
/// <param name="Invocation">The go the host started the driver for: the host's own word, never the delivery's.</param>
/// <param name="Scenario">The scenario the host started it for.</param>
/// <param name="Bytes">The contents. Whatever wrote them, they are looked at as what a stranger wrote.</param>
internal sealed record AppArtifactOffer(string Kind, string Invocation, string Scenario, byte[] Bytes)
{
    public AppArtifactLabels Labels { get; init; } = AppArtifactLabels.None;
    /// <summary>For a picture: whoever took it says masking was on when it was taken. Without that no picture is kept.</summary>
    public bool MaskedAtCapture { get; init; }
    /// <summary>Where the contents were cut before they came: how many bytes there were in all. Only a text that is optional may be handed over cut.</summary>
    public long? CutFrom { get; init; }
    /// <summary>The scenario, where it is at hand: what it sends or expects under a name that says a secret is taken out of a text wherever it stands again.</summary>
    public AppSpec? Spec { get; init; }
}

/// <summary>Something written and looked at, and not kept yet: what <see cref="AppArtifacts.Stage"/> gives for <see cref="AppArtifacts.Finalize"/>. Only the store makes one.</summary>
internal sealed class AppStaged
{
    internal AppStaged(AppArtifact draft, DateTime at) => (Draft, At) = (draft, at);

    /// <summary>When it was staged, by the store's clock, to the second: part of the name it is staged under, so that what was left behind is told from what is on its way by that clock and no other.</summary>
    internal DateTime At { get; }

    /// <summary>What it will be kept as, but for when.</summary>
    internal AppArtifact Draft { get; }
    public string Id => Draft.Id;
    public string Kind => Draft.Kind;
    public string Digest => Draft.Digest;
    public long Bytes => Draft.Bytes;
}

/// <summary>What a reference to an artifact says: the run it is of, the id, and the digest where the reference carries one.</summary>
internal sealed record AppArtifactRef(string Run, string Id, string? Digest = null);

/// <summary>An artifact with its contents, read and found to be what was kept.</summary>
internal sealed record AppArtifactContent(AppArtifact Artifact, byte[] Bytes);

/// <summary>An artifact as it is found now.</summary>
/// <param name="Presence">An <see cref="AppPresence"/>.</param>
/// <param name="Why">In words, for anything but present.</param>
internal sealed record AppArtifactState(AppArtifact Artifact, string Presence, string? Why);

/// <summary>Whether the records a go's proof rests on are there as they were kept.</summary>
internal static class AppProofState
{
    /// <summary>Every record of the go is there, and is what was kept.</summary>
    public const string Stands = "stands";
    /// <summary>A record of the go is lost or altered, or the list of what is kept can't be gone by: nothing of that go is evidence.</summary>
    public const string Invalid = "invalid";
    /// <summary>No evidence record was ever kept for the go: there is nothing for a proof to rest on.</summary>
    public const string NotKept = "notKept";

    public static readonly IReadOnlyList<string> All = [Stands, Invalid, NotKept];
}

/// <summary>
/// What the store says of one go's proof, for whoever asks the judge: only a go whose proof stands is passed on as
/// evidence (<see cref="AppArtifacts.Observation"/> does that). What is optional never decides it: a picture or a
/// printed text that is missing or has expired is said (<paramref name="Attachments"/>), and the proof stands.
/// </summary>
/// <param name="State">An <see cref="AppProofState"/>.</param>
/// <param name="Code">For anything but <see cref="AppProofState.Stands"/>: an <see cref="AppArtifactRefused"/>.</param>
/// <param name="Records">The go's records (evidence, and a trace where it has one), each as it is found.</param>
/// <param name="Attachments">What is optional, each as it is found.</param>
internal sealed record AppProof(string Invocation, string State, string? Code, string? Why, IReadOnlyList<AppArtifactState> Records, IReadOnlyList<AppArtifactState> Attachments)
{
    public bool Stands => State == AppProofState.Stands;
}

/// <summary>That the person allowed pictures to be taken for a run, where and when.</summary>
internal sealed record AppCaptureConsent(string Surface, DateTime At);

/// <summary>What clearing away came to (<see cref="AppArtifacts.Recover"/>).</summary>
/// <param name="Staged">Things staged and never kept, past their time: removed.</param>
/// <param name="Unreferenced">Files among what is kept that the list does not name, or names as removed: removed.</param>
/// <param name="Temporary">Lists written and never put in place: removed.</param>
/// <param name="Expired">Optional things whose time was up: removed, their entries kept.</param>
/// <param name="Skipped">What was found and left as it is: not the store's by its name, a folder, or more than is looked at in one go.</param>
internal sealed record AppCleaned(int Staged, int Unreferenced, int Temporary, int Expired, int Skipped);

/// <summary>What is kept of one run's goes at its scenarios. A shape only: every call answers that nothing is built yet.</summary>
internal sealed partial class AppArtifacts(string runFolder, string run, IEnumerable<string>? checkouts = null, TimeProvider? time = null, JournalFiles? files = null, byte[]? key = null,
    AppArtifactLimits? limits = null, MachineDetails? machine = null)
{
    public static AppArtifacts Of(EngineeringStore store, string runId, IEnumerable<string> checkouts, byte[]? key = null, TimeProvider? time = null) =>
        new(AppScenarioStore.FolderOf(store, runId), runId, checkouts, time, key: key);

    public const string FolderName = "app-artifacts", IndexFile = "index.json", OfFile = "of.json", KeptFolder = "kept", StagingFolder = "_staging";
    public const int Schema = 1;
    public const string KeptEnding = ".dat", StagedEnding = ".part";
    public const int MaxIndexBytes = 32 * 1024 * 1024;
    private const string NotBuilt = "not_built", Why = "Nothing is built here yet.";

    private readonly object?[] _given = [runFolder, checkouts, time, files, key, limits, machine];

    public static bool IsId(string? text) => false;

    public string Run => run ?? "";

    public static string StagedName(AppStaged staged) => "";

    public AppOutcome<AppStaged> Stage(AppArtifactOffer offer) => AppOutcome<AppStaged>.No(NotBuilt, Why);
    public AppOutcome<AppArtifact> Finalize(AppStaged staged) => AppOutcome<AppArtifact>.No(NotBuilt, Why);
    public AppOutcome<AppArtifact> Keep(AppArtifactOffer offer) => AppOutcome<AppArtifact>.No(NotBuilt, Why);
    public AppOutcome<AppArtifactContent> Read(AppArtifactRef reference) => AppOutcome<AppArtifactContent>.No(NotBuilt, Why);
    public AppOutcome<AppArtifactState> Look(AppArtifactRef reference) => AppOutcome<AppArtifactState>.No(NotBuilt, Why);
    public AppOutcome<IReadOnlyList<AppArtifactState>> List(string ofRun) => AppOutcome<IReadOnlyList<AppArtifactState>>.No(NotBuilt, Why);
    public AppOutcome<AppProof> Proof(string ofRun, string invocation) => AppOutcome<AppProof>.No(NotBuilt, Why);
    public AppOutcome<AppObservation> Observation(string ofRun, string invocation, string scenario) => AppOutcome<AppObservation>.No(NotBuilt, Why);
    public AppOutcome<AppArtifactContent> Export(AppActor by, AppArtifactRef reference) => AppOutcome<AppArtifactContent>.No(NotBuilt, Why);
    public AppCaptureConsent? Capture => null;
    public AppOutcome<string> AllowCapture(AppActor by, bool allowed = true) => AppOutcome<string>.No(NotBuilt, Why);
    public AppOutcome<AppArtifact> Delete(AppActor by, AppArtifactRef reference) => AppOutcome<AppArtifact>.No(NotBuilt, Why);
    public AppOutcome<AppCleaned> Recover() => AppOutcome<AppCleaned>.No(NotBuilt, Why);
}
