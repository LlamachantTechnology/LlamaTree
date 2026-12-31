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
    /// <summary>The folder of what is kept is there, and its list is not. (A shape: nothing answers it yet.)</summary>
    public const string IndexMissing = "index_missing";
    /// <summary>The list is an earlier one than the caller's journal says there is. (A shape: nothing answers it yet.)</summary>
    public const string RolledBack = "rolled_back";
    /// <summary>Something this store did not put there stands among what is kept under the id that was made. (A shape: nothing answers it yet.)</summary>
    public const string IdTaken = "id_taken";
    /// <summary>A trace is kept beside its go's evidence record: the go has none. (A shape: nothing answers it yet.)</summary>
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
    /// <summary>How many times keeping is tried again under a new id where the id made was taken by something else. (A shape: nothing tries again yet.)</summary>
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
/// taker said it was cut already: then <paramref name="WholeBytes"/> says how long all of it was.
/// </param>
/// <param name="WholeBytes">For what is not complete: how many bytes were handed over, or how many its taker said there were.</param>
/// <param name="WholeDigest">For a text cut here: the digest of all of it as it was after the pass, of which what is kept is the beginning. Null where it was cut before it came, and where it was longer than is looked through (<see cref="AppArtifactLimits.LookedTimes"/>).</param>
internal sealed record AppArtifact(string Id, string Kind, string MediaType, long Bytes, string Digest, string Redaction, DateTime Created, DateTime? Expires, string Invocation, string Scenario,
    bool Required, bool Complete, long? WholeBytes, string? WholeDigest, AppArtifactLabels Labels, AppArtifactGone? Gone = null)
{
    /// <summary>For what is not complete: how many bytes were handed over. (A shape: nothing sets it yet.)</summary>
    public long? OfferedBytes { get; init; }

    /// <summary>For an evidence record: what it said did not hold, one name to a line. (A shape: nothing sets it yet.)</summary>
    public string? Said { get; init; }

    /// <summary><see cref="Said"/> as a list; null where nothing is said.</summary>
    public IReadOnlyList<string>? SaidNames => string.IsNullOrEmpty(Said) ? null : Said.Split('\n');
}

/// <summary>Which list of what is kept the caller last knew. (A shape: nothing makes or goes by one yet.)</summary>
internal sealed record AppAnchor(long Generation, string Digest);

/// <summary>What there is to hand to the judge for one go.</summary>
internal static class AppDeliveredState
{
    public const string None = "none";
    public const string Evidence = "evidence";
    public const string Unreadable = "unreadable";
}

/// <summary>What <see cref="AppArtifacts.Observation"/> answers. (A shape: it is what was answered before, in a wrapper.)</summary>
internal sealed record AppDelivered(string State, AppObservation? Observation);

/// <summary>What this run's store keeps under an id a record names. (A shape: nothing is compared yet.)</summary>
internal sealed record AppResolved(AppArtifactState Kept, IReadOnlyList<string> Differs)
{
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

