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
    /// <summary>The folder of what is kept is there, and its list is not: a list is written when the folder is made, so one that is gone was taken away. Nothing is taken to be "nothing kept".</summary>
    public const string IndexMissing = "index_missing";
    /// <summary>The list is an earlier one than the caller's journal says there is (<see cref="AppArtifacts.Expect"/>), or another of the same count: it was put back, or the folder was.</summary>
    public const string RolledBack = "rolled_back";
    /// <summary>Something this store did not put there stands among what is kept under the id that was made for what was staged. What was staged was removed: stage it again, under a new id.</summary>
    public const string IdTaken = "id_taken";
    /// <summary>A trace is kept beside its go's evidence record: the go has none.</summary>
    public const string NoEvidence = "no_evidence";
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
    /// <summary>The most one thing of each kind may be, in bytes. Evidence: what a record's file may be (<see cref="AppEvidence.MaxFileBytes"/>). A trace: what is handed over; see <see cref="TraceKeptTimes"/> for what is kept of it.</summary>
    public const int MaxEvidenceBytes = AppEvidence.MaxFileBytes, MaxTraceBytes = 1024 * 1024, MaxConsoleBytes = 256 * 1024, MaxScreenshotBytes = 2 * 1024 * 1024, MaxCrashBytes = 64 * 1024;
    /// <summary>The most that is looked at of anything handed over: a text longer than its kind keeps is kept cut, from at most this.</summary>
    public const int MaxOffered = 16 * 1024 * 1024;
    /// <summary>How many times what a text's kind keeps is looked through of a text that is longer: what is beyond is not looked at, and the text is kept as cut.</summary>
    public const int LookedTimes = 4;
    /// <summary>
    /// How many times what a trace may be when it is handed over, it may be as it is kept: the pass can make a text
    /// longer (a short value gives way to a mark, a line to the line that says it was left out), and a trace is a
    /// record, never cut. So a trace that was no larger than may be handed over is not refused for what the pass
    /// added to it, short of this.
    /// </summary>
    public const int TraceKeptTimes = 8;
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
    /// <summary>The most the file that says which run a folder is of may be, in bytes: a larger one is not read.</summary>
    public const int MaxOfBytes = 4096;
    /// <summary>The most things an evidence record is remembered to have said did not hold, and the longest a name of one may be (as the judge listens: <see cref="AppObservation"/>).</summary>
    public const int MaxSaid = 200, MaxSaidName = 400;
    /// <summary>How many times keeping is tried again under a new id where the id made was taken by something else.</summary>
    public const int IdTries = 3;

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
/// taker said it was cut already, and for one longer than is looked through: then <see cref="OfferedBytes"/> says how
/// long what was handed over was.
/// </param>
/// <param name="WholeBytes">For a text cut here that was looked through whole: how many bytes all of it was after the pass, measured as <paramref name="Bytes"/> is. Null where that is not known (it was cut before it came, or was longer than is looked through).</param>
/// <param name="WholeDigest">For a text cut here: the digest of all of it as it was after the pass, of which what is kept is the beginning. Null where it was cut before it came, and where it was longer than is looked through (<see cref="AppArtifactLimits.LookedTimes"/>).</param>
internal sealed record AppArtifact(string Id, string Kind, string MediaType, long Bytes, string Digest, string Redaction, DateTime Created, DateTime? Expires, string Invocation, string Scenario,
    bool Required, bool Complete, long? WholeBytes, string? WholeDigest, AppArtifactLabels Labels, AppArtifactGone? Gone = null)
{
    /// <summary>For what is not complete: how many bytes were handed over, before the pass; or how many its taker said there were in all, where it came cut.</summary>
    public long? OfferedBytes { get; init; }

    /// <summary>
    /// For an evidence record: what it said did not hold, written down when it was kept, one name ("step/assertion")
    /// to a line; empty for a record in which everything held as expected and the go was whole. Each thing whose
    /// outcome is not "held" or that was not seen as expected is named, and <see cref="AppObservation.SomethingFailed"/>
    /// stands for a go that was not complete, was not put away, or lacks something its scenario expects. It is what
    /// is handed to the judge in the record's place when the record is lost or altered
    /// (<see cref="AppArtifacts.Observation"/>), so that losing a record never makes a go read better than the record
    /// did. Null for anything else.
    /// </summary>
    public string? Said { get; init; }

    /// <summary><see cref="Said"/> as a list; null where nothing is said.</summary>
    public IReadOnlyList<string>? SaidNames => string.IsNullOrEmpty(Said) ? null : Said.Split('\n');

    /// <summary>
    /// Only on what a call that may write the list answers (<see cref="AppArtifacts.Finalize"/>,
    /// <see cref="AppArtifacts.Keep"/>, <see cref="AppArtifacts.Delete"/>): the list as that very call left it, or
    /// found it where it had nothing to write, read under the store's lock. It is what the caller journals for that
    /// call, whatever another thread did with the same store meanwhile. Null on an entry that was read. It is no
    /// part of the entry: two entries that differ in nothing else are the same entry.
    /// </summary>
    public AppAnchor? Anchor { get; init; }

    public bool Equals(AppArtifact? other) => other is not null && (this with { Anchor = null }).Same(other with { Anchor = null });

    public override int GetHashCode() => HashCode.Combine(Id, Digest, Gone);

    /// <summary>Whether every member is the same, the anchor with them.</summary>
    private bool Same(AppArtifact o) => (Id, Kind, MediaType, Bytes, Digest, Redaction, Created, Expires, Invocation, Scenario, Required, Complete, WholeBytes, WholeDigest, Labels, Gone, OfferedBytes, Said, Anchor)
        == (o.Id, o.Kind, o.MediaType, o.Bytes, o.Digest, o.Redaction, o.Created, o.Expires, o.Invocation, o.Scenario, o.Required, o.Complete, o.WholeBytes, o.WholeDigest, o.Labels, o.Gone, o.OfferedBytes, o.Said, o.Anchor);
}

/// <summary>
/// Which list of what is kept the caller last knew: how many times it had been written, and what it came to. The
/// caller keeps it in its own journal after every write (<see cref="AppArtifacts.Anchor"/>) and gives it back when it
/// opens the store again (<see cref="AppArtifacts.Expect"/>): a list that is an earlier one, or another of the same
/// count, is then not gone by.
/// </summary>
/// <param name="Generation">How many times the list had been written: 0 for the empty list the folder is made with.</param>
/// <param name="Digest">"sha256:" and the SHA-256 of the list's file.</param>
internal sealed record AppAnchor(long Generation, string Digest);

/// <summary>What there is to hand to the judge for one go.</summary>
internal static class AppDeliveredState
{
    /// <summary>Nothing was ever kept for the go, and the list that says so can be gone by: there is no delivery, and nothing is handed to the judge for it.</summary>
    public const string None = "none";
    /// <summary>The go's evidence, read from the record as it was kept.</summary>
    public const string Evidence = "evidence";
    /// <summary>Something was kept, or may have been, and can't be gone by: a delivery that can't be read, with what the record said did not hold where that is known.</summary>
    public const string Unreadable = "unreadable";
}

/// <summary>What <see cref="AppArtifacts.Observation"/> answers: one of three things, and never a guess between them.</summary>
/// <param name="State">An <see cref="AppDeliveredState"/>.</param>
/// <param name="Observation">What is handed to the judge; null for <see cref="AppDeliveredState.None"/>, where nothing is.</param>
internal sealed record AppDelivered(string State, AppObservation? Observation);

/// <summary>
/// What this run's store keeps under an id a record names (<see cref="AppEvidenceRecord.Resolve"/>): the store's own
/// entry, which is what is gone by, and in what the record's claim differs from it.
/// </summary>
/// <param name="Kept">The store's entry, as it is found now.</param>
/// <param name="Differs">The names of what the record says otherwise than the store ("kind", "redaction", "bytes", "invocation", "scenario", "required"); empty where it says the same.</param>
internal sealed record AppResolved(AppArtifactState Kept, IReadOnlyList<string> Differs)
{
    /// <summary>Whether the record's claim is the store's entry in everything.</summary>
    public bool Agrees => Differs.Count == 0;
}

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
    /// <summary>No evidence record was ever kept for the go, by a list that can be gone by: there is nothing for a proof to rest on.</summary>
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

    /// <summary>For a proof that is invalid: what the go's evidence record said did not hold when it was kept (<see cref="AppArtifact.Said"/>), and <see cref="AppObservation.SomethingFailed"/> where the list can't be gone by, so that what it said is not known. Null where nothing is said.</summary>
    public IReadOnlyList<string>? Said { get; init; }
}

/// <summary>That the person allowed pictures to be taken for a run, where and when.</summary>
internal sealed record AppCaptureConsent(string Surface, DateTime At);

/// <summary>What clearing away came to (<see cref="AppArtifacts.Recover"/>).</summary>
/// <param name="Staged">Things staged and never kept, past their time: removed.</param>
/// <param name="Unreferenced">Files among what is kept that the list does not name, or names as removed: removed.</param>
/// <param name="Temporary">Lists written and never put in place: removed.</param>
/// <param name="Expired">Optional things whose time was up: removed, their entries kept.</param>
/// <param name="Skipped">What was found and left as it is: not the store's by its name, a folder, or more than is looked at in one go.</param>
internal sealed record AppCleaned(int Staged, int Unreferenced, int Temporary, int Expired, int Skipped)
{
    /// <summary>The list as this clearing away left it, or found it where it wrote none, read under the store's lock: what the caller journals for this call. Null where there is no folder, so no list.</summary>
    public AppAnchor? Anchor { get; init; }
}