    /// <summary>For a proof that is invalid: what the go's evidence record said did not hold. (A shape: nothing sets it yet.)</summary>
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
internal sealed record AppCleaned(int Staged, int Unreferenced, int Temporary, int Expired, int Skipped);

/// <summary>
/// What is kept of one run's goes at its scenarios: each go's evidence record and trace, and beside them what is
/// optional (a part of what was printed, a picture, what was said of a crash). In the run's own folder in
/// LlamaTree's data folder, beside the run's text logs (<see cref="EngineeringStore.WriteArtifact"/>), which are
/// another thing and are left exactly as they are.
/// </summary>
/// <remarks>
/// <para>Layout, under the run's folder: <c>app-artifacts/of.json</c> says which run the folder is of;
/// <c>app-artifacts/index.json</c> is the list of what is kept; <c>app-artifacts/kept/ID.dat</c> holds one thing's
/// bytes; <c>app-artifacts/_staging/ID.SECONDS.part</c> holds one that was written and is not kept yet, with the second it was staged at in its name. Every file has the
/// same ending whatever is in it, and none a system opens anything with.</para>
/// <para>How something comes to be kept. <see cref="Stage"/> looks at it (see below), writes it under an id of
/// the host's making into the staging folder, and gives back what it would be kept as. <see cref="Finalize"/>,
/// under the store's lock, reads the staged file again, holds it to the digest it was staged with, checks what the
/// go and the run already have, moves the file among what is kept, and only then writes the list with it in it;
/// the list is written whole under another name and then put in place. A stop at any point leaves nothing that
/// the list names and that is not there: at worst a file the list does not name, which <see cref="Recover"/>
/// removes.</para>
/// <para>What is looked at. The kind is one of five (<see cref="AppArtifactKind"/>). The contents are held to it
/// by what they are, never by what they are called (<see cref="AppArtifactSniff"/>): evidence is the evidence
/// record of this very go of this run, read strictly (<see cref="AppEvidence.Read"/>); a trace is one JSON
/// object; a text is UTF-8 with no NUL; a picture is a PNG from end to end with no text in it. An archive, a
/// program, a script and markup are refused whatever they are said to be.</para>
/// <para>What is taken out. Evidence is kept raw: a judgment compares from the values themselves. It is read only
/// for the judge (<see cref="Observation"/>) and for the person looking at this computer (<see cref="Read"/>), and
/// is never given out (<see cref="Export"/> refuses it). A text and a trace go through the pass before they are
/// written (<see cref="AppArtifactText"/>), so what was taken out is not on the disk at all. A picture can't be
/// looked through: it is kept only where whoever took it says masking was on, and the person allowed pictures for
/// the run (<see cref="AllowCapture"/>); otherwise none is kept. Titles, addresses and names that come with
/// anything are kept as display text only (<see cref="AppArtifactLabels"/>).</para>
/// <para>What is never replaced. Once kept, an artifact's entry and bytes do not change: nothing here writes over
/// either. The same contents offered again for the same go and kind answer with the entry there is; other
/// contents for a record the go already has are refused (<see cref="AppArtifactRefused.AlreadyKept"/>); other
/// optional contents are another artifact with another id. Every read works the digest out again and refuses
/// what does not come to it.</para>
/// <para>Whose it is. The store is told which run it is of when it is made, and the folder says so itself
/// (<c>of.json</c>, there from the moment the folder is): a store of another run reads and changes nothing in it.
/// Every read names the run and the id (<see cref="AppArtifactRef"/>), and an id is 32 hexadecimal digits and
/// nothing else: no path, address or name is ever looked for, so a record brought in from elsewhere can name
/// nothing but what this run's own list holds.</para>
/// <para>How far "cannot be replaced" holds, said plainly. Everything here is kept under the account everything
/// else runs as. With a key (the host's own, <see cref="AppSessionStore.Key"/>), the list carries a check value
/// only the key makes: a process that does not have the key can remove or damage files, which reads as a lost or
/// altered record and an invalid proof, and can't make the list say something else. A process of the same account
/// that goes looking for the key and reads it can write a list the host would take for its own; only running the
/// work as another account closes that, and nothing here does. Without a key the list is held to nothing: whoever
/// can write the folder can replace a record and its digest together, and that is not seen. A list that was
/// removed whole reads as nothing kept, with or without a key: no proof stands, and none is made up. What a run
/// decided is in the run's own record, which this store never writes.</para>
/// <para>What a file or folder does to a call. No call throws for anything on the disk or for a handle something
/// else holds: that is answered as busy (<see cref="AppRefused.Busy"/>) or as unreadable
/// (<see cref="AppRefused.Unreadable"/>), in words. A folder of the store that is a link, and a file that is one
/// or has another name somewhere else, is refused as it is found (<see cref="AppArtifactRefused.Linked"/>), before
/// anything behind it is read. On Windows the folders are this account's alone by a list of their own; on macOS
/// and Linux by their mode (0700, files 0600), which is written from the documentation and was not run where
/// this was written.</para>
/// </remarks>
/// <param name="runFolder">The run's own folder, as <see cref="EngineeringStore"/> keeps it (<see cref="Of"/>).</param>
/// <param name="run">The run's id.</param>
/// <param name="checkouts">The folders the work is done in: the store refuses to be inside one.</param>
/// <param name="key">The host's key; null for a list held to nothing (see the remarks).</param>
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
    /// <summary>The most the list of what is kept may be, in bytes.</summary>
    public const int MaxIndexBytes = 32 * 1024 * 1024;
    private const string LockFile = ".lock", Sealed = "appArtifactIndex";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly JournalFiles _files = files ?? new JournalFiles();
    private readonly List<string> _checkouts = [.. checkouts ?? []];
    private readonly AppArtifactLimits _limits = limits ?? AppArtifactLimits.Default;

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    /// <summary>Whether <paramref name="text"/> is an id as the store makes them: 32 hexadecimal digits in small letters, and nothing else.</summary>
    public static bool IsId(string? text) => text is { Length: 32 } && IdPattern().IsMatch(text);

    /// <summary>The run this store is of.</summary>
    public string Run => run ?? "";

    /// <summary>The list this store last read or wrote. (A shape: there is none yet.)</summary>
    public AppAnchor? Anchor => null;

    /// <summary>Says which list the caller's journal knows. (A shape: nothing goes by it yet.)</summary>
    public AppArtifacts Expect(AppAnchor anchor) => this;

    /// <summary>What there is to hand to the judge for the go. (A shape: what was answered before, called evidence where it is and unreadable where not.)</summary>
    public AppOutcome<AppDelivered> Observation(string ofRun, string invocation, string scenario) =>
        Observed(ofRun, invocation, scenario) is { Value: { } read } ? new AppOutcome<AppDelivered>(new AppDelivered(read.Evidence != null ? AppDeliveredState.Evidence : AppDeliveredState.Unreadable, read))
            : AppOutcome<AppDelivered>.No(Observed(ofRun, invocation, scenario).Code!, Observed(ofRun, invocation, scenario).Why!);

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

    /// <summary>Nothing a file or a folder does makes a call throw: see the class.</summary>
    private static AppOutcome<T> Safely<T>(Func<AppOutcome<T>> call) where T : class
    {
        try { return call(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return No<T>(AppRefused.Busy, $"A file or folder of what is kept of this run's application tests could not be read, moved or written: something else has it open, or it is not this account's to change ({AppText.Shown(ex.Message, 300)}). Nothing that was kept was changed: try again.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or NotSupportedException or CryptographicException or RegexMatchTimeoutException)
        {
            return No<T>(AppRefused.Unreadable, $"Something kept of this run's application tests is not of the kind that was kept there ({AppText.Shown(ex.Message, 300)}). Nothing that was kept was changed.");
        }
    }

    /// <summary>Whether what is at <paramref name="path"/> is a link to somewhere else (a symbolic link, a junction, any reparse point).</summary>
    private static bool LinkedFolder(string path) => new DirectoryInfo(path) is { Exists: true } it && (it.Attributes.HasFlag(FileAttributes.ReparsePoint) || it.LinkTarget != null);

    /// <summary>Whether the file at <paramref name="path"/> is a link, or has another name somewhere else (a hard link): then whoever may use that place has the file too.</summary>
    private static bool LinkedFile(string path) =>
        new FileInfo(path) is { Exists: true } it && (it.Attributes.HasFlag(FileAttributes.ReparsePoint) || it.LinkTarget != null || AppSessionNative.Names(path) is > 1);

    private (int State, string? Text) Said(string path, string member)
    {
        try
        {
            if (!File.Exists(path)) return (-1, null);
            if (LinkedFile(path) || _files.Read(path) is not { } bytes) return (0, null);
            using var read = JsonDocument.Parse(bytes);
            return read.RootElement.ValueKind == JsonValueKind.Object && read.RootElement.TryGetProperty(member, out var said) && said.ValueKind == JsonValueKind.String ? (1, said.GetString()) : (0, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException) { return (0, null); }
    }

    /// <summary>Why nothing is read from or written to this store at all; null when it is where it may be, is no link, and says it is this run's (or is not there yet).</summary>
    private AppRefusal? Unusable()
    {
        if (!AppActor.Told(run) || !FactRules.Id(run)) return new AppRefusal(AppRefused.NotAllowed, "This store was not told which run it is of. A store is of one run, said when it is made, and does nothing without one.");
        if (string.IsNullOrWhiteSpace(runFolder)) return new AppRefusal(FactProblem.Invalid, "This store was not told where its run's folder is.");
        if (AppPlaces.Misplaced(Root, _checkouts, "What is kept of a run's application tests") is { } misplaced) return new AppRefusal(AppRefused.Misplaced, misplaced);
        foreach (var folder in new[] { Root, Kept, Staging })
            if (LinkedFolder(folder))
                return new AppRefusal(AppArtifactRefused.Linked, $"The folder {Path.GetFileName(folder)} of what is kept of this run's application tests is a link to somewhere else. Nothing is read or written through one: look at who made it, and remove the link.");
        if (!Directory.Exists(Root)) return null;
        var of = Said(Path.Combine(Root, OfFile), "run");
        if (of.State == 1) return of.Text == run ? null : new AppRefusal(AppArtifactRefused.NotThisRuns, "The folder says what is kept in it is of another run. A store reads and changes nothing in a folder that is not its run's.");
        return new AppRefusal(of.State == 0 ? AppRefused.Unreadable : AppArtifactRefused.NotThisRuns,
            $"The folder of what is kept of this run's application tests {(of.State == 0 ? "says nothing that can be read of" : "does not say")} which run it is of ({OfFile}). Nothing is read or changed in it until a person has looked: what is in it can't be told to be this run's.");
    }

    /// <summary>Makes the folder with its word in it, in one step, where there is none: it is all there under its name or not there.</summary>
    private void Found()
    {
        if (Directory.Exists(Root)) return;
        Directory.CreateDirectory(runFolder);
        var temp = Root + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            _files.MakeFolder(temp);
            _files.Write(Path.Combine(temp, OfFile), new UTF8Encoding(false).GetBytes(new JsonObject { ["schema"] = Schema, ["run"] = run }.ToJsonString()));
            Directory.Move(temp, Root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && Directory.Exists(Root)) { }   // another store made it first
        finally
        {
            if (Directory.Exists(temp)) Quietly(() => { File.Delete(Path.Combine(temp, OfFile)); Directory.Delete(temp); });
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
        public AppCaptureConsent? Capture;
        public List<AppArtifact> Artifacts = [];
    }

    private static JsonObject Json(AppArtifact a) => new()
    {
        ["id"] = a.Id, ["kind"] = a.Kind, ["mediaType"] = a.MediaType, ["bytes"] = a.Bytes, ["digest"] = a.Digest, ["redaction"] = a.Redaction,
        ["created"] = FactRules.Time(a.Created), ["expires"] = a.Expires is { } expires ? FactRules.Time(expires) : null,
        ["invocation"] = a.Invocation, ["scenario"] = a.Scenario, ["required"] = a.Required, ["complete"] = a.Complete, ["wholeBytes"] = a.WholeBytes, ["wholeDigest"] = a.WholeDigest,
        ["title"] = a.Labels.Title, ["url"] = a.Labels.Url, ["fileName"] = a.Labels.FileName, ["sample"] = a.Labels.Sample,
        ["gone"] = a.Gone is { } gone ? new JsonObject { ["at"] = FactRules.Time(gone.At), ["why"] = gone.Why } : null,
    };

    /// <summary>What an entry of the list has, and nothing else: an entry that says more (where a file is, say) is no entry.</summary>
    private static readonly HashSet<string> Members = new(StringComparer.Ordinal)
    {
        "id", "kind", "mediaType", "bytes", "digest", "redaction", "created", "expires", "invocation", "scenario", "required", "complete", "wholeBytes", "wholeDigest", "title", "url", "fileName", "sample", "gone",
    };

    private static string? Text(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    private static long? Whole(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<long>(out var n) && n >= 0 ? n : null;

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
            if (o["gone"] is not JsonObject g || When(g["at"]) is not { } at || Text(g["why"]) is not { } why || why is not (AppPresence.Expired or AppPresence.Deleted)) return null;
            gone = new AppArtifactGone(at, why);
        }
        var wholeBytes = o["wholeBytes"] == null ? (long?)null : Whole(o["wholeBytes"]) ?? -1;
        var wholeDigest = Text(o["wholeDigest"]);
        if (wholeBytes == -1 || wholeDigest != null && !Canonical.IsDigest(wholeDigest) || o["wholeDigest"] != null && wholeDigest == null || complete == (wholeBytes != null)) return null;
        string? Label(string name) => o[name] == null ? null : Text(o[name]) is { Length: <= AppArtifactText.MaxLabel } label ? label : "";
        return new AppArtifact(id!, kind!, media, bytes, digest!, redaction!, created, expires, invocation!, scenario!, AppArtifactKind.Required(kind), complete, wholeBytes, wholeDigest,
            new AppArtifactLabels(Label("title"), Label("url"), Label("fileName"), Label("sample")), gone);
    }

    private byte[] Written(Index index)
    {
        var o = new JsonObject
        {
            ["schema"] = Schema, ["run"] = run,
            ["capture"] = index.Capture is { } capture ? new JsonObject { ["surface"] = capture.Surface, ["at"] = FactRules.Time(capture.At) } : null,
            ["artifacts"] = new JsonArray([.. index.Artifacts.Select(a => (JsonNode)Json(a))]),
        };
        if (key != null) o["check"] = AppSessionStore.Check(key, Sealed, o.ToJsonString());
        return new UTF8Encoding(false).GetBytes(o.ToJsonString());
    }

    /// <summary>The list of what is kept, or why it can't be gone by. A folder with no list keeps nothing.</summary>
    private (Index? Index, AppRefusal? Refusal) Load()
    {
        static AppRefusal Unread(string what) => new(AppRefused.Unreadable, $"The list of what is kept of this run's application tests can't be read: {what} Nothing is gone by from it, and nothing in it was changed.");
        if (!File.Exists(IndexPath)) return (new Index(), null);
        if (LinkedFile(IndexPath)) return (null, new AppRefusal(AppArtifactRefused.Linked, "The list of what is kept of this run's application tests is a link, or has another name somewhere else. It is not read: look at who made it."));
        if (new FileInfo(IndexPath).Length > MaxIndexBytes) return (null, Unread("it is larger than a list is."));
        if (_files.Read(IndexPath) is not { } bytes) return (new Index(), null);
        JsonObject? o;
        try { o = JsonNode.Parse(bytes) as JsonObject; }
        catch (JsonException) { o = null; }
        if (o == null) return (null, Unread("it is not one JSON object."));
        var check = Text(o["check"]);
        o.Remove("check");
        if (key != null && (check == null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(AppSessionStore.Check(key, Sealed, o.ToJsonString())), Encoding.UTF8.GetBytes(check))))
            return (null, new AppRefusal(AppArtifactRefused.IndexAltered, "The list of what is kept of this run's application tests does not carry the check value this LlamaTree makes of it: it was changed by something else, or written under another key. Nothing it says is gone by, so no go's proof stands on it."));
        if (Whole(o["schema"]) is not { } schema || schema != Schema) return (null, Unread("it is of a version this LlamaTree does not read."));
        if (Text(o["run"]) != run) return (null, new AppRefusal(AppArtifactRefused.NotThisRuns, "The list of what is kept says it is of another run. Nothing is read from it."));
        var index = new Index();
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
        return FactRules.Twice(index.Artifacts, a => a.Id) != null ? (null, Unread("an id stands in it twice.")) : (index, null);
    }

    /// <summary>Writes the list whole under another name and then puts it in place: it is the list before or the list after, never part of one.</summary>
    private void Save(Index index)
    {
        var temp = Path.Combine(Root, "index." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            _files.Write(temp, Written(index));
            _files.Replace(temp, IndexPath, null);
        }
        catch
        {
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
        if (mine.Count(a => a.Kind == kind) >= each)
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

    /// <summary>The entry the go already has for these very contents, where it has one.</summary>
    private static AppArtifact? Same(Index index, AppArtifact draft) =>
        index.Artifacts.FirstOrDefault(a => a.Invocation == draft.Invocation && a.Scenario == draft.Scenario && a.Kind == draft.Kind && a.Digest == draft.Digest && Live(a));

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

        var (redaction, complete, wholeBytes, wholeDigest) = (AppRedaction.Raw, true, (long?)null, (string?)null);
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
                break;
            }
            case AppArtifactKind.Trace:
            {
                if (AppArtifactSniff.NotText(bytes, out var written) is { } why) return No<AppStaged>(AppArtifactRefused.NotAsDeclared, $"It is said to be a trace. {why} Nothing was kept.");
                if (AppArtifactSniff.Object(written) is not { } trace) return No<AppStaged>(AppArtifactRefused.NotAsDeclared, "It is said to be a trace, and is not one JSON object. Nothing was kept.");
                var places = 0;
                bytes = new UTF8Encoding(false).GetBytes(AppArtifactText.Redact(trace, secrets, machine, ref places)!.ToJsonString());
                if (bytes.Length > most) return No<AppStaged>(AppArtifactRefused.TooLarge, $"A trace is {N(most)} bytes at most, and this is {N(bytes.Length)}. A record is never kept cut: nothing was kept.");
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
                bytes = new UTF8Encoding(false).GetBytes(AppArtifactText.Redact(written, secrets, machine).Text);
                if (bytes.Length == 0) return No<AppStaged>(AppArtifactRefused.Empty, "There is nothing in it. Nothing was kept.");
                if (bytes.Length > most)
                {
                    // Cut between two characters, never inside one; and said to be cut, with how long all of it was and, where all of it was looked through, what all of it came to after the pass.
                    var cut = most;
                    while (cut > 0 && (bytes[cut] & 0xC0) == 0x80) cut--;
                    (complete, wholeBytes, wholeDigest) = (false, offer.CutFrom ?? offered, beyond ? null : Sha(bytes));
                    bytes = bytes[..cut];
                }
                else if (beyond || offer.CutFrom != null) (complete, wholeBytes) = (false, offer.CutFrom ?? offered);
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
            new AppArtifactLabels(Label(offer.Labels?.Title), Label(offer.Labels?.Url), Label(offer.Labels?.FileName), Label(offer.Labels?.Sample)));
        // Asked here so that what has no room is not written at all; asked again, under the lock, when it is kept.
        if (Same(index, draft) == null && Quota(index, kind, offer.Invocation, bytes.Length) is { } full) return AppOutcome<AppStaged>.No(full);
        Found();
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
    /// Keeps what was staged: under the store's lock the staged file is read again and held to the digest it was
    /// staged with, what the go and the run already have is asked, the file is moved among what is kept, and then
    /// the list is written with it in it. Once that is done it is never changed. The same contents the go already
    /// has for that kind answer with the entry there is, and nothing is kept twice; a second call for the same
    /// staging is refused (<see cref="AppArtifactRefused.AlreadyFinal"/>).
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
            if (_files.Read(path) is not { } bytes || bytes.Length != draft.Bytes || Sha(bytes) != draft.Digest)
                return Dropped(AppArtifactRefused.Altered, "What is staged under that id is not what was staged: it was changed in between. Nothing was kept, and it was removed.");
            if (Same(index, draft) is { } same)
            {
                Quietly(() => File.Delete(path));
                return new AppOutcome<AppArtifact>(same);
            }
            if (Quota(index, draft.Kind, draft.Invocation, draft.Bytes) is { } full) return Dropped(full.Code, full.Why);
            // A picture is kept only while pictures are allowed: asked again here, since that may have been taken back since it was staged.
            if (draft.Kind == AppArtifactKind.Screenshot && index.Capture == null)
                return Dropped(AppArtifactRefused.CaptureDisabled, "No picture is kept for this run: the person has not allowed pictures to be taken for it. Nothing was kept.");
            _files.MakeFolder(Kept);
            if (LinkedFolder(Kept)) return No<AppArtifact>(AppArtifactRefused.Linked, "The folder of what is kept is a link to somewhere else. Nothing was kept.");
            var (now, to) = (Now, KeptPath(draft.Id));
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
            return new AppOutcome<AppArtifact>(kept);
        });
    });

    /// <summary><see cref="Stage"/> and then <see cref="Finalize"/>.</summary>
    public AppOutcome<AppArtifact> Keep(AppArtifactOffer offer)
    {
        var staged = Stage(offer);
        return staged.Value is { } written ? Finalize(written) : No<AppArtifact>(staged.Code!, staged.Why!);
    }

    // ---------------------------------------------------------------- reading

    /// <summary>An artifact as it is found now, with its bytes where they are what was kept.</summary>
    private (string Presence, string? Why, byte[]? Bytes) FoundAs(AppArtifact a)
    {
        if (a.Gone is { } gone)
            return (gone.Why, gone.Why == AppPresence.Expired ? $"It was kept until {FactRules.Time(gone.At)} and then removed: its time was up." : $"The person removed it at {FactRules.Time(gone.At)}.", null);
        if (a.Expires is { } expires && expires <= Now) return (AppPresence.Expired, $"Its time was up at {FactRules.Time(expires)}: it is no longer given, and is removed when what is kept is next cleared.", null);
        var path = KeptPath(a.Id);
        if (!File.Exists(path)) return (AppPresence.Missing, "The list names it, and it is not there.", null);
        if (LinkedFile(path)) return (AppPresence.Altered, "What is there under its id is a link, or has another name somewhere else: it is not read.", null);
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
    /// own list; the digest is worked out again from what is there and has to be the one it was kept with (and the
    /// one the reference names, where it names one). Anything else is refused, with the code that says which.
    /// Nothing is opened, started or unpacked: bytes are given, and that is all.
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

    /// <summary>
    /// Whether the proof of the go <paramref name="invocation"/> stands: its evidence record, and its trace where
    /// it has one, are there and are what was kept. A record that is lost or altered, and a list that can't be
    /// gone by, make it invalid; what is optional never does, and is said beside it as it is found (missing,
    /// expired, removed). Only where a file is held by something else is there no answer yet (busy).
    /// </summary>
    public AppOutcome<AppProof> Proof(string ofRun, string invocation) => Safely(() =>
    {
        if (ofRun != run) return No<AppProof>(AppArtifactRefused.NotThisRuns, "A go's proof is asked of the run the go is of. Nothing was read.");
        if (Unusable() is { } unusable) return new AppOutcome<AppProof>(new AppProof(invocation, AppProofState.Invalid, unusable.Code, unusable.Why, [], []));
        var (index, refusal) = Load();
        if (index == null) return new AppOutcome<AppProof>(new AppProof(invocation, AppProofState.Invalid, refusal!.Code, refusal.Why, [], []));
        var mine = index.Artifacts.Where(a => a.Invocation == invocation).Select(State).ToList();
        var (records, attachments) = (mine.Where(s => s.Artifact.Required).ToList(), mine.Where(s => !s.Artifact.Required).ToList());
        if (!records.Any(r => r.Artifact.Kind == AppArtifactKind.Evidence))
            return new AppOutcome<AppProof>(new AppProof(invocation, AppProofState.NotKept, AppArtifactRefused.Missing, "No evidence record is kept for that go: there is nothing for a proof of it to rest on.", records, attachments));
        return records.FirstOrDefault(r => r.Presence != AppPresence.Present) is { } lost
            ? new AppOutcome<AppProof>(new AppProof(invocation, AppProofState.Invalid, lost.Presence == AppPresence.Missing ? AppArtifactRefused.Missing : AppArtifactRefused.Altered,
                $"The {lost.Artifact.Kind} record of that go is {(lost.Presence == AppPresence.Missing ? "lost" : "altered")}. {lost.Why} Nothing of that go is evidence any more: its proof is invalid, and the scenario is to be run again.", records, attachments))
            : new AppOutcome<AppProof>(new AppProof(invocation, AppProofState.Stands, null, null, records, attachments));
    });

    /// <summary>
    /// The delivery of the go <paramref name="invocation"/> for the judge, read from what is kept
    /// (<see cref="AppObservation.Read"/>, with the go and the scenario the caller says the host started the driver
    /// for). Where the go's proof does not stand, what is given is a delivery that can't be read, with why: the
    /// judge then goes by nothing of that go, and no pass rests on it. Busy is no answer, and is said as that.
    /// </summary>
    private AppOutcome<AppObservation> Observed(string ofRun, string invocation, string scenario) => Safely(() =>
    {
        var asked = Proof(ofRun, invocation);
        if (asked.Value is not { } proof) return No<AppObservation>(asked.Code!, asked.Why!);
        AppOutcome<AppObservation> Unread(string why) => new(new AppObservation(null, FactProblem.Invalid, why, scenario, invocation));
        if (!proof.Stands) return Unread(proof.Why ?? "The go's proof does not stand.");
        var record = proof.Records.First(r => r.Artifact.Kind == AppArtifactKind.Evidence).Artifact;
        if (record.Scenario != scenario) return Unread("The evidence record kept for that go is of another scenario.");
        var (presence, why, bytes) = FoundAs(record);
        return bytes == null ? Unread($"The evidence record of that go is {presence}. {why}") : new AppOutcome<AppObservation>(AppObservation.Read(new UTF8Encoding(false).GetString(bytes), invocation, scenario));
    });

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

    private static AppRefusal? Person(AppActor by) => by is { Role: AppActorRole.Owner, Fits: true } ? null
        : new AppRefusal(AppRefused.NotAllowed, "That is the person's to do, from a control of the window: nothing a worker, a driver or a scheduler says stands in for it. Nothing was changed.");

    /// <summary>Whether the person allowed pictures to be taken for the run, with where and when; null where not.</summary>
    public AppCaptureConsent? Capture
    {
        get
        {
            try { return Unusable() == null && Load().Index is { } index ? index.Capture : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException) { return null; }
        }
    }

    /// <summary>The person allows pictures to be taken for this run (or, with <paramref name="allowed"/> false, takes that back: what is kept already stays). Recorded in the list, with the control it was done from.</summary>
    public AppOutcome<string> AllowCapture(AppActor by, bool allowed = true) => Safely(() =>
    {
        if (Person(by) is { } not) return AppOutcome<string>.No(not);
        return Under(() =>
        {
            var (index, refusal) = Load();
            if (index == null) return AppOutcome<string>.No(refusal!);
            index.Capture = allowed ? new AppCaptureConsent(by.Surface ?? "", Now) : null;
            Save(index);
            return new AppOutcome<string>(run);
        });
    });

    /// <summary>
    /// The person removes something optional. Its entry stays, saying when and that it was removed, so that a
    /// record that names it still reads. A record a proof rests on is not removed this way: only with its run.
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
            if (artifact.Gone != null) return new AppOutcome<AppArtifact>(artifact);
            // The list says it is gone before the file goes: a stop between leaves a file the list no longer names, which clearing away removes.
            index.Artifacts[at] = artifact = artifact with { Gone = new AppArtifactGone(Now, AppPresence.Deleted) };
            Save(index);
            Quietly(() => File.Delete(KeptPath(artifact.Id)));
            return new AppOutcome<AppArtifact>(artifact);
        });
    });

    // ---------------------------------------------------------------- clearing away

    /// <summary>
    /// Clears away what a stop left behind, and what is optional and past its time. For the host when it opens a
    /// run again, and from time to time. It removes, each by its exact name and only inside the store's own
    /// folders: something staged and never kept that was staged longer ago than something staged is left
    /// (<see cref="AppArtifactLimits.StagingLifetime"/>); a file among what is kept that the list does not name, or
    /// names as removed; a list written and never put in place; and the contents of what is optional whose time is
    /// up, whose entry then says so. A link is never followed: where one has a name of the store's it is the name
    /// that is removed. Anything else found there is left as it is, and counted. Where the list can't be gone by,
    /// nothing among what is kept is touched.
    /// </summary>
    public AppOutcome<AppCleaned> Recover() => Safely(() =>
    {
        if (Unusable() is { } unusable) return AppOutcome<AppCleaned>.No(unusable);
        if (!Directory.Exists(Root)) return new AppOutcome<AppCleaned>(new AppCleaned(0, 0, 0, 0, 0));
        return Under(() =>
        {
            var (staged, unreferenced, temporary, expired, skipped) = (0, 0, 0, 0, 0);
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
            var (index, refusal) = Load();
            if (index == null) return AppOutcome<AppCleaned>.No(refusal!);
            // What is optional and past its time: the list says so first, then the contents go.
            var ended = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < index.Artifacts.Count; i++)
                if (index.Artifacts[i] is { Gone: null, Required: false, Expires: { } until } old && until <= now)
                {
                    index.Artifacts[i] = old with { Gone = new AppArtifactGone(now, AppPresence.Expired) };
                    ended.Add(old.Id);
                }
            if (ended.Count > 0) Save(index);
            expired = ended.Count;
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
            // A folder made for this run's store and never given its name: only its word is in it.
            if (Directory.Exists(runFolder) && !LinkedFolder(runFolder))
                foreach (var entry in Entries(runFolder))
                    if (entry is DirectoryInfo && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget == null && entry.Name.StartsWith(FolderName + ".", StringComparison.Ordinal)
                        && entry.Name.EndsWith(".tmp", StringComparison.Ordinal) && IsId(entry.Name[(FolderName.Length + 1)..^".tmp".Length]))
                        Quietly(() => { File.Delete(Path.Combine(entry.FullName, OfFile)); Directory.Delete(entry.FullName); });
            return new AppOutcome<AppCleaned>(new AppCleaned(staged, unreferenced, temporary, expired, skipped));
        });
    });
}