/// <summary>
/// What is kept of one run's goes at its scenarios: each go's evidence record and trace, and beside them what is
/// optional (a part of what was printed, a picture, what was said of a crash). In the run's own folder in
/// LlamaTree's data folder, beside the run's text logs (<see cref="EngineeringStore.WriteArtifact"/>), which are
/// another thing and are left exactly as they are.
/// </summary>
/// <remarks>
/// <para>Layout, under the run's folder: <c>app-artifacts/of.json</c> says which run the folder is of;
/// <c>app-artifacts/index.json</c> is the list of what is kept; <c>app-artifacts/kept/ID.dat</c> holds one thing's
/// bytes; <c>app-artifacts/_staging/ID.SECONDS.part</c> holds one that was written and is not kept yet, with the
/// second it was staged at in its name. Every file has the same ending whatever is in it, and none a system opens
/// anything with. The folder is made with both its word and an empty list in it, in one step: so a folder that is
/// there and has no list is one whose list was taken away, and is never read as "nothing kept"
/// (<see cref="AppArtifactRefused.IndexMissing"/>).</para>
/// <para>How something comes to be kept. <see cref="Stage"/> looks at it (see below), writes it under an id of
/// the host's making into the staging folder, and gives back what it would be kept as. <see cref="Finalize"/>,
/// under the store's lock, reads the staged file again, holds it to the length and digest it was staged with,
/// checks what the go and the run already have, moves the file among what is kept, and only then writes the list
/// with it in it; the list is written whole under another name and then put in place. A stop at any point leaves
/// nothing that the list names and that is not there: at worst a file the list does not name, which
/// <see cref="Recover"/> removes.</para>
/// <para>What is looked at. The kind is one of five (<see cref="AppArtifactKind"/>). The contents are held to it
/// by what they are, never by what they are called (<see cref="AppArtifactSniff"/>): evidence is the evidence
/// record of this very go of this run, read strictly (<see cref="AppEvidence.Read"/>); a trace is one JSON
/// object, of a go whose evidence is kept and of that evidence's scenario; a text is UTF-8 with no NUL; a picture
/// is a PNG from end to end, with no chunk that holds a text. An archive, a program, a script and markup are
/// refused whatever they are said to be.</para>
/// <para>What is taken out. Evidence is kept raw: a judgment compares from the values themselves. It is read only
/// for the judge (<see cref="Observation"/>) and for the person looking at this computer (<see cref="Read"/>), and
/// is never given out (<see cref="Export"/> refuses it). A text and a trace go through the pass before they are
/// written (<see cref="AppArtifactText"/>), so what was taken out is not on the disk at all; all three are then
/// written with every character that would act in a terminal or hide in a viewer spelled out
/// (<see cref="AppArtifactText.Neutral"/>; their state is still "redacted"; in a trace, which is JSON, that is the
/// same character written by its number). A trace may be <see cref="AppArtifactLimits.MaxTraceBytes"/> bytes when
/// it is handed over, and is not refused for what the pass added (<see cref="AppArtifactLimits.TraceKeptTimes"/>). A picture can't be
/// looked through: it is kept only where whoever took it says masking was on, and the person allowed pictures for
/// the run (<see cref="AllowCapture"/>); otherwise none is kept. Titles, addresses and names that come with
/// anything are kept as display text only (<see cref="AppArtifactLabels"/>).</para>
/// <para>What is never replaced. Once kept, an artifact's entry and bytes do not change: nothing here writes over
/// either. The same contents offered again for the same go and kind answer with the entry there is (also where it
/// says they were removed); other contents for a record the go already has are refused
/// (<see cref="AppArtifactRefused.AlreadyKept"/>); other optional contents are another artifact with another id.
/// Every read holds what is there to the length it was kept with before reading it, and works the digest out
/// again.</para>
/// <para>What a lost record leaves. When an evidence record is kept, what it said did not hold is written into
/// its entry of the list (<see cref="AppArtifact.Said"/>). Where the record is later lost or altered, that is
/// what the judge is handed in its place (<see cref="Observation"/>), as a delivery that can't be read and that
/// said so: a later go that passes then does not settle the scenario, as it would not have with the record. Where
/// the list itself can't be gone by, what any record said is not known, and every go asked about is handed on as
/// one that said something failed. So a record that was kept and no longer stands never makes a judgment better
/// than the record did, as far as the list is the host's (see below).</para>
/// <para>Whose it is. The store is told which run it is of when it is made, and the folder says so itself
/// (<c>of.json</c>, there from the moment the folder is): a store of another run reads and changes nothing in it.
/// Every read names the run and the id (<see cref="AppArtifactRef"/>), and an id is 32 hexadecimal digits and
/// nothing else: no path, address or name is ever looked for, so a record brought in from elsewhere can name
/// nothing but what this run's own list holds.</para>
/// <para>How far "cannot be replaced" holds, said plainly. Everything here is kept under the account everything
/// else runs as. Three things hold the list to the host, each as far as it goes:</para>
/// <list type="bullet">
/// <item>With a key (the host's own, <see cref="AppSessionStore.Key"/>), the list carries a check value only the
/// key makes: a process that does not have the key can remove or damage files, which reads as invalid, and can't
/// make the list say something else. The product never makes a store without one. Without a key the list is held
/// to nothing: whoever can write the folder can replace a record, its digest and what it said together.</item>
/// <item>A list that was taken away is invalid, with or without a key, since the folder is never without one.
/// A folder taken away whole reads as nothing kept, unless the caller says what it expects (next).</item>
/// <item>The list counts how many times it was written (its generation). A caller that keeps, in its own journal,
/// the count and the digest of the list after every write (<see cref="Anchor"/>) and gives them back when it
/// opens the store (<see cref="Expect"/>) is told when the list is an earlier one, or another of the same count,
/// or gone with its folder (<see cref="AppArtifactRefused.RolledBack"/>): a list or a folder put back to an
/// earlier state that was itself sealed is seen in no other way. Without that, putting back an earlier sealed
/// list (from before a go's record, before its trace, from when pictures were still allowed) is not seen, and
/// the caller must journal the anchor. A list that is later than the one expected is one this LlamaTree wrote
/// after the caller last wrote its journal (a stop between the two): it is gone by, and is what is expected from
/// then on. Within one store that is so for every list it has read or written, asked or not.</item>
/// </list>
/// <para>A process of the same account that goes looking for the key and reads it can write a list the host would
/// take for its own, and one that can write the caller's journal can move the anchor: only running the work as
/// another account closes that, and nothing here does. What a run decided is in the run's own record, which this
/// store never writes.</para>
/// <para>Time. What is optional is kept until a time by the store's clock. Where that clock is set forward and
/// <see cref="Recover"/> runs, what then seems past its time is removed for good, and setting the clock back
/// does not bring it back; a clock set back makes what had expired, and was not yet removed, readable again. The
/// store has no other clock to hold this one to: whoever calls <see cref="Recover"/> answers for the clock.</para>
/// <para>Who the person is. <see cref="AllowCapture"/>, <see cref="Delete"/> and <see cref="Export"/> ask for an
/// <see cref="AppActor"/> that says it is the person (<see cref="AppActor.ByPerson"/>), and any code can make one:
/// nothing here can tell a click from a call. That the person did it is the duty of the window and of the
/// coordinator: they call these only from the handler of a control of the person's, and record the act in the
/// journal there (the journal's own proof of a person's act, <c>JournalPerson.AtControls</c>, is taken by the
/// journal alone, once, for an act the journal knows; it has none for these acts today, so it can't be asked for
/// here).</para>
/// <para>What a call answers. No call throws for anything on the disk, for a handle something else holds, or for
/// anything else but being cancelled. Each condition has one answer: a file or folder that something else holds
/// is busy (<see cref="AppRefused.Busy"/>), from every call, and is no answer about what is kept: ask again.
/// Every other answer without a value says what is kept can't be gone by as asked, with the code that says why,
/// and is to be treated as invalid, never as "nothing kept" and never as "try again": a folder or file that is a
/// link (<see cref="AppArtifactRefused.Linked"/>), a list or a word that is damaged
/// (<see cref="AppRefused.Unreadable"/>), not the host's (<see cref="AppArtifactRefused.IndexAltered"/>), gone
/// (<see cref="AppArtifactRefused.IndexMissing"/>) or put back (<see cref="AppArtifactRefused.RolledBack"/>), a
/// folder or a reference of another run (<see cref="AppArtifactRefused.NotThisRuns"/>). <see cref="Proof"/> and
/// <see cref="Observation"/> answer those as a proof that is invalid and a delivery that can't be read. On
/// Windows the folders are this account's alone by a list of their own; on macOS and Linux by their mode (0700,
/// files 0600), which is written from the documentation and was not run where this was written.</para>
/// </remarks>
/// <param name="runFolder">The run's own folder, as <see cref="EngineeringStore"/> keeps it (<see cref="Of"/>).</param>
/// <param name="run">The run's id.</param>
/// <param name="checkouts">The folders the work is done in: the store refuses to be inside one.</param>
/// <param name="key">The host's key; null for a list held to nothing (see the remarks), which the product never uses.</param>
internal sealed partial class AppArtifacts(string runFolder, string run, IEnumerable<string>? checkouts = null, TimeProvider? time = null, JournalFiles? files = null, byte[]? key = null,
    AppArtifactLimits? limits = null, MachineDetails? machine = null)
{
    /// <summary>The store of the run <paramref name="runId"/>, in that run's folder as <paramref name="store"/> keeps it.</summary>
    public static AppArtifacts Of(EngineeringStore store, string runId, IEnumerable<string> checkouts, byte[]? key = null, TimeProvider? time = null) =>
        new(AppScenarioStore.FolderOf(store, runId), runId, checkouts, time, key: key);

    public const string FolderName = "app-artifacts", IndexFile = "index.json", OfFile = "of.json", KeptFolder = "kept", StagingFolder = "_staging";
    public const int Schema = 1;
    /// <summary>How a kept file's name ends, and a staged one's: the same whatever is in it.</summary>
    public const string KeptEnding = ".dat", StagedEnding = ".part";
    /// <summary>The most the list of what is kept may be, in bytes: a larger one is not read.</summary>
    public const int MaxIndexBytes = 32 * 1024 * 1024;
    private const string LockFile = ".lock", Sealed = "appArtifactIndex";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly JournalFiles _files = files ?? new JournalFiles();
    private readonly List<string> _checkouts = [.. checkouts ?? []];
    private readonly AppArtifactLimits _limits = limits ?? AppArtifactLimits.Default;
    private readonly object _gate = new();
    private AppAnchor? _anchor;

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    /// <summary>Whether <paramref name="text"/> is an id as the store makes them: 32 hexadecimal digits in small letters, and nothing else.</summary>
    public static bool IsId(string? text) => text is { Length: 32 } && IdPattern().IsMatch(text);

    /// <summary>The run this store is of.</summary>
    public string Run => run ?? "";

    /// <summary>
    /// The latest list this store has read or written, by any thread: for reading where things stand. It is NOT
    /// what a caller journals after a write, since another thread of the same store may have written since: each
    /// call that may write the list (<see cref="Finalize"/>, <see cref="Keep"/>, <see cref="AllowCapture"/>,
    /// <see cref="Delete"/>, <see cref="Recover"/>) gives the list as that call left it in its own answer
    /// (<see cref="AppArtifact.Anchor"/>, <see cref="AppCleaned.Anchor"/>, the value of <see cref="AllowCapture"/>),
    /// and that is what is journalled and given to <see cref="Expect"/> when the store is opened again.
    /// <see cref="Stage"/> writes no list. Null until a list was read or written.
    /// </summary>
    public AppAnchor? Anchor
    {
        get { lock (_gate) return _anchor; }
    }

    /// <summary>
    /// Says which list the caller's journal knows: from here on a list that is an earlier one, or another of the
    /// same count, or that is gone with its folder, is not gone by (<see cref="AppArtifactRefused.RolledBack"/>).
    /// See the remarks of the class for what is and is not seen without it. It gives this store back.
    /// </summary>
    public AppArtifacts Expect(AppAnchor anchor)
    {
        lock (_gate)
            if (anchor != null && (_anchor == null || anchor.Generation >= _anchor.Generation)) _anchor = anchor;
        return this;
    }

    private string Root => Path.Combine(runFolder, FolderName);
    private string IndexPath => Path.Combine(Root, IndexFile);
    private string Kept => Path.Combine(Root, KeptFolder);
    private string Staging => Path.Combine(Root, StagingFolder);
    private string KeptPath(string id) => Path.Combine(Kept, id + KeptEnding);
    private string StagedPath(AppStaged staged) => Path.Combine(Staging, StagedName(staged));

    /// <summary>The name something staged has in the staging folder: its id, the second it was staged at (counted from 1970, by the store's clock), and the ending.</summary>
    public static string StagedName(AppStaged staged) => StagedName(staged.Id, staged.At);

    private static string StagedName(string id, DateTime at) => id + "." + N((long)(at - DateTime.UnixEpoch).TotalSeconds) + StagedEnding;

    /// <summary>The id and the time a name in the staging folder says, where it is a name the store gives.</summary>
    private static (string Id, DateTime At)? StagedAs(string name)
    {
        if (!name.EndsWith(StagedEnding, StringComparison.Ordinal) || name.Length < 32 + 2 + StagedEnding.Length || name[32] != '.') return null;
        var id = name[..32];
        var digits = name.AsSpan(33, name.Length - 33 - StagedEnding.Length);
        if (!IsId(id) || digits.Length is 0 or > 11 || digits.ContainsAnyExceptInRange('0', '9')) return null;
        return (id, DateTime.UnixEpoch.AddSeconds(long.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture)));
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    private static AppOutcome<T> No<T>(string code, string why) where T : class => AppOutcome<T>.No(code, why);

    private static string Sha(ReadOnlySpan<byte> bytes) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static string N(long n) => n.ToString(CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- the folder

    /// <summary>Nothing makes a call throw but being cancelled: see the class.</summary>
    /// <param name="unforeseen">For a call that answers "this can't be gone by" as a value: what it answers where something was thrown that is neither a held file nor being cancelled.</param>
    private static AppOutcome<T> Safely<T>(Func<AppOutcome<T>> call, Func<AppRefusal, AppOutcome<T>>? unforeseen = null) where T : class
    {
        try { return call(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return No<T>(AppRefused.Busy, $"A file or folder of what is kept of this run's application tests could not be read, moved or written: something else has it open, or it is not this account's to change ({AppText.Shown(ex.Message, 300)}). Nothing that was kept was changed: try again.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var why = new AppRefusal(AppRefused.Unreadable, $"Something kept of this run's application tests is not of the kind that was kept there, or could not be worked with ({AppText.Shown(ex.GetType().Name + ": " + ex.Message, 300)}). Nothing that was kept was changed, and nothing of it is gone by.");
            return unforeseen != null ? unforeseen(why) : AppOutcome<T>.No(why);
        }
    }

    /// <summary>Whether what is at <paramref name="path"/> is a link to somewhere else (a symbolic link, a junction, any reparse point).</summary>
    private static bool LinkedFolder(string path) => new DirectoryInfo(path) is { Exists: true } it && (it.Attributes.HasFlag(FileAttributes.ReparsePoint) || it.LinkTarget != null);

    /// <summary>Whether the file at <paramref name="path"/> is a link, or has another name somewhere else (a hard link): then whoever may use that place has the file too.</summary>
    private static bool LinkedFile(string path) =>
        new FileInfo(path) is { Exists: true } it && (it.Attributes.HasFlag(FileAttributes.ReparsePoint) || it.LinkTarget != null || AppSessionNative.Names(path) is > 1);

    /// <summary>How long the file at <paramref name="path"/> is, asked before any of it is read; -1 where it is not there.</summary>
    private static long LengthOf(string path) => new FileInfo(path) is { Exists: true } it ? it.Length : -1;

    /// <summary>
    /// What the folder's word says under <paramref name="member"/>: 1 with the text; 0 where the word is there and
    /// can't be gone by (a link, larger than a word is, no JSON, without that member); -1 where there is none. A
    /// word that something else holds is neither: that is thrown on as it is, and answered as busy.
    /// </summary>
    private (int State, string? Text) Said(string path, string member)
    {
        if (!File.Exists(path)) return (-1, null);
        if (LinkedFile(path) || LengthOf(path) > AppArtifactLimits.MaxOfBytes) return (0, null);
        if (_files.Read(path) is not { } bytes) return (-1, null);
        try
        {
            using var read = JsonDocument.Parse(bytes);
            return read.RootElement.ValueKind == JsonValueKind.Object && read.RootElement.TryGetProperty(member, out var said) && said.ValueKind == JsonValueKind.String ? (1, said.GetString()) : (0, null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or NotSupportedException) { return (0, null); }
    }

    /// <summary>Why nothing is read from or written to this store at all; null when it is where it may be, is no link, and says it is this run's (or is not there yet).</summary>
    private AppRefusal? Unusable()
    {
        if (!AppActor.Told(run) || !FactRules.Id(run)) return new AppRefusal(AppRefused.NotAllowed, "This store was not told which run it is of. A store is of one run, said when it is made, and does nothing without one.");
        if (string.IsNullOrWhiteSpace(runFolder)) return new AppRefusal(FactProblem.Invalid, "This store was not told where its run's folder is.");
        if (AppPlaces.Misplaced(Root, _checkouts, "What is kept of a run's application tests") is { } misplaced) return new AppRefusal(AppRefused.Misplaced, misplaced);
        foreach (var folder in new[] { runFolder, Root, Kept, Staging })
            if (LinkedFolder(folder))
                return new AppRefusal(AppArtifactRefused.Linked, $"The folder {Path.GetFileName(folder)} of what is kept of this run's application tests is a link to somewhere else. Nothing is read or written through one: look at who made it, and remove the link.");
        if (!Directory.Exists(Root)) return null;
        var of = Said(Path.Combine(Root, OfFile), "run");
        if (of.State == 1) return of.Text == run ? null : new AppRefusal(AppArtifactRefused.NotThisRuns, "The folder says what is kept in it is of another run. A store reads and changes nothing in a folder that is not its run's.");
        return new AppRefusal(of.State == 0 ? AppRefused.Unreadable : AppArtifactRefused.NotThisRuns,
            $"The folder of what is kept of this run's application tests {(of.State == 0 ? "says nothing that can be read of" : "does not say")} which run it is of ({OfFile}). Nothing is read or changed in it until a person has looked: what is in it can't be told to be this run's.");
    }

    /// <summary>Makes the folder with its word and an empty list in it, in one step, where there is none: it is all there under its name or not there.</summary>
    private void Found()
    {
        if (Directory.Exists(Root)) return;
        Directory.CreateDirectory(runFolder);
        var temp = Root + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            _files.MakeFolder(temp);
            _files.Write(Path.Combine(temp, OfFile), new UTF8Encoding(false).GetBytes(new JsonObject { ["schema"] = Schema, ["run"] = run }.ToJsonString()));
            var empty = Written(new Index());
            _files.Write(Path.Combine(temp, IndexFile), empty);
            Directory.Move(temp, Root);
            // The list this store made is the one it expects, until it reads or writes another.
            lock (_gate) _anchor ??= new AppAnchor(0, Sha(empty));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && Directory.Exists(Root)) { }   // another store made it first
        finally
        {
            if (Directory.Exists(temp)) Quietly(() => { File.Delete(Path.Combine(temp, OfFile)); File.Delete(Path.Combine(temp, IndexFile)); Directory.Delete(temp); });
        }
    }

    private static void Quietly(Action step)
    {
        try { step(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Under the store's lock, which another window or process holds for a short turn: that is waited for a moment, and then said.</summary>
    private AppOutcome<T> Under<T>(Func<AppOutcome<T>> change) where T : class
    {
        // Asked before anything is made, so that no folder is made where none may be; and again of what was made.
        if (Unusable() is { } refused) return AppOutcome<T>.No(refused);
        // A folder that is expected and is gone is not made again as an empty one.
        if (!Directory.Exists(Root) && Load().Refusal is { } gone) return AppOutcome<T>.No(gone);
        Found();
        if (Unusable() is { } unusable) return AppOutcome<T>.No(unusable);
        for (var go = 0; go < 40; go++)
        {
            if (_files.Lock(Path.Combine(Root, LockFile)) is { } held)
                using (held)
                    return change();
            Thread.Sleep(50);
        }
        return No<T>(AppRefused.Busy, "Another window or process is changing what is kept of this run's application tests. Nothing was changed: try again.");
    }

    // ---------------------------------------------------------------- the list

    private sealed class Index
    {
        /// <summary>The list as it was read, or as it was last written from this: null where there is no folder, so no list.</summary>
        public AppAnchor? Anchor;
        public long Generation;
        public AppCaptureConsent? Capture;
        public List<AppArtifact> Artifacts = [];
    }

    private static JsonObject Json(AppArtifact a) => new()
    {
        ["id"] = a.Id, ["kind"] = a.Kind, ["mediaType"] = a.MediaType, ["bytes"] = a.Bytes, ["digest"] = a.Digest, ["redaction"] = a.Redaction,
        ["created"] = FactRules.Time(a.Created), ["expires"] = a.Expires is { } expires ? FactRules.Time(expires) : null,
        ["invocation"] = a.Invocation, ["scenario"] = a.Scenario, ["required"] = a.Required, ["complete"] = a.Complete, ["wholeBytes"] = a.WholeBytes, ["wholeDigest"] = a.WholeDigest, ["offeredBytes"] = a.OfferedBytes,
        ["said"] = a.Said == null ? null : new JsonArray([.. (a.SaidNames ?? []).Select(name => (JsonNode)name)]),
        ["title"] = a.Labels.Title, ["url"] = a.Labels.Url, ["fileName"] = a.Labels.FileName, ["sample"] = a.Labels.Sample,
        ["gone"] = a.Gone is { } gone ? new JsonObject { ["at"] = FactRules.Time(gone.At), ["why"] = gone.Why } : null,
    };

    /// <summary>What an entry of the list has, and nothing else: an entry that says more (where a file is, say) is no entry.</summary>
    private static readonly HashSet<string> Members = new(StringComparer.Ordinal)
    {
        "id", "kind", "mediaType", "bytes", "digest", "redaction", "created", "expires", "invocation", "scenario", "required", "complete", "wholeBytes", "wholeDigest", "offeredBytes", "said", "title", "url", "fileName", "sample", "gone",
    };

    private static string? Text(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    private static long? Whole(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && long.TryParse(v.ToJsonString(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static bool? Flag(JsonNode? node) => node is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? v.GetValue<bool>() : null;

    private static DateTime? When(JsonNode? node) =>
        Text(node) is { } text && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at.ToUniversalTime() : null;

    /// <summary>One entry of the list as it is read back; null when it is not one, whole, with every word one of those there are.</summary>
    private static AppArtifact? Entry(JsonNode? node)
    {
        if (node is not JsonObject o || o.Any(m => !Members.Contains(m.Key))) return null;
        var (id, kind, digest, redaction) = (Text(o["id"]), Text(o["kind"]), Text(o["digest"]), Text(o["redaction"]));
        if (!IsId(id) || AppArtifactKind.MediaType(kind) is not { } media || Text(o["mediaType"]) != media || !Canonical.IsDigest(digest) || !AppRedaction.All.Contains(redaction)) return null;
        if (Whole(o["bytes"]) is not { } bytes || When(o["created"]) is not { } created || Flag(o["required"]) != AppArtifactKind.Required(kind) || Flag(o["complete"]) is not { } complete) return null;
        var (invocation, scenario) = (Text(o["invocation"]), Text(o["scenario"]));
        if (!FactRules.Id(invocation) || !FactRules.Name(scenario)) return null;
        var expires = o["expires"] == null ? (DateTime?)null : When(o["expires"]) ?? DateTime.MinValue;
        if (expires == DateTime.MinValue || AppArtifactKind.Required(kind) != (expires == null)) return null;
        AppArtifactGone? gone = null;
        if (o["gone"] != null)
        {
            if (AppArtifactKind.Required(kind) || o["gone"] is not JsonObject g || When(g["at"]) is not { } at || Text(g["why"]) is not { } why || why is not (AppPresence.Expired or AppPresence.Deleted)) return null;
            gone = new AppArtifactGone(at, why);
        }
        long? Size(string name) => o[name] == null ? null : Whole(o[name]) ?? -1;
        var (wholeBytes, offeredBytes, wholeDigest) = (Size("wholeBytes"), Size("offeredBytes"), Text(o["wholeDigest"]));
        if (wholeBytes == -1 || offeredBytes == -1 || wholeDigest != null && !Canonical.IsDigest(wholeDigest) || o["wholeDigest"] != null && wholeDigest == null) return null;
        // What is whole says nothing of having been cut; what is not says how much was handed over.
        if (complete ? wholeBytes != null || offeredBytes != null || wholeDigest != null : offeredBytes == null) return null;
        string? said = null;
        if (o["said"] != null)
        {
            if (kind != AppArtifactKind.Evidence || o["said"] is not JsonArray names || names.Count > AppArtifactLimits.MaxSaid + 1) return null;
            if (names.Any(n => Text(n) is not { Length: > 0 and <= AppArtifactLimits.MaxSaidName + 1 } name || name.Contains('\n'))) return null;
            said = string.Join('\n', names.Select(n => Text(n)));
        }
        else if (kind == AppArtifactKind.Evidence) return null;
        string? Label(string name) => o[name] == null ? null : Text(o[name]) is { Length: <= AppArtifactText.MaxLabel } label ? label : "";
        return new AppArtifact(id!, kind!, media, bytes, digest!, redaction!, created, expires, invocation!, scenario!, AppArtifactKind.Required(kind), complete, wholeBytes, wholeDigest,
            new AppArtifactLabels(Label("title"), Label("url"), Label("fileName"), Label("sample")), gone) { OfferedBytes = offeredBytes, Said = said };
    }

    private byte[] Written(Index index)
    {
        var o = new JsonObject
        {
            ["schema"] = Schema, ["run"] = run, ["generation"] = index.Generation,
            ["capture"] = index.Capture is { } capture ? new JsonObject { ["surface"] = capture.Surface, ["at"] = FactRules.Time(capture.At) } : null,
            ["artifacts"] = new JsonArray([.. index.Artifacts.Select(a => (JsonNode)Json(a))]),
        };
        if (key != null) o["check"] = AppSessionStore.Check(key, Sealed, o.ToJsonString());
        return new UTF8Encoding(false).GetBytes(o.ToJsonString());
    }

    /// <summary>
    /// The list of what is kept, or why it can't be gone by. Only where there is no folder at all is nothing kept,
    /// and only where the caller expects none (<see cref="Expect"/>); a folder without its list, a list that is
    /// larger than a list is, damaged, not the host's, of another run, or earlier than expected, is each refused
    /// with its own code. The length is asked before anything is read.
    /// </summary>
    private (Index? Index, AppRefusal? Refusal) Load()
    {
        static AppRefusal Unread(string what) => new(AppRefused.Unreadable, $"The list of what is kept of this run's application tests can't be read: {what} Nothing is gone by from it, and nothing in it was changed.");
        AppAnchor? expected;
        lock (_gate) expected = _anchor;
        if (!Directory.Exists(Root))
            return expected == null ? (new Index { Generation = -1 }, null)
                : (null, new AppRefusal(AppArtifactRefused.RolledBack, "The folder of what is kept of this run's application tests is gone, and the journal says it was there with a list in it. Nothing is taken to be \"nothing kept\": no go's proof stands, and nothing is kept until a person has looked."));
        if (!File.Exists(IndexPath))
            return (null, new AppRefusal(AppArtifactRefused.IndexMissing, "The folder of what is kept of this run's application tests has no list. The folder is made with one, so it was taken away: nothing is taken to be \"nothing kept\", no go's proof stands, and nothing is kept or cleared away until a person has looked."));
        if (LinkedFile(IndexPath)) return (null, new AppRefusal(AppArtifactRefused.Linked, "The list of what is kept of this run's application tests is a link, or has another name somewhere else. It is not read: look at who made it."));
        if (LengthOf(IndexPath) > MaxIndexBytes) return (null, Unread("it is larger than a list is."));
        if (_files.Read(IndexPath) is not { } bytes) return (null, new AppRefusal(AppArtifactRefused.IndexMissing, "The list of what is kept of this run's application tests was taken away while it was read. Nothing is taken to be \"nothing kept\"."));
        var index = new Index();
        try
        {
            if (JsonNode.Parse(bytes) is not JsonObject o) return (null, Unread("it is not one JSON object."));
            // (Asking for a member reads them all: a member that stands twice is found here, and is damage like any other.)
            var check = Text(o["check"]);
            o.Remove("check");
            if (key != null && (check == null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(AppSessionStore.Check(key, Sealed, o.ToJsonString())), Encoding.UTF8.GetBytes(check))))
                return (null, new AppRefusal(AppArtifactRefused.IndexAltered, "The list of what is kept of this run's application tests does not carry the check value this LlamaTree makes of it: it was changed by something else, or written under another key. Nothing it says is gone by, so no go's proof stands on it."));
            if (Whole(o["schema"]) is not { } schema || schema != Schema) return (null, Unread("it is of a version this LlamaTree does not read."));
            if (Text(o["run"]) != run) return (null, new AppRefusal(AppArtifactRefused.NotThisRuns, "The list of what is kept says it is of another run. Nothing is read from it."));
            if (Whole(o["generation"]) is not { } generation) return (null, Unread("it does not say how many times it was written."));
            index.Generation = generation;
            if (o["capture"] != null)
            {
                if (o["capture"] is not JsonObject c || Text(c["surface"]) is not { Length: > 0 and <= 200 } surface || When(c["at"]) is not { } at) return (null, Unread("what it says of pictures being allowed is not as that is kept."));
                index.Capture = new AppCaptureConsent(surface, at);
            }
            if (o["artifacts"] is not JsonArray artifacts) return (null, Unread("it holds no list."));
            foreach (var item in artifacts)
            {
                if (Entry(item) is not { } entry) return (null, Unread("an entry of it is not as entries are kept."));
                index.Artifacts.Add(entry);
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or FormatException or OverflowException) { return (null, Unread("it is not one JSON object, or a member stands in it twice.")); }
        if (FactRules.Twice(index.Artifacts, a => a.Id) != null) return (null, Unread("an id stands in it twice."));
        var found = index.Anchor = new AppAnchor(index.Generation, Sha(bytes));
        // Held to what was expected before the file was read: another thread of this store may have written a later list since, and this one is then no earlier list, only one that was read a moment ago.
        if (expected is { } known && (found.Generation < known.Generation || found.Generation == known.Generation && found.Digest != known.Digest))
            return (null, new AppRefusal(AppArtifactRefused.RolledBack, $"The list of what is kept of this run's application tests is not the one that was last written: it is an earlier one (written {N(found.Generation)} times, where {N(known.Generation)} is known), or another of the same count. It was put back, or the folder was. Nothing it says is gone by: no go's proof stands on it, and nothing is kept or cleared away until a person has looked."));
        lock (_gate)
            if (_anchor == null || found.Generation > _anchor.Generation) _anchor = found;
        return (index, null);
    }

    /// <summary>Writes the list whole under another name and then puts it in place: it is the list before or the list after, never part of one. It is then the list this store expects.</summary>
    private void Save(Index index)
    {
        var temp = Path.Combine(Root, "index." + Guid.NewGuid().ToString("N") + ".tmp");
        index.Generation++;
        try
        {
            var bytes = Written(index);
            _files.Write(temp, bytes);
            _files.Replace(temp, IndexPath, null);
            index.Anchor = new AppAnchor(index.Generation, Sha(bytes));
            lock (_gate)
                if (_anchor == null || index.Generation > _anchor.Generation) _anchor = index.Anchor;
        }
        catch
        {
            index.Generation--;
            Quietly(() => File.Delete(temp));
            throw;
        }
    }

    // ---------------------------------------------------------------- keeping

    private static bool Live(AppArtifact a) => a.Gone == null;

    /// <summary>Why the go, or the run, has no room for one more thing of <paramref name="kind"/> of <paramref name="bytes"/> bytes; null when it has.</summary>
    private AppRefusal? Quota(Index index, string kind, string invocation, long bytes)
    {
        var each = _limits.Of(kind).Each;
        var mine = index.Artifacts.Where(a => a.Invocation == invocation).ToList();
        // (Of what is optional, what was removed is no longer one of its kind; it still counts as a thing of the go and of the run, since its entry is kept.)
        if (mine.Count(a => a.Kind == kind && Live(a)) >= each)
            return new AppRefusal(AppArtifactKind.Required(kind) ? AppArtifactRefused.AlreadyKept : AppArtifactRefused.QuotaKind, AppArtifactKind.Required(kind)
                ? $"The go already has its {kind} record, with other contents. A record is never replaced: nothing was kept."
                : $"The go already has {N(each)} of the kind \"{kind}\", which is as many as a go may. Nothing was kept.");
        if (AppArtifactKind.Required(kind))
        {
            var records = index.Artifacts.Where(a => a.Required).ToList();
            return records.Count >= _limits.RequiredCount || records.Sum(a => a.Bytes) + bytes > _limits.RequiredBytes
                ? new AppRefusal(AppArtifactRefused.QuotaRun, $"The run already keeps as many records, or as much in them, as a run may ({N(_limits.RequiredCount)} records, {N(_limits.RequiredBytes)} bytes). Nothing was kept: no go more can be shown for this run.")
                : null;
        }
        var optional = mine.Where(a => !a.Required).ToList();
        if (optional.Count >= _limits.GoOptionalCount || optional.Where(Live).Sum(a => a.Bytes) + bytes > _limits.GoOptionalBytes)
            return new AppRefusal(AppArtifactRefused.QuotaInvocation, $"The go already has as much beside its records as a go may ({N(_limits.GoOptionalCount)} things, {N(_limits.GoOptionalBytes)} bytes). Nothing was kept; its records are not counted with these, and are kept all the same.");
        var all = index.Artifacts.Where(a => !a.Required).ToList();
        return all.Count >= _limits.OptionalCount || all.Where(Live).Sum(a => a.Bytes) + bytes > _limits.OptionalBytes
            ? new AppRefusal(AppArtifactRefused.QuotaRun, $"The run already has as much beside its records as a run may ({N(_limits.OptionalCount)} things, {N(_limits.OptionalBytes)} bytes). Nothing was kept; records are not counted with these, and are kept all the same.")
            : null;
    }

    /// <summary>The entry the go already has for these very contents, where it has one: the one that is there, or else the one that says they were removed.</summary>
    private static AppArtifact? Same(Index index, AppArtifact draft) =>
        index.Artifacts.Where(a => a.Invocation == draft.Invocation && a.Scenario == draft.Scenario && a.Kind == draft.Kind && a.Digest == draft.Digest).OrderBy(a => Live(a) ? 0 : 1).FirstOrDefault();

    /// <summary>Why a trace is not kept for the go: it has no evidence record, or that record is of another scenario. Null where it may be.</summary>
    private static AppRefusal? Beside(Index index, string invocation, string scenario) =>
        index.Artifacts.FirstOrDefault(a => a.Kind == AppArtifactKind.Evidence && a.Invocation == invocation) is not { } evidence
            ? new AppRefusal(AppArtifactRefused.NoEvidence, "A trace is kept beside its go's evidence record, and no evidence record is kept for that go. Keep the evidence first. Nothing was kept.")
            : evidence.Scenario != scenario ? new AppRefusal(AppArtifactRefused.NotAsDeclared, "The trace is said to be of another scenario than the go's evidence record is of. Nothing was kept.") : null;

    /// <summary>What an evidence record says did not hold, as it is written into its entry (<see cref="AppArtifact.Said"/>).</summary>
    /// <remarks>A name is written into the list, which is not kept raw: one the pass would change (a name that reads as a secret, or holds one) is not written, and stands as "something".</remarks>
    private string SaidBy(AppEvidence evidence, AppSpec? spec, IReadOnlyCollection<string> secrets)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var something = evidence.Problem != null || evidence.Completion != AppCompletion.Complete || evidence.Cleanup != AppCleanup.Complete || evidence.Assertions.Count == 0;
        foreach (var a in evidence.Assertions)
        {
            if (a.Outcome == AssertionOutcome.Held && a.Actual == a.Expected && a.Cut == null && !a.Absent) continue;
            var name = a.Step + "/" + a.Id;
            if (name.Length > AppArtifactLimits.MaxSaidName || names.Count >= AppArtifactLimits.MaxSaid || name.Contains('\n') || AppArtifactText.Label(name, AppArtifactLimits.MaxSaidName, secrets, machine) != name) something = true;
            else names.Add(name);
        }
        // Where the scenario is at hand: what it expects and the record does not hold at all.
        if (spec != null && spec.Id == evidence.Scenario && AppActions.Expected(spec).Any(x => !evidence.Assertions.Any(a => a.Step == x.Step && a.Id == x.Id))) something = true;
        if (something) names.Add(AppObservation.SomethingFailed);
        return string.Join('\n', names);
    }

    /// <summary>
    /// Looks at what is handed over and writes it into the staging folder under an id of the host's making. Nothing
    /// is kept yet, and nothing names it: <see cref="Finalize"/> keeps it. What is refused, and as what, is said in
    /// the remarks of the class; a text longer than its kind keeps is staged cut, and says so
    /// (<see cref="AppArtifact.Complete"/>), and nothing else is ever cut.
    /// </summary>
    public AppOutcome<AppStaged> Stage(AppArtifactOffer offer) => Safely(() =>
    {
        if (Unusable() is { } unusable) return AppOutcome<AppStaged>.No(unusable);
        if (offer == null || AppArtifactKind.MediaType(offer.Kind) is not { } media)
            return No<AppStaged>(AppArtifactRefused.UnknownKind, $"That is no kind of thing that is kept ({string.Join(", ", AppArtifactKind.All)}). Nothing was kept.");
        if (!FactRules.Id(offer.Invocation) || !FactRules.Name(offer.Scenario) || AppText.Hidden(offer.Invocation, exact: true) != null)
            return No<AppStaged>(AppArtifactRefused.Invalid, "What is kept is of one go at one scenario, each named as the host names them. Nothing was kept.");
        var (kind, bytes) = (offer.Kind, offer.Bytes);
        var most = _limits.Of(kind).Bytes;
        if (bytes == null || bytes.Length == 0) return No<AppStaged>(AppArtifactRefused.Empty, "There is nothing in it. Nothing was kept.");
        if (bytes.Length > _limits.Offered) return No<AppStaged>(AppArtifactRefused.TooLarge, $"It is {N(bytes.Length)} bytes, and no more than {N(_limits.Offered)} of anything is looked at. Nothing was kept.");
        if (AppArtifactSniff.Active(bytes) is { } active)
            return No<AppStaged>(AppArtifactRefused.ActiveContent, $"Its contents are {active}, whatever it is called. Nothing of that kind is kept, and nothing of it was opened.");
        if (offer.CutFrom != null && (AppArtifactKind.Required(kind) || kind == AppArtifactKind.Screenshot))
            return No<AppStaged>(AppArtifactRefused.NotAsDeclared, "It is said to be cut. A record that is cut is no record, and a picture that is cut is no picture: only a text beside a go's records is kept cut. Nothing was kept.");
        if (offer.CutFrom is { } from && from <= bytes.Length)
            return No<AppStaged>(AppArtifactRefused.Invalid, "It is said to be cut from something no longer than itself. Nothing was kept.");
        var (index, refusal) = Load();
        if (index == null) return AppOutcome<AppStaged>.No(refusal!);

        var (redaction, complete, wholeBytes, wholeDigest, offeredBytes, said) = (AppRedaction.Raw, true, (long?)null, (string?)null, (long?)null, (string?)null);
        var secrets = AppArtifactText.Secrets(offer.Spec);
        switch (kind)
        {
            case AppArtifactKind.Evidence:
            {
                if (bytes.Length > most) return No<AppStaged>(AppArtifactRefused.TooLarge, $"An evidence record is {N(most)} bytes at most, and this is {N(bytes.Length)}. A record is never kept cut: nothing was kept.");
                if (AppArtifactSniff.NotText(bytes, out var written) is { } why) return No<AppStaged>(AppArtifactRefused.NotAsDeclared, $"It is said to be an evidence record. {why} Nothing was kept.");
                var read = AppEvidence.Read(written);
                // Why it is not read may quote what was written: that goes through the pass like any text of a stranger's.
                if (read.Value is not { } evidence) return No<AppStaged>(AppArtifactRefused.NotAsDeclared, $"It is said to be an evidence record, and is not read as one: {AppArtifactText.Label(read.Why, 600, secrets, machine) ?? "it can't be read."} Nothing was kept.");
                if (evidence.RunId != run) return No<AppStaged>(AppArtifactRefused.NotThisRuns, "The evidence record says it is of another run. Nothing was kept.");
                if (evidence.InvocationId != offer.Invocation || evidence.Scenario != offer.Scenario)
                    return No<AppStaged>(AppArtifactRefused.NotAsDeclared, "The evidence record says it is of another go, or of another scenario, than the host started the driver for. Nothing was kept.");
                said = SaidBy(evidence, offer.Spec, secrets);
                break;
            }
            case AppArtifactKind.Trace:
            {
                if (AppArtifactSniff.NotText(bytes, out var written) is { } why) return No<AppStaged>(AppArtifactRefused.NotAsDeclared, $"It is said to be a trace. {why} Nothing was kept.");
                if (AppArtifactSniff.Object(written) is not { } trace) return No<AppStaged>(AppArtifactRefused.NotAsDeclared, "It is said to be a trace, and is not one JSON object. Nothing was kept.");
                if (bytes.Length > most) return No<AppStaged>(AppArtifactRefused.TooLarge, $"A trace is {N(most)} bytes at most, and this is {N(bytes.Length)}. A record is never kept cut: nothing was kept.");
                var places = 0;
                // Written with as little escaping as JSON needs, so that it is not longer for how it is written; and then what would act in a terminal is spelled out, which inside a JSON text is the same character written by its number.
                bytes = new UTF8Encoding(false).GetBytes(AppArtifactText.Neutral(AppArtifactText.Redact(trace, secrets, machine, ref places)!.ToJsonString(Plainly)));
                // What the pass added is not held against it, short of several times what may be handed over.
                if (bytes.Length > (long)most * AppArtifactLimits.TraceKeptTimes)
                    return No<AppStaged>(AppArtifactRefused.TooLarge, $"A trace is {N((long)most * AppArtifactLimits.TraceKeptTimes)} bytes at most as it is kept, after the pass, and this is {N(bytes.Length)}. A record is never kept cut: nothing was kept.");
                if (Beside(index, offer.Invocation, offer.Scenario) is { } alone) return AppOutcome<AppStaged>.No(alone);
                redaction = AppRedaction.Redacted;
                break;
            }
            case AppArtifactKind.Console or AppArtifactKind.Crash:
            {
                if (AppArtifactSniff.NotText(bytes, out var written) is { } why) return No<AppStaged>(AppArtifactRefused.NotAsDeclared, $"It is said to be a text. {why} Nothing was kept.");
                var offered = bytes.Length;
                // No more is looked through than a few times what is kept: the rest could never be kept, and is said not to be there.
                var looked = (long)most * AppArtifactLimits.LookedTimes;
                var beyond = written.Length > looked;
                if (beyond) written = written[..(int)(char.IsHighSurrogate(written[(int)looked - 1]) ? looked - 1 : looked)];
                // Through the pass, and then with what would act where it is printed written out.
                bytes = new UTF8Encoding(false).GetBytes(AppArtifactText.Neutral(AppArtifactText.Redact(written, secrets, machine).Text));
                if (bytes.Length == 0) return No<AppStaged>(AppArtifactRefused.Empty, "There is nothing in it. Nothing was kept.");
                // How long all of it is after the pass is known only where all of it went through, and it did not come cut already.
                var known = !beyond && offer.CutFrom == null;
                if (bytes.Length > most)
                {
                    // Cut between two characters, never inside one; and said to be cut, with how long all of it was after the pass and what it came to, where that is known.
                    var cut = most;
                    while (cut > 0 && (bytes[cut] & 0xC0) == 0x80) cut--;
                    (complete, wholeBytes, wholeDigest, offeredBytes) = (false, known ? bytes.Length : null, known ? Sha(bytes) : null, offer.CutFrom ?? offered);
                    bytes = bytes[..cut];
                }
                else if (!known) (complete, offeredBytes) = (false, offer.CutFrom ?? offered);
                redaction = AppRedaction.Redacted;
                break;
            }
            default:
            {
                if (!offer.MaskedAtCapture)
                    return No<AppStaged>(AppArtifactRefused.CaptureDisabled, "A picture is kept only where whoever took it says masking was on when it was taken: what a picture shows can't be looked through afterwards. Nothing was kept.");
                if (index.Capture == null)
                    return No<AppStaged>(AppArtifactRefused.CaptureDisabled, "No picture is kept for this run: the person has not allowed pictures to be taken for it. Nothing was kept.");
                if (bytes.Length > most) return No<AppStaged>(AppArtifactRefused.TooLarge, $"A picture is {N(most)} bytes at most, and this is {N(bytes.Length)}. A picture is never kept cut: nothing was kept.");
                if (AppArtifactSniff.NotPng(bytes) is { } why) return No<AppStaged>(AppArtifactRefused.NotAsDeclared, $"It is said to be a picture (PNG). {why} Nothing was kept.");
                redaction = AppRedaction.MaskedByCapture;
                break;
            }
        }
        string? Label(string? label) => AppArtifactText.Label(label, AppArtifactText.MaxLabel, secrets, machine);
        var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var draft = new AppArtifact(id, kind, media, bytes.Length, Sha(bytes), redaction, default, null, offer.Invocation, offer.Scenario, AppArtifactKind.Required(kind), complete, wholeBytes, wholeDigest,
            new AppArtifactLabels(Label(offer.Labels?.Title), Label(offer.Labels?.Url), Label(offer.Labels?.FileName), Label(offer.Labels?.Sample))) { OfferedBytes = offeredBytes, Said = said };
        // Asked here so that what has no room is not written at all; asked again, under the lock, when it is kept.
        if (Same(index, draft) == null && Quota(index, kind, offer.Invocation, bytes.Length) is { } full) return AppOutcome<AppStaged>.No(full);
        if (!Directory.Exists(Root)) Found();
        if (Unusable() is { } now) return AppOutcome<AppStaged>.No(now);
        _files.MakeFolder(Staging);
        var staged = new AppStaged(draft, Now);
        var path = StagedPath(staged);
        try { _files.Write(path, bytes); }
        catch
        {
            Quietly(() => File.Delete(path));
            throw;
        }
        return new AppOutcome<AppStaged>(staged);
    });

    /// <summary>
    /// Keeps what was staged: under the store's lock the staged file is held to the length it was staged with,
    /// read again and held to its digest, what the go and the run already have is asked, the file is moved among
    /// what is kept, and then the list is written with it in it. Once that is done it is never changed. The same
    /// contents the go already has for that kind answer with the entry there is (also one that says they were
    /// removed: look at <see cref="AppArtifact.Gone"/>), and nothing is kept twice; a second call for the same
    /// staging is refused (<see cref="AppArtifactRefused.AlreadyFinal"/>). Where something this store did not put
    /// there already stands under the id among what is kept, nothing is kept and what was staged is removed
    /// (<see cref="AppArtifactRefused.IdTaken"/>): it is staged again, under a new id (<see cref="Keep"/> does).
    /// </summary>
    public AppOutcome<AppArtifact> Finalize(AppStaged staged) => Safely(() =>
    {
        if (Unusable() is { } unusable) return AppOutcome<AppArtifact>.No(unusable);
        if (staged == null || !IsId(staged.Id)) return No<AppArtifact>(AppArtifactRefused.NotAnId, "That is nothing this store staged. Nothing was kept.");
        return Under(() =>
        {
            var (index, refusal) = Load();
            if (index == null) return AppOutcome<AppArtifact>.No(refusal!);
            if (index.Artifacts.Any(a => a.Id == staged.Id)) return No<AppArtifact>(AppArtifactRefused.AlreadyFinal, "What was staged under that id is kept already. Nothing is kept twice under one id, and what is kept is not replaced.");
            var path = StagedPath(staged);
            if (!File.Exists(path)) return No<AppArtifact>(AppArtifactRefused.NotStaged, "Nothing is staged under that id: it was cleared away, or never was. Nothing was kept: stage it again.");
            AppOutcome<AppArtifact> Dropped(string code, string why)
            {
                Quietly(() => File.Delete(path));
                return No<AppArtifact>(code, why);
            }
            if (LinkedFile(path)) return Dropped(AppArtifactRefused.Linked, "What is staged under that id is a link, or has another name somewhere else. It was not read and nothing was kept: the name was removed.");
            var draft = staged.Draft;
            // Its length first: what is not of the length that was staged is not read at all.
            if (LengthOf(path) != draft.Bytes || _files.Read(path) is not { } bytes || bytes.Length != draft.Bytes || Sha(bytes) != draft.Digest)
                return Dropped(AppArtifactRefused.Altered, "What is staged under that id is not what was staged: it was changed in between. Nothing was kept, and it was removed.");
            if (Same(index, draft) is { } same)
            {
                Quietly(() => File.Delete(path));
                return new AppOutcome<AppArtifact>(same with { Anchor = index.Anchor });
            }
            if (draft.Kind == AppArtifactKind.Trace && Beside(index, draft.Invocation, draft.Scenario) is { } alone) return Dropped(alone.Code, alone.Why);
            if (Quota(index, draft.Kind, draft.Invocation, draft.Bytes) is { } full) return Dropped(full.Code, full.Why);
            // A picture is kept only while pictures are allowed: asked again here, since that may have been taken back since it was staged.
            if (draft.Kind == AppArtifactKind.Screenshot && index.Capture == null)
                return Dropped(AppArtifactRefused.CaptureDisabled, "No picture is kept for this run: the person has not allowed pictures to be taken for it. Nothing was kept.");
            _files.MakeFolder(Kept);
            if (LinkedFolder(Kept)) return No<AppArtifact>(AppArtifactRefused.Linked, "The folder of what is kept is a link to somewhere else. Nothing was kept.");
            var (now, to) = (Now, KeptPath(draft.Id));
            // The list names nothing under this id, so what stands there is not this store's: it is neither read nor replaced.
            if (File.Exists(to) || Directory.Exists(to))
                return Dropped(AppArtifactRefused.IdTaken, "Something this store did not put there stands among what is kept under the id that was made for this. It was neither read nor replaced, nothing was kept, and what was staged was removed: stage it again, and it is given a new id.");
            var kept = draft with { Created = now, Expires = _limits.Lifetime(draft.Kind) is { } lifetime ? now + lifetime : null };
            File.Move(path, to, overwrite: false);
            try
            {
                index.Artifacts.Add(kept);
                Save(index);
            }
            catch
            {
                // The list does not name it: it is not kept, and is not left behind either.
                Quietly(() => File.Delete(to));
                throw;
            }
            return new AppOutcome<AppArtifact>(kept with { Anchor = index.Anchor });
        });
    });

    /// <summary><see cref="Stage"/> and then <see cref="Finalize"/>; and again under a new id, a few times (<see cref="AppArtifactLimits.IdTries"/>), where the id that was made was taken by something else.</summary>
    public AppOutcome<AppArtifact> Keep(AppArtifactOffer offer)
    {
        for (var go = 1; ; go++)
        {
            var staged = Stage(offer);
            if (staged.Value is not { } written) return No<AppArtifact>(staged.Code!, staged.Why!);
            var kept = Finalize(written);
            if (kept.Code != AppArtifactRefused.IdTaken || go >= AppArtifactLimits.IdTries) return kept;
        }
    }

    // ---------------------------------------------------------------- reading

    /// <summary>An artifact as it is found now, with its bytes where they are what was kept. What is there is held to the length it was kept with before any of it is read: a file of another length is not read.</summary>
    private (string Presence, string? Why, byte[]? Bytes) FoundAs(AppArtifact a)
    {
        if (a.Gone is { } gone)
            return (gone.Why, gone.Why == AppPresence.Expired ? $"It was kept until {FactRules.Time(gone.At)} and then removed: its time was up." : $"The person removed it at {FactRules.Time(gone.At)}.", null);
        if (a.Expires is { } expires && expires <= Now) return (AppPresence.Expired, $"Its time was up at {FactRules.Time(expires)}: it is no longer given, and is removed when what is kept is next cleared.", null);
        var path = KeptPath(a.Id);
        if (!File.Exists(path)) return (AppPresence.Missing, "The list names it, and it is not there.", null);
        if (LinkedFile(path)) return (AppPresence.Altered, "What is there under its id is a link, or has another name somewhere else: it is not read.", null);
        if (LengthOf(path) is var length && length != a.Bytes)
            return length < 0 ? (AppPresence.Missing, "The list names it, and it is not there.", null) : (AppPresence.Altered, "What is there under its id is not of the length it was kept with: it was changed after it was kept. It was not read.", null);
        if (_files.Read(path) is not { } bytes) return (AppPresence.Missing, "The list names it, and it is not there.", null);
        return bytes.Length == a.Bytes && Sha(bytes) == a.Digest ? (AppPresence.Present, null, bytes) : (AppPresence.Altered, "What is there under its id does not come to the digest it was kept with: it was changed after it was kept.", null);
    }

    private AppArtifactState State(AppArtifact a)
    {
        var (presence, why, _) = FoundAs(a);
        return new AppArtifactState(a, presence, why);
    }

    /// <summary>The entry <paramref name="reference"/> names, in this run's own list and nowhere else; or why there is none to give.</summary>
    private (AppArtifact? Artifact, AppRefusal? Refusal) Named(AppArtifactRef reference)
    {
        if (Unusable() is { } unusable) return (null, unusable);
        if (reference == null || reference.Run != run)
            return (null, new AppRefusal(AppArtifactRefused.NotThisRuns, "That reference is to something of another run. What is kept of a run is read for that run only: nothing was read."));
        if (!IsId(reference.Id))
            return (null, new AppRefusal(AppArtifactRefused.NotAnId, "That is no id of something kept: an id is 32 hexadecimal digits the host made. A path, an address or a name is never looked for, and nothing was read or opened."));
        var (index, refusal) = Load();
        if (index == null) return (null, refusal);
        if (index.Artifacts.FirstOrDefault(a => a.Id == reference.Id) is not { } artifact)
            return (null, new AppRefusal(AppArtifactRefused.NotThisRuns, "This run keeps nothing by that id. Nothing was read."));
        return reference.Digest != null && reference.Digest != artifact.Digest
            ? (null, new AppRefusal(AppArtifactRefused.Altered, "The reference names another digest than what this run keeps under that id. It is not the thing the reference is to: nothing was read."))
            : (artifact, null);
    }

    /// <summary>
    /// What <paramref name="reference"/> names, with its contents: for the host, and for the person looking at this
    /// computer. The run is named with every read and has to be this store's; the id has to be one of this run's
    /// own list; what is there has to be of the length it was kept with, and the digest is worked out again from it
    /// and has to be the one it was kept with (and the one the reference names, where it names one). Anything else
    /// is refused, with the code that says which. Nothing is opened, started or unpacked: bytes are given, and that
    /// is all.
    /// </summary>
    public AppOutcome<AppArtifactContent> Read(AppArtifactRef reference) => Safely(() =>
    {
        var (artifact, refusal) = Named(reference);
        if (artifact == null) return AppOutcome<AppArtifactContent>.No(refusal!);
        var (presence, why, bytes) = FoundAs(artifact);
        return bytes != null ? new AppOutcome<AppArtifactContent>(new AppArtifactContent(artifact, bytes))
            : No<AppArtifactContent>(presence switch { AppPresence.Expired => AppArtifactRefused.Expired, AppPresence.Deleted => AppArtifactRefused.Deleted, AppPresence.Missing => AppArtifactRefused.Missing, _ => AppArtifactRefused.Altered }, why + " Nothing was given.");
    });

    /// <summary>As <see cref="Read"/>, without the contents: the entry, and whether what it names is there as it was kept.</summary>
    public AppOutcome<AppArtifactState> Look(AppArtifactRef reference) => Safely(() =>
    {
        var (artifact, refusal) = Named(reference);
        if (artifact == null) return AppOutcome<AppArtifactState>.No(refusal!);
        return new AppOutcome<AppArtifactState>(State(artifact));
    });

    /// <summary>Everything the run keeps, each as it is found now, in the order it was kept.</summary>
    public AppOutcome<IReadOnlyList<AppArtifactState>> List(string ofRun) => Safely(() =>
    {
        if (Unusable() is { } unusable) return AppOutcome<IReadOnlyList<AppArtifactState>>.No(unusable);
        if (ofRun != run) return No<IReadOnlyList<AppArtifactState>>(AppArtifactRefused.NotThisRuns, "What is kept of a run is listed for that run only. Nothing was read.");
        var (index, refusal) = Load();
        return index == null ? AppOutcome<IReadOnlyList<AppArtifactState>>.No(refusal!)
            : new AppOutcome<IReadOnlyList<AppArtifactState>>([.. index.Artifacts.Select(State)]);
    });

    private static readonly IReadOnlyList<string> Something = [AppObservation.SomethingFailed];

    /// <summary>How a trace is written: as JSON with no more escaping than JSON needs.</summary>
    private static readonly JsonSerializerOptions Plainly = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Whether the proof of the go <paramref name="invocation"/> stands: its evidence record, and its trace where
    /// it has one, are there and are what was kept. Four answers:
    /// <list type="bullet">
    /// <item>it stands;</item>
    /// <item>nothing was kept for the go (<see cref="AppProofState.NotKept"/>), by a list that can be gone by;</item>
    /// <item>it is invalid: a record is lost or altered (then <see cref="AppProof.Said"/> is what the evidence record
    /// said did not hold when it was kept), or the folder or the list can't be gone by (then what any record said
    /// is not known, and <see cref="AppProof.Said"/> is <see cref="AppObservation.SomethingFailed"/>). What is
    /// optional never makes it so, and is said beside it as it is found (missing, expired, removed);</item>
    /// <item>no answer, without a value: busy, where something else holds a file (ask again), and
    /// <see cref="AppArtifactRefused.NotThisRuns"/> where the caller named another run than the store's. Nothing
    /// else is answered without a value: whatever else goes wrong, also what nobody foresaw, is the proof being
    /// invalid, said as a value, so that no caller takes it for anything else.</item>
    /// </list>
    /// </summary>
    public AppOutcome<AppProof> Proof(string ofRun, string invocation)
    {
        AppOutcome<AppProof> Unknown(AppRefusal why) => new(new AppProof(invocation, AppProofState.Invalid, why.Code, why.Why, [], []) { Said = Something });
        return Safely(() => Proved(ofRun, invocation, Unknown), ofRun == run ? Unknown : null);
    }

    private AppOutcome<AppProof> Proved(string ofRun, string invocation, Func<AppRefusal, AppOutcome<AppProof>> Unknown)
    {
        if (ofRun != run) return No<AppProof>(AppArtifactRefused.NotThisRuns, "A go's proof is asked of the run the go is of. Nothing was read.");
        if (Unusable() is { } unusable) return Unknown(unusable);
        var (index, refusal) = Load();
        if (index == null) return Unknown(refusal!);
        var mine = index.Artifacts.Where(a => a.Invocation == invocation).Select(State).ToList();
        var (records, attachments) = (mine.Where(s => s.Artifact.Required).ToList(), mine.Where(s => !s.Artifact.Required).ToList());
        if (records.FirstOrDefault(r => r.Artifact.Kind == AppArtifactKind.Evidence) is not { } evidence)
            return new AppOutcome<AppProof>(new AppProof(invocation, AppProofState.NotKept, AppArtifactRefused.Missing, "No evidence record is kept for that go: there is nothing for a proof of it to rest on.", records, attachments));
        return records.FirstOrDefault(r => r.Presence != AppPresence.Present) is { } lost
            ? new AppOutcome<AppProof>(new AppProof(invocation, AppProofState.Invalid, lost.Presence == AppPresence.Missing ? AppArtifactRefused.Missing : AppArtifactRefused.Altered,
                $"The {lost.Artifact.Kind} record of that go is {(lost.Presence == AppPresence.Missing ? "lost" : "altered")}. {lost.Why} Nothing of that go is evidence any more: its proof is invalid, and the scenario is to be run again.", records, attachments) { Said = evidence.Artifact.SaidNames })
            : new AppOutcome<AppProof>(new AppProof(invocation, AppProofState.Stands, null, null, records, attachments));
    }

    /// <summary>
    /// What there is to hand to the judge for the go <paramref name="invocation"/>, which the caller says the host
    /// started for <paramref name="scenario"/>. One of three things, and busy is none of them:
    /// <list type="bullet">
    /// <item><see cref="AppDeliveredState.None"/>: nothing was ever kept for the go, by a list that can be gone by.
    /// There is no delivery: nothing is handed to the judge for this go, which then waits for it, or goes by what
    /// the host itself says became of the go.</item>
    /// <item><see cref="AppDeliveredState.Evidence"/>: the go's proof stands, and this is its evidence, read from
    /// the record as it was kept (<see cref="AppObservation.Read"/>).</item>
    /// <item><see cref="AppDeliveredState.Unreadable"/>: something was kept, or may have been, and can't be gone by
    /// (a record lost or altered, a record of another scenario than was asked for, a folder or a list that can't be
    /// gone by). What is handed on is a delivery that can't be read, which says what the evidence record said did
    /// not hold when it was kept (<see cref="AppObservation.Said"/>), or that something failed where that is not
    /// known. The judge then goes by nothing of that go, and a later pass does not stand in for what it said.</item>
    /// </list>
    /// Without a value: busy (ask again; it is never handed to the judge as anything), and
    /// <see cref="AppArtifactRefused.NotThisRuns"/> where the caller named another run than the store's. Nothing
    /// else: whatever else goes wrong, also what nobody foresaw, is a delivery that can't be read and that said
    /// something failed.
    /// </summary>
    public AppOutcome<AppDelivered> Observation(string ofRun, string invocation, string scenario)
    {
        AppOutcome<AppDelivered> Unread(string why, IReadOnlyList<string>? said) =>
            new(new AppDelivered(AppDeliveredState.Unreadable, new AppObservation(null, FactProblem.Invalid, why, scenario, invocation) { Said = said }));
        return Safely(() => Observed(ofRun, invocation, scenario, Unread), ofRun == run ? why => Unread(why.Why, Something) : null);
    }

    private AppOutcome<AppDelivered> Observed(string ofRun, string invocation, string scenario, Func<string, IReadOnlyList<string>?, AppOutcome<AppDelivered>> Unread)
    {
        var asked = Proof(ofRun, invocation);
        if (asked.Value is not { } proof) return No<AppDelivered>(asked.Code!, asked.Why!);
        if (proof.State == AppProofState.NotKept) return new AppOutcome<AppDelivered>(new AppDelivered(AppDeliveredState.None, null));
        if (!proof.Stands) return Unread(proof.Why ?? "The go's proof does not stand.", proof.Said);
        var record = proof.Records.First(r => r.Artifact.Kind == AppArtifactKind.Evidence).Artifact;
        // A record of another scenario than was asked for says nothing of this one, and is not passed over either.
        if (record.Scenario != scenario) return Unread("The evidence record kept for that go is of another scenario than it was asked for.", Something);
        var (presence, why, bytes) = FoundAs(record);
        if (bytes == null) return Unread($"The evidence record of that go is {presence}. {why}", record.SaidNames);
        var read = AppObservation.Read(new UTF8Encoding(false).GetString(bytes), invocation, scenario);
        return new AppOutcome<AppDelivered>(new AppDelivered(read.Evidence != null ? AppDeliveredState.Evidence : AppDeliveredState.Unreadable, read));
    }

    /// <summary>
    /// The contents of something kept, to be given to someone else: only for what went through the pass or was
    /// taken with masking on (<see cref="AppRedaction.Exportable"/>), by the person's own act, and held to
    /// everything <see cref="Read"/> is. An evidence record is kept raw and is refused, always.
    /// </summary>
    public AppOutcome<AppArtifactContent> Export(AppActor by, AppArtifactRef reference) => Safely(() =>
    {
        if (Person(by) is { } not) return AppOutcome<AppArtifactContent>.No(not);
        var (artifact, refusal) = Named(reference);
        if (artifact == null) return AppOutcome<AppArtifactContent>.No(refusal!);
        return AppRedaction.Exportable(artifact.Redaction) ? Read(reference)
            : No<AppArtifactContent>(AppArtifactRefused.RawNotExported, $"It is kept as it was handed over ({artifact.Redaction}), with whatever the application sent in it. What is kept so is never given out: the run's record says what it came to, with every value as it is shown.");
    });

    // ---------------------------------------------------------------- the person's acts

    /// <summary>Whether <paramref name="by"/> says it is the person. That it is, is the caller's to see to: see the remarks of the class.</summary>
    private static AppRefusal? Person(AppActor by) => by is { Role: AppActorRole.Owner, Fits: true } ? null
        : new AppRefusal(AppRefused.NotAllowed, "That is the person's to do, from a control of the window: nothing a worker, a driver or a scheduler says stands in for it. Nothing was changed.");

    /// <summary>Whether the person allowed pictures to be taken for the run, with where and when; null where not, and where that can't be read now.</summary>
    public AppCaptureConsent? Capture
    {
        get
        {
            try { return Unusable() == null && Load().Index is { } index ? index.Capture : null; }
            catch (Exception ex) when (ex is not OperationCanceledException) { return null; }
        }
    }

    /// <summary>
    /// The person allows pictures to be taken for this run (or, with <paramref name="allowed"/> false, takes that
    /// back: what is kept already stays). Recorded in the list, with the control it was done from. That
    /// <paramref name="by"/> is the person is the caller's to see to: see the remarks of the class.
    /// </summary>
    /// <returns>The list as this call left it: what the caller journals for it.</returns>
    public AppOutcome<AppAnchor> AllowCapture(AppActor by, bool allowed = true) => Safely(() =>
    {
        if (Person(by) is { } not) return AppOutcome<AppAnchor>.No(not);
        return Under(() =>
        {
            var (index, refusal) = Load();
            if (index == null) return AppOutcome<AppAnchor>.No(refusal!);
            index.Capture = allowed ? new AppCaptureConsent(by.Surface ?? "", Now) : null;
            Save(index);
            return new AppOutcome<AppAnchor>(index.Anchor!);
        });
    });

    /// <summary>
    /// The person removes something optional. Its entry stays, saying when and that it was removed, so that a
    /// record that names it still reads; the list says so before the file goes. A record a proof rests on is not
    /// removed this way: only with its run.
    /// </summary>
    public AppOutcome<AppArtifact> Delete(AppActor by, AppArtifactRef reference) => Safely(() =>
    {
        if (Person(by) is { } not) return AppOutcome<AppArtifact>.No(not);
        if (Named(reference).Refusal is { } unnamed) return AppOutcome<AppArtifact>.No(unnamed);
        return Under(() =>
        {
            var (index, refusal) = Load();
            if (index == null) return AppOutcome<AppArtifact>.No(refusal!);
            var at = index.Artifacts.FindIndex(a => a.Id == reference.Id);
            if (at < 0) return No<AppArtifact>(AppArtifactRefused.NotThisRuns, "This run keeps nothing by that id. Nothing was changed.");
            var artifact = index.Artifacts[at];
            if (artifact.Required) return No<AppArtifact>(AppArtifactRefused.RequiredRecord, $"That is a go's {artifact.Kind} record: a proof rests on it, and it is removed only with its run. Nothing was changed.");
            if (artifact.Gone != null) return new AppOutcome<AppArtifact>(artifact with { Anchor = index.Anchor });
            // The list says it is gone before the file goes: a stop between leaves a file the list no longer names, which clearing away removes.
            index.Artifacts[at] = artifact = artifact with { Gone = new AppArtifactGone(Now, AppPresence.Deleted) };
            Save(index);
            Quietly(() => File.Delete(KeptPath(artifact.Id)));
            return new AppOutcome<AppArtifact>(artifact with { Anchor = index.Anchor });
        });
    });

    // ---------------------------------------------------------------- clearing away

    /// <summary>
    /// Clears away what a stop left behind, and what is optional and past its time. For the host when it opens a
    /// run again, and from time to time; only where the list can be gone by (and is the one the caller's journal
    /// expects, where it says: <see cref="Expect"/>): otherwise nothing at all is removed, and that is the answer.
    /// It removes, each by its exact name and only inside the store's own folders: something staged and never kept
    /// that was staged longer ago than something staged is left (<see cref="AppArtifactLimits.StagingLifetime"/>);
    /// a file among what is kept that the list does not name, or names as removed; a list written and never put in
    /// place; and the contents of what is optional whose time is up, whose entry then says so. A link is never
    /// followed: where one has a name of the store's it is the name that is removed. Anything else found there is
    /// left as it is, and counted. See the remarks of the class for what a clock set forward does here.
    /// </summary>
    public AppOutcome<AppCleaned> Recover() => Safely(() =>
    {
        if (Unusable() is { } unusable) return AppOutcome<AppCleaned>.No(unusable);
        if (!Directory.Exists(Root)) return Load().Refusal is { } gone ? AppOutcome<AppCleaned>.No(gone) : new AppOutcome<AppCleaned>(new AppCleaned(0, 0, 0, 0, 0));
        return Under(() =>
        {
            // First of all: where the list can't be gone by, nothing is removed, of what is kept or of anything else.
            var (index, refusal) = Load();
            if (index == null) return AppOutcome<AppCleaned>.No(refusal!);
            var (staged, unreferenced, temporary, skipped) = (0, 0, 0, 0);
            var now = Now;
            bool Remove(string path)
            {
                try { File.Delete(path); return !File.Exists(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            }
            // Never into a folder below, never through a link: the entries of one folder, by name.
            IEnumerable<FileSystemInfo> Entries(string folder) => !Directory.Exists(folder) || LinkedFolder(folder) ? []
                : new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0, IgnoreInaccessible = true }).Take(AppArtifactLimits.MaxSwept + 1);
            string? IdOf(FileSystemInfo entry, string ending) =>
                entry is FileInfo && entry.Name.EndsWith(ending, StringComparison.Ordinal) && entry.Name[..^ending.Length] is var id && IsId(id) ? id : null;

            var seen = 0;
            foreach (var entry in Entries(Staging))
            {
                if (++seen > AppArtifactLimits.MaxSwept) { skipped++; break; }
                if (entry is not FileInfo || StagedAs(entry.Name) is not { } left) { skipped++; continue; }
                // By the store's own clock against the time in its name: one staged a moment ago may be on its way, and is left.
                if (now - left.At < _limits.StagingLifetime) continue;
                if (Remove(entry.FullName)) staged++; else skipped++;
            }
            foreach (var entry in Entries(Root))
                if (entry is FileInfo && entry.Name.StartsWith("index.", StringComparison.Ordinal) && entry.Name.EndsWith(".tmp", StringComparison.Ordinal) && IsId(entry.Name["index.".Length..^".tmp".Length]))
                {
                    if (Remove(entry.FullName)) temporary++; else skipped++;
                }
            // What is optional and past its time: the list says so first, then the contents go.
            var ended = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < index.Artifacts.Count; i++)
                if (index.Artifacts[i] is { Gone: null, Required: false, Expires: { } until } old && until <= now)
                {
                    index.Artifacts[i] = old with { Gone = new AppArtifactGone(now, AppPresence.Expired) };
                    ended.Add(old.Id);
                }
            if (ended.Count > 0) Save(index);
            var live = index.Artifacts.Where(Live).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            seen = 0;
            foreach (var entry in Entries(Kept))
            {
                if (++seen > AppArtifactLimits.MaxSwept) { skipped++; break; }
                if (IdOf(entry, KeptEnding) is not { } id) { skipped++; continue; }
                if (live.Contains(id)) continue;
                if (!Remove(entry.FullName)) skipped++;
                else if (!ended.Contains(id)) unreferenced++;
            }
            // A folder made for this run's store and never given its name: only its word and its empty list are in it.
            if (Directory.Exists(runFolder) && !LinkedFolder(runFolder))
                foreach (var entry in Entries(runFolder))
                    if (entry is DirectoryInfo && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget == null && entry.Name.StartsWith(FolderName + ".", StringComparison.Ordinal)
                        && entry.Name.EndsWith(".tmp", StringComparison.Ordinal) && IsId(entry.Name[(FolderName.Length + 1)..^".tmp".Length]))
                        Quietly(() => { File.Delete(Path.Combine(entry.FullName, OfFile)); File.Delete(Path.Combine(entry.FullName, IndexFile)); Directory.Delete(entry.FullName); });
            return new AppOutcome<AppCleaned>(new AppCleaned(staged, unreferenced, temporary, ended.Count, skipped) { Anchor = index.Anchor });
        });
    });
}
