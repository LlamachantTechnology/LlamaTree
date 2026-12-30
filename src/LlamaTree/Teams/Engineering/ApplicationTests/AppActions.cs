using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// Why a scenario, a trusted profile or a change to what is approved was refused, as a code a program can go by. A
/// file that isn't read at all is refused under the code its reader gives (a <see cref="FactProblem"/>).
/// </summary>
internal static class AppRefused
{
    // ---- what a scenario says ----
    /// <summary>The driver is none LlamaTree has.</summary>
    public const string UnknownDriver = "unknown_driver";
    /// <summary>The scenario says it drives one kind of thing and names a driver, or a profile, of another: a browser test never stands in for a desktop one.</summary>
    public const string KindMismatch = "kind_mismatch";
    /// <summary>The action is not one the scenario's driver has.</summary>
    public const string UnknownAction = "unknown_action";
    /// <summary>A step is given something its action doesn't take.</summary>
    public const string UnknownArgument = "unknown_argument";
    /// <summary>A step isn't given something its action needs.</summary>
    public const string MissingArgument = "missing_argument";
    /// <summary>Something a step is given is of the wrong sort, empty, too long, or holds a control character.</summary>
    public const string InvalidArgument = "invalid_argument";
    /// <summary>A time a step may take is not a whole number of seconds within the scenario's own.</summary>
    public const string InvalidDuration = "invalid_duration";
    /// <summary>A step expects something its driver can't look at.</summary>
    public const string UnknownExpectation = "unknown_expectation";
    /// <summary>What a step expects is not written as that expectation is: a status that is none, a list with no order said, two ways of comparing at once.</summary>
    public const string InvalidExpectation = "invalid_expectation";
    /// <summary>A path is not written as one: it doesn't begin with "/", is too long, has a space, a "#" or a character that isn't ASCII in it, or is percent-encoded wrongly or more times over than is read.</summary>
    public const string InvalidPath = "invalid_path";
    /// <summary>A path leads out of what it is given to: a backslash, a "." or ".." part, a control character, or any of those percent-encoded.</summary>
    public const string PathEscapes = "path_escapes";
    /// <summary>An address of somewhere else: a scheme and a host, or "//host".</summary>
    public const string ExternalUrl = "external_url";
    /// <summary>Something that would be run as a script: "javascript:", "vbscript:" or "data:" where an address would be read (the start of a path, or of a name or value in its query), a property that holds code.</summary>
    public const string Script = "script";
    /// <summary>Something an inspector would evaluate: a selector, an XPath, an expression.</summary>
    public const string InspectorExpression = "inspector_expression";
    /// <summary>A command line, a shell or a program named by the scenario.</summary>
    public const string Shell = "shell";
    /// <summary>A query for a database.</summary>
    public const string Sql = "sql";
    /// <summary>
    /// Something written to be filled in where nothing fills it in. A substitution is recognised in two places only,
    /// and only as a whole "{name}": one whole part of a scenario's path, where it stands for the value an earlier
    /// step captured under that name, and a profile's command, where it stands for one of the values the host gives
    /// (<see cref="AppPlaceholder"/>). Refused under this: a path with a brace, "{{", "${", "$(" or "%NAME%" in it
    /// that is no such part, a "{name}" part no earlier step captured, and an expectation compared with something
    /// captured that nothing captured; and, in a profile's command, a whole "{word}" that is none of the host's.
    /// Everywhere else (a body, a value typed, a text expected, the rest of an argument of a program) such a text
    /// is the text it is, kept and sent as written.
    /// </summary>
    public const string UndeclaredSubstitution = "undeclared_substitution";
    /// <summary>A value an earlier step captured can't be one part of a path: it is no text or number, is empty or too long, or holds "/", "\", "?", "#", "%", "..", a brace or a control character. It came from the application under test and is never made to fit.</summary>
    public const string CapturedValue = "captured_value";
    /// <summary>A text of the scenario, or a reason given with it, holds a character that is not seen or that changes how what is beside it reads, by what Unicode says of it (<see cref="AppText.Unseen(int)"/>): a format or a control character, one of private use or not assigned, one that is ignored by default, or a letter drawn as nothing. What a person approves is what they read.</summary>
    public const string HiddenCharacter = "hidden_character";
    /// <summary>A name or a text of the scenario (a resource's name and a path as it reads once decoded among them), a reason given with it, the name of the example it explains, or an argument of a profile's command has the shape of a credential someone was issued (<see cref="AppSecrets.Known"/>). It is not kept: what is approved is kept and shown in clear. A password a sign-in sends is no such thing: it is kept, and masked where it is shown.</summary>
    public const string Secret = "secret";

    // ---- what the trusted profiles say ----
    /// <summary>The place is inside the repository or a worktree, or one of them is inside it.</summary>
    public const string Misplaced = "misplaced";
    public const string UnknownProfile = "unknown_profile", UnknownFixture = "unknown_fixture";
    /// <summary>The profile, driver or fixture is known, and not in the version the scenario says.</summary>
    public const string UnknownVersion = "unknown_version";
    /// <summary>The profile doesn't start the application for that driver.</summary>
    public const string DriverNotOffered = "driver_not_offered";
    /// <summary>The profile can't be started from that fixture.</summary>
    public const string FixtureNotOffered = "fixture_not_offered";
    /// <summary>The scenario names its resources and leaves out one its profile or driver needs to itself.</summary>
    public const string ResourceMissing = "resource_missing";
    /// <summary>What is started is not one file said by its full path on this machine (with the digest of its contents) or by a path inside the copy: a bare name, a path on another machine, one with a "." or ".." part or a part ending in a point or a space, one inside the copy or the store when it has to be outside, or one that isn't there.</summary>
    public const string LaunchTarget = "launch_target";
    /// <summary>The scenario doesn't say which versions it runs with, so nothing says what would be started.</summary>
    public const string NotPinned = "not_pinned";
    /// <summary>The host didn't give a value for something a profile's command leaves to it.</summary>
    public const string UnresolvedPlaceholder = "unresolved_placeholder";
    /// <summary>What is kept is no longer what was kept: a file changed, went, or doesn't come to its digest.</summary>
    public const string ChangedSinceKept = "changed_since_kept";
    /// <summary>The profile, driver or fixture a scenario was approved with is not what the trusted store holds under that version now.</summary>
    public const string EnvironmentChanged = "environment_changed";
    public const string Unreadable = "unreadable";

    // ---- changing what is approved ----
    /// <summary>Whoever asked may not do that: a writer accepting a change, anyone but the owner or a test designer approving, anyone but the owner making a required scenario optional or replacing what the owner approved.</summary>
    public const string NotAllowed = "not_allowed";
    /// <summary>Whoever proposed a change is asked to approve it.</summary>
    public const string SameReviewer = "same_reviewer";
    public const string ReasonRequired = "reason_required";
    /// <summary>The change was written against a version that is no longer the approved one.</summary>
    public const string StaleEditor = "stale_editor";
    /// <summary>The version is not the one after the approved one.</summary>
    public const string StaleVersion = "stale_version";
    /// <summary>The approval is of other content than what it is given for: the identity the approver was shown (the scenario and what it runs with) is not what approving now would keep.</summary>
    public const string ApprovalMismatch = "approval_mismatch";
    public const string UnknownProposal = "unknown_proposal", UnknownScenario = "unknown_scenario", UnknownExample = "unknown_example";
    /// <summary>The name is another scenario's of the same collection but for its capitals.</summary>
    public const string NameCollision = "name_collision";
    /// <summary>The collection is not one this reader is given.</summary>
    public const string Withheld = "withheld";
    /// <summary>That version is there already. Nothing kept is written over.</summary>
    public const string AlreadyThere = "already_there";
    public const string Busy = "busy", TooMany = "too_many";
    /// <summary>The change asks less than the version before it, or something else in its place, and the approval doesn't say it was given knowing that.</summary>
    public const string Weakens = "weakens";
    /// <summary>An approval of this scenario was given and is waiting for the run to record it. It is completed or abandoned before another is given.</summary>
    public const string ApprovalPending = "approval_pending";
    /// <summary>The store holds a scenario, or a version of one, that the run it belongs to never approved. It is not run and not judged by; reconciling sets it aside.</summary>
    public const string UnapprovedForRun = "unapproved_for_run";
    /// <summary>The run approved a scenario in a version the store doesn't hold, or holds with other content or another approval. The run's record is what counts: nothing else is used in its place.</summary>
    public const string NotAsRecorded = "not_as_recorded";
    /// <summary>The reading of the run that was given is older than one the store has already acted on: nothing is done on it.</summary>
    public const string StaleRecord = "stale_record";
    /// <summary>The run's side of the record does not say what the scenario was approved to run with, so nothing but the store's own files would say it: it is not run.</summary>
    public const string IdentityNotRecorded = "identity_not_recorded";
}

/// <summary>A refusal: the code (an <see cref="AppRefused"/> or a <see cref="FactProblem"/>) and why, in words.</summary>
internal sealed record AppRefusal(string Code, string Why);

/// <summary>What was asked for, or the code it was refused under and why in words. Never both.</summary>
internal sealed record AppOutcome<T>(T? Value, string? Code = null, string? Why = null) where T : class
{
    public static AppOutcome<T> No(string code, string why) => new(null, code, why);
    public static AppOutcome<T> No(AppRefusal refusal) => new(null, refusal.Code, refusal.Why);
}

/// <summary>How a text someone wrote (a reason, a name, a value) is shown to a person who has to decide on it, and which characters such a text may not hold.</summary>
/// <remarks>
/// <para>Which characters are refused is said by what Unicode says of them, not by a list of the ones someone
/// thought of. A code point is one nobody sees, or one that changes how what is beside it reads
/// (<see cref="Unseen(int)"/>), when</para>
/// <list type="bullet">
/// <item>its general category is Cf (a format character: the marks that turn the direction of text, the joiners
/// and spaces of no width, the soft hyphen, tag characters, and the few format characters that are drawn, such as
/// the Arabic number sign), Cc (a control character), Co (private use: what it is drawn as is the font's to say),
/// Cn (not assigned, the noncharacters among them) or Cs (half of a pair standing alone), as the runtime's own
/// tables say it (Unicode 16.0 in .NET 10; a code point a later Unicode assigns is refused until the runtime
/// knows it);</item>
/// <item>or it has the property Default_Ignorable_Code_Point (DerivedCoreProperties.txt of Unicode 16.0.0, the
/// ranges written out in <see cref="Ignorable"/>): the selectors of how a character is drawn, the Hangul fillers,
/// the joiner of marks, the Khmer vowels nobody writes, the Mongolian selectors and the shorthand controls among them;</item>
/// <item>or it is one of the few characters of other categories that are drawn as nothing where a letter or a
/// sign is expected (<see cref="Empty"/>): the empty Braille pattern, the Khitan filler, the musical notehead
/// that is none, and the character that stands for an object that is not there.</item>
/// </list>
/// <para>A tab, a line feed and a carriage return are control characters and are let be here: whether a text may
/// hold one is said where the text is taken (a name or a label may not, a reason and a value that is sent may).</para>
/// <para>What this does not see: a letter of one writing that looks like a letter of another (a Cyrillic "а" in
/// "admin"), two spellings of one letter (composed and decomposed), and the spaces that only look like the
/// ordinary one (<see cref="Blank"/>), which nothing refuses. They are told apart only where a text is shown
/// with its unseen and blank characters written out, and letters that look alike are not told apart at all.</para>
/// </remarks>
internal static class AppText
{
    /// <summary>
    /// <paramref name="text"/> for showing as plain text on one line: a line break or a tab becomes a space, and a
    /// control character, one that changes the direction text is read in, one that is not seen, one that is blank
    /// where a letter stands, and a space that only looks like the ordinary one (so that what is shown is not what
    /// was written) is written out as its number ("\u202E"), never left to act. A backslash is written twice, so
    /// that a text that holds the character and a text that holds its number spelled out are never shown alike.
    /// </summary>
    public static string Shown(string? text, int max = 2000)
    {
        var shown = new StringBuilder();
        text ??= "";
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (shown.Length >= max) return shown.Append('…').ToString();
            void Number(char x) => shown.Append("\\u").Append(((int)x).ToString("X4", CultureInfo.InvariantCulture));
            if (c is '\n' or '\r' or '\t') shown.Append(' ');
            else if (c == '\\') shown.Append("\\\\");
            else if (!char.IsSurrogate(c))
            {
                if (Unseen(c) || Blank(c)) Number(c);
                else shown.Append(c);
            }
            // Half of a pair standing alone is no character, and a tag character is one nobody sees: each half is written out.
            else if (!char.IsHighSurrogate(c) || i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1])) Number(c);
            else if (Unseen(char.ConvertToUtf32(c, text[i + 1]))) { Number(c); Number(text[++i]); }
            else shown.Append(c).Append(text[++i]);
        }
        return shown.ToString();
    }

    /// <summary>The code points with the property Default_Ignorable_Code_Point, as DerivedCoreProperties.txt of Unicode 16.0.0 lists them, each range by its first and last.</summary>
    private static readonly (int First, int Last)[] Ignorable =
    [
        (0x00AD, 0x00AD), (0x034F, 0x034F), (0x061C, 0x061C), (0x115F, 0x1160), (0x17B4, 0x17B5), (0x180B, 0x180F), (0x200B, 0x200F), (0x202A, 0x202E), (0x2060, 0x206F),
        (0x3164, 0x3164), (0xFE00, 0xFE0F), (0xFEFF, 0xFEFF), (0xFFA0, 0xFFA0), (0xFFF0, 0xFFF8), (0x1BCA0, 0x1BCA3), (0x1D173, 0x1D17A), (0xE0000, 0xE0FFF),
    ];

    /// <summary>Characters of other categories that are drawn as nothing where something is expected: the empty Braille pattern, the Khitan filler, the musical notehead that is none, the character that stands for an object.</summary>
    private static readonly int[] Empty = [0x2800, 0x16FE4, 0x1D159, 0xFFFC];

    /// <summary>
    /// Whether the code point <paramref name="point"/> is not seen where it stands, or changes how what is beside
    /// it reads: by its general category (Cf, Cc, Co, Cn, Cs), by the property Default_Ignorable_Code_Point, or as
    /// one of the few that are drawn as nothing (the remarks of the type say each). A tab and the two characters
    /// of a line break are among them, being control characters: <see cref="Hidden"/> lets those three be.
    /// </summary>
    public static bool Unseen(int point)
    {
        if (point is < 0 or > 0x10FFFF) return true;
        if (point < 0x7F) return point < 0x20;
        foreach (var (first, last) in Ignorable)
            if (point >= first && point <= last) return true;
        if (Array.IndexOf(Empty, point) >= 0) return true;
        return CharUnicodeInfo.GetUnicodeCategory(point) is UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate;
    }

    /// <summary>As <see cref="Unseen(int)"/>, of one UTF-16 unit: half of a pair is one, standing by itself.</summary>
    public static bool Unseen(char c) => Unseen((int)c);

    /// <summary>
    /// Whether <paramref name="c"/> is a space that is not the ordinary one, or a break of a line that is not the
    /// ordinary one: the space that does not break (U+00A0), the spaces of other widths (U+1680, U+2000 to U+200A,
    /// U+202F, U+205F, U+3000) and the separators of lines and paragraphs (U+2028, U+2029). Nothing refuses one: a
    /// text may hold it. It is written out where the text is shown, so that two texts that look alike are seen to differ.
    /// </summary>
    public static bool Blank(char c) => c is '\u00A0' or '\u1680' or >= '\u2000' and <= '\u200A' or '\u2028' or '\u2029' or '\u202F' or '\u205F' or '\u3000';

    /// <summary>Whether <paramref name="point"/> is one of the few unseen characters a text that is sent may hold, because writing needs them: the two joiners (U+200C, U+200D: Persian, and a picture made of several) and the selectors of how a character is drawn (U+FE00 to U+FE0F, U+E0100 to U+E01EF).</summary>
    private static bool Written(int point) => point is 0x200C or 0x200D or >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF;

    /// <summary>
    /// The first character of <paramref name="text"/> that is not seen (<see cref="Unseen(int)"/>, half of a pair
    /// standing alone among them), as its number ("U+202E"); null when there is none. A tab, a line feed and a
    /// carriage return are passed over: whether a text may hold one of those is said where the text is taken.
    /// </summary>
    /// <param name="sent">
    /// That the text is a value the scenario sends or expects back, and not a name, a label, an id, a reason or an
    /// argument of a program: then the joiners and selectors writing needs are let through, and are written out
    /// where the value is shown (<see cref="Shown"/>, <see cref="Json"/>). Everything else is refused there too.
    /// </param>
    public static string? Hidden(string? text, bool sent = false)
    {
        if (text == null) return null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\t' or '\n' or '\r') continue;
            if (!char.IsSurrogate(c))
            {
                if (Unseen(c) && !(sent && Written(c))) return "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture);
                continue;
            }
            if (!char.IsHighSurrogate(c) || i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1])) return "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture);
            if (char.ConvertToUtf32(c, text[++i]) is var point && Unseen(point) && !(sent && Written(point))) return "U+" + point.ToString("X5", CultureInfo.InvariantCulture);
        }
        return null;
    }

    /// <summary>
    /// <paramref name="json"/> (a JSON text) with every character of it that <see cref="Shown"/> would write out
    /// written as JSON's own escape ("\u200D"): the same JSON, saying the same values, with nothing in it that is
    /// not seen. For a value shown as it will be sent. (A backslash in a value is written twice by JSON already.)
    /// </summary>
    public static string? Json(string? json)
    {
        if (json == null || !json.Any(c => c > 0x7E || c < 0x20)) return json;
        var shown = new StringBuilder(json.Length + 16);
        for (var i = 0; i < json.Length; i++)
        {
            var c = json[i];
            void Number(char x) => shown.Append("\\u").Append(((int)x).ToString("X4", CultureInfo.InvariantCulture));
            if (c is '\n' or '\r' or '\t') shown.Append(c);   // between the values of a JSON text written on several lines
            else if (!char.IsSurrogate(c))
            {
                if (Unseen(c) || Blank(c)) Number(c);
                else shown.Append(c);
            }
            else if (!char.IsHighSurrogate(c) || i + 1 >= json.Length || !char.IsLowSurrogate(json[i + 1])) Number(c);
            else if (Unseen(char.ConvertToUtf32(c, json[i + 1]))) { Number(c); Number(json[++i]); }
            else shown.Append(c).Append(json[++i]);
        }
        return shown.ToString();
    }
}

/// <summary>
/// What a scenario or a profile may say of credentials, and how what it says is shown. Two things are told apart.
/// </summary>
/// <remarks>
/// <para>A text with the shape of a credential someone was issued (<see cref="Known"/>) is refused wherever it
/// stands: in a scenario's name, a step's, a resource's, a path, a value, a name of a field, a reason, an
/// example's name, an argument of a profile. Nothing that is approved needs one written into it, and what is
/// approved is kept and shown in clear. The shapes are the issued ones, each by the length and the alphabet it is
/// really issued in, so that a word that only begins as one ("sk-spinner-three-bounce-wrapper",
/// "xoxo-hugs-and-kisses") is a word; and a word that stands where a password would ("Password=required") is no
/// password.</para>
/// <para>Everything else is kept as written, because a scenario has to be able to say it: a sign-in that sends a
/// password, a validation that sends a short one and expects a refusal, an expected error text "token: expired", a
/// commit's id, a digest, a picture in base64. A text that stands under a name that says it is a secret
/// (<see cref="Named"/>) is masked wherever the store shows it (<see cref="View"/>): in its place stands
/// "(not shown #1)", numbered within the one thing that is shown (one change with its before and after, one
/// scenario), so that two values that are the same are seen to be the same and two that differ to differ.
/// Nothing in a mask comes from the value: outside that one view the number says nothing, and a value can't be
/// guessed from it. What is kept, and what is sent, is the value itself: the masking is of what a person is
/// shown, and the files of a collection hold the text in clear for anyone the account lets read them.</para>
/// <para>What is masked, exactly. Only a text: a number, true, false and null are shown as written, and so is
/// what a matcher says of a value without saying it ("type", "order", "count", "captured", "absent"). In what is
/// sent (a body): a text under such a name, the texts in a list or an object under one, the "value" of an object
/// that names itself so ({"name": "password", "value": …}), a text in a list after such a word, and each
/// parameter by such a name in a text that is form-encoded as a whole ("user=ada&amp;password=…", the first
/// among them) or that follows a "?". In what is expected: a field by such a name (its literal, its "equals",
/// its "items"), a header by such a name, a control's value by such an id, and the text of something found by
/// such a test id or name. A value typed into or set on something found by such a label, name or id. Nothing
/// that decides where a request goes is ever masked: a path is shown as written, and of its query only the value
/// of a parameter by such a name, up to the next "&amp;" and never across a "/"; a credential of a known shape
/// in a path is refused, not masked.</para>
/// <para>What this does not see, said plainly: a secret under a name that says nothing ("p", "field3", "value"
/// by itself) or says it in another language ("Passwort", "contraseña"); one in a sentence ("the password is …"),
/// in a JSON text inside a text, in a header or cookie line inside a text, or written as "name:password"; a
/// token that is one part of a path ("/reset/…"); a value typed into something found by a test id that says
/// nothing; and a credential of a shape not listed. The lists are what is known, not a promise.</para>
/// </remarks>
internal static partial class AppSecrets
{
    // ---------------------------------------------------------------- the shapes that are known
    // One list, and the only one here. The journal keeps a list of its own (JournalSecrets) and is to offer its
    // issued shapes and a way to ask of a text which it has: when it does, Shapes below is replaced by that, and
    // Known stays what everything here calls.

    private const RegexOptions Linear = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    /// <summary>One shape: what it is called, how it is found, and (where the pattern alone would take a word for one) what else has to hold of what was found.</summary>
    private sealed record Shape(string Kind, Regex Pattern, Func<string, Match, bool>? Holds = null);

    private const string Issued = "a token a provider issued, by how it begins and how long it is";

    private static readonly Regex Placeholder = new(@"^(?:required|optional|none|null|nil|empty|true|false|yes|no|redacted|hidden|masked|placeholder|x{3,}|\*+|\.{3,}|<.*>|\{.*\}|\[.*\]|\$\{?\w+\}?|%\w+%)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private const string ServerKey = "(?:Server|Data Source|Host|Addr|Address|Network Address|Initial Catalog|Database|DSN|User Id|Uid|User|Username|User Name)";

    private static readonly Shape[] Shapes =
    [
        new("a private key", new(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY|PuTTY-User-Key-File-[0-9]", Linear)),
        // Each by its real length and alphabet. No boundary is asked before one: "TOKEN_ghp_…" and "aws_AKIA…" hold one all the same.
        new(Issued, new(@"gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{40,}|glpat-[A-Za-z0-9_\-]{20,}|(?:AKIA|ASIA)[A-Z0-9]{16}"
            + @"|xox[abceoprs]-[0-9]{6,}-[A-Za-z0-9\-]{6,}|xoxd-[A-Za-z0-9%+/=_\-]{20,}|xapp-[0-9]+-[A-Za-z0-9]+-[0-9]+-[A-Za-z0-9]{16,}|hooks\.slack\.com/services/[A-Za-z0-9]+/[A-Za-z0-9]+/[A-Za-z0-9]{16,}"
            + @"|[sr]k_(?:live|test)_[A-Za-z0-9]{16,}|whsec_[A-Za-z0-9]{24,}|AIza[0-9A-Za-z_\-]{35}|ya29\.[A-Za-z0-9_\-]{20,}|GOCSPX-[A-Za-z0-9_\-]{20,}|npm_[A-Za-z0-9]{36}|hf_[A-Za-z0-9]{30,}"
            + @"|SG\.[A-Za-z0-9_\-]{20,}\.[A-Za-z0-9_\-]{20,}|dop_v1_[a-f0-9]{64}|pypi-AgE[A-Za-z0-9_\-]{50,}|dckr_pat_[A-Za-z0-9_\-]{20,}|shp(?:at|ca|pa|ss)_[a-fA-F0-9]{32}|hvs\.[A-Za-z0-9_\-]{24,}|AGE-SECRET-KEY-1[A-Z0-9]{58}"
            + @"|eyJ[A-Za-z0-9_\-]{8,}\.eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}", Linear)),
        // "sk-" begins words too (a class "sk-spinner-…", a slug "…-sk-2030-…"): a key is no part of a longer word, and is made of digits and letters of both cases.
        new(Issued, new(@"sk-(?<p>ant-|proj-|svcacct-|admin-)?(?<v>[A-Za-z0-9_\-]{20,})", Linear),
            (text, m) => (m.Index == 0 || !char.IsAsciiLetterOrDigit(text[m.Index - 1])) && (Mixed(m.Groups["v"].Value) || m.Groups["p"].Success && m.Groups["v"].Length >= 32)),
        // A number after the colon is a port or a time ("meet://12:30@noon"), not a password.
        new("an address with a name and a password in it", new(@"[A-Za-z][A-Za-z0-9+.\-]*://[^/\s:@?#]*:(?<pw>[^/\s@?#]+)@", Linear), (_, m) => !m.Groups["pw"].Value.All(char.IsAsciiDigit)),
        new("a connection string with its password or key", new(@"(?:^|;)\s*(?:AccountKey|SharedAccessKey|SharedAccessSignature)\s*=\s*[^;\s]{8,}", Linear | RegexOptions.IgnoreCase)),
        new("a connection string with its password or key", new(@"(?:^|;)\s*" + ServerKey + @"\s*=[^;]*;(?:[^;]*;)*\s*(?:Password|Pwd)\s*=\s*(?<pw>[^;]+)", Linear | RegexOptions.IgnoreCase), Said),
        new("a connection string with its password or key", new(@"(?:^|;)\s*(?:Password|Pwd)\s*=\s*(?<pw>[^;]+);(?:[^;]*;)*\s*" + ServerKey + @"\s*=", Linear | RegexOptions.IgnoreCase), Said),
        new("a connection string with its password or key", new(@"jdbc:[A-Za-z0-9]+:\S*[;?&](?:password|pwd)=(?<pw>[^;&\s]+)", Linear | RegexOptions.IgnoreCase), Said),
        new("an address signed for whoever holds it", new(@"[?&]sig=[A-Za-z0-9%+/=_\-]{20,}", Linear)),
        new("what a request is authorized by", new(@"\b[Bb]earer\s+(?<v>[A-Za-z0-9._~+/=\-]{24,})", Linear), (_, m) => m.Groups["v"].Value is var v && v.Any(char.IsAsciiDigit) && v.Any(char.IsAsciiLetter)),
        new("what a request is authorized by", new(@"\b[Bb]asic\s+(?<v>[A-Za-z0-9+/]{8,}={0,2})", Linear),
            (_, m) => m.Groups["v"].Value is var v && v.Length % 4 == 0 && v.Any(char.IsAsciiLetterLower) && (v.Any(c => char.IsAsciiDigit(c) || c is '+' or '/' or '=') || v.Skip(1).Any(char.IsAsciiLetterUpper))),
    ];

    /// <summary>Whether <paramref name="value"/> is made as an issued key is: of digits and of letters of both cases.</summary>
    private static bool Mixed(string value) => value.Any(char.IsAsciiDigit) && value.Any(char.IsAsciiLetterUpper) && value.Any(char.IsAsciiLetterLower);

    /// <summary>Whether what stands where a password would is one: not a word that says one is needed, and nothing left to be filled in.</summary>
    private static bool Said(string text, Match m) => !Placeholder.IsMatch(m.Groups["pw"].Value.Trim());

    /// <summary>
    /// What kind of issued credential <paramref name="text"/> has in it, in words ("a private key"), or null when
    /// it has none of the shapes that are known. Never the text.
    /// </summary>
    public static string? Known(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        foreach (var shape in Shapes)
            for (var m = shape.Pattern.Match(text); m.Success; m = m.NextMatch())
                if (shape.Holds == null || shape.Holds(text, m)) return shape.Kind;
        return null;
    }

    // ---------------------------------------------------------------- the names that say a secret

    [GeneratedRegex(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    /// <summary>Names that say it wherever they end a name, joined to what is before them or not ("newpassword", "X-Api-Key", "clientSecret").</summary>
    private static readonly string[] Ends = ["password", "passwd", "passcode", "passphrase", "secret", "token", "apikey", "privatekey", "credential", "sessionid", "authorization", "cookie"];
    /// <summary>Names short enough to end other words ("spin", "totp"): they say it as the whole name or as its last word ("pin", "loginPin").</summary>
    private static readonly string[] Alone = ["pwd", "pin", "otp", "jwt", "session"];
    /// <summary>Words that stand after such a name and leave it one ("passwordConfirm", "token_new").</summary>
    private static readonly string[] After = ["new", "old", "confirm", "confirmation", "current", "repeat", "again", "box", "textbox", "input", "field", "edit", "entry", "value", "text"];

    /// <summary>
    /// Whether <paramref name="name"/> (a field's name, a header's, a parameter's, a label, an id) says that what
    /// is under it is a secret.
    /// </summary>
    /// <remarks>
    /// One normalisation: the name is taken apart into its words (by capitals, "_", "-" and anything else that is
    /// no letter), digits are dropped, and the words are joined in lower case. It says a secret when that, or that
    /// without a final "s", ends in password, passwd, passcode, passphrase, secret, token, apikey, privatekey,
    /// credential, sessionid, authorization or cookie (so "newPassword", "old_password", "confirmpassword",
    /// "accesstoken", "refresh_token", "idToken", "clientsecret", "X-Api-Key", "Set-Cookie", "X-Session-Id",
    /// "passwords"); or when the whole of it, or its last word, is pwd, pin, otp, jwt or session; a word after it
    /// that only says which one (new, old, confirm, confirmation, current, repeat, again) is passed over. It is
    /// not "any word in the name": "tokenCount", "sortKey", "pass", "authorizationStatus" and "cookieBanner" say
    /// no secret, and what is under them is shown.
    /// </remarks>
    public static bool Named(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 200) return false;
        var words = Words().Matches(name).Select(w => w.Value.ToLowerInvariant()).ToList();
        while (words.Count > 1 && After.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        if (words.Count == 0) return false;
        static string One(string word) => word.Length > 1 && word[^1] == 's' ? word[..^1] : word;
        var whole = string.Concat(words);
        return Ends.Any(e => whole.EndsWith(e, StringComparison.Ordinal) || One(whole).EndsWith(e, StringComparison.Ordinal))
            || Alone.Contains(whole) || Alone.Contains(One(whole)) || Alone.Contains(words[^1]) || Alone.Contains(One(words[^1]));
    }

    // ---------------------------------------------------------------- what is shown

    /// <summary>As <see cref="View.Shown(string?)"/>, as one view of its own.</summary>
    public static string? Shown(string? json) => new View().Shown(json);

    /// <summary>As <see cref="View.Shown(AppSpec)"/>, as one view of its own.</summary>
    public static string Shown(AppSpec spec) => new View().Shown(spec);

    /// <summary>
    /// One thing that is shown to a person at once (a change with what it was and what it is, a scenario whole):
    /// within it each text that is not shown is numbered, the same text by the same number, in the order it is
    /// come to. The numbers are the view's own: another view begins again at 1, and nothing of a value is in them.
    /// </summary>
    public sealed class View
    {
        private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);

        private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        /// <summary>What a step says something on a page or in a window is found by: a name there that says a secret says the value typed into it, or its text, is one.</summary>
        private static readonly string[] Found = ["label", "name", "testId", "automationId"];
        /// <summary>How an object that is one pair names itself, and what it holds its value under.</summary>
        private static readonly string[] PairName = ["name", "key", "field", "header", "parameter", "param"], PairValue = ["value", "val", "content", "text"];
        private static readonly Regex Parameter = new(@"^[A-Za-z0-9_.\-\[\]%+]{1,100}$", RegexOptions.CultureInvariant);

        /// <summary>What stands where <paramref name="text"/> is not shown: "(not shown #n)", n being this view's number for that very text.</summary>
        public string Mask(string text)
        {
            if (!_numbers.TryGetValue(text, out var number)) _numbers[text] = number = _numbers.Count + 1;
            return $"(not shown #{number.ToString(CultureInfo.InvariantCulture)})";
        }

        /// <summary>
        /// <paramref name="json"/> (what a step is given, what it expects, or a whole step, as canonical JSON) as it
        /// is shown: every text that the remarks of <see cref="AppSecrets"/> say is masked, masked, and every
        /// character that is not seen written out (<see cref="AppText.Json"/>). It is still JSON. Null stays null.
        /// </summary>
        public string? Shown(string? json)
        {
            if (json == null) return null;
            JsonNode? node;
            try { node = JsonNode.Parse(json); }
            catch (JsonException) { return AppText.Shown(json); }
            return AppText.Json(Canonical.Text(node is JsonObject step ? Step(step) : Sent(node, false)));
        }

        /// <summary>
        /// The scenario as it is shown, as a JSON text (<see cref="AppSpec.ToJson"/>, with every step as
        /// <see cref="Shown(string?)"/> shows it: masked, and with what is not seen written out). For showing only:
        /// it is a text and no scenario, and reading it back gives another one than was approved.
        /// </summary>
        public string Shown(AppSpec spec)
        {
            var shown = spec.ToJson();
            if (shown["steps"] is JsonArray steps)
                for (var i = 0; i < steps.Count; i++)
                    if (steps[i] is JsonObject step) steps[i] = Step(step);
            return AppText.Json(shown.ToJsonString(Plain))!;
        }

        private static string? TextOf(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

        /// <summary>A step, what a step is given, or what it expects: its own names are the driver's and say nothing of secrets ("key" is the key that is pressed, "name" what is clicked); what is under each is looked at as what it is.</summary>
        private JsonObject Step(JsonObject step)
        {
            var secret = Found.Any(f => Named(TextOf(step[f])));
            var shown = new JsonObject();
            foreach (var (name, value) in step)
                shown[name] = name switch
                {
                    "body" => Sent(value, false),
                    "value" or "item" => TextOf(value) is { } text ? secret ? Mask(text) : Written(text) : value?.DeepClone(),
                    "path" => TextOf(value) is { } path ? Path(path) : value?.DeepClone(),
                    "expect" => value is JsonObject expect ? Step(expect) : value?.DeepClone(),
                    "json" => value is JsonObject fields ? Fields(fields) : value?.DeepClone(),
                    "headers" or "values" => value is JsonObject pairs ? Pairs(pairs) : value?.DeepClone(),
                    "visible" or "absent" => value is JsonArray targets ? Targets(targets) : value?.DeepClone(),
                    _ => value?.DeepClone(),
                };
            return shown;
        }

        /// <summary>What is sent as data: a text under a name that says a secret (or anywhere inside what is under one) is masked; nothing else is.</summary>
        private JsonNode? Sent(JsonNode? node, bool secret)
        {
            switch (node)
            {
                case JsonObject o:
                    var pair = PairName.Any(n => Named(TextOf(o[n])));
                    var shown = new JsonObject();
                    foreach (var (name, value) in o)
                        shown[name] = Sent(value, secret || Named(name) || pair && PairValue.Contains(name));
                    return shown;
                case JsonArray a:
                    var items = new JsonArray();
                    var after = false;
                    foreach (var item in a)
                    {
                        var text = TextOf(item);
                        items.Add(after && text != null ? Mask(text) : Sent(item, secret));
                        after = !secret && text is { Length: <= 40 } && Named(text);
                    }
                    return items;
                default:
                    return TextOf(node) is { } said ? secret ? Mask(said) : Written(said) : node?.DeepClone();
            }
        }

        /// <summary>The fields of a reply a step expects: a field by a name that says a secret has its literal, its "equals" and its "items" masked; what a matcher says without saying a value is shown as written.</summary>
        private JsonObject Fields(JsonObject fields)
        {
            JsonNode? Literal(JsonNode? value, bool secret) => TextOf(value) is { } text ? secret ? Mask(text) : Written(text) : value?.DeepClone();
            var shown = new JsonObject();
            foreach (var (field, expected) in fields)
            {
                var secret = field.Split('.').Any(Named);
                if (expected is not JsonObject matcher)
                {
                    shown[field] = Literal(expected, secret);
                    continue;
                }
                var said = new JsonObject();
                foreach (var (way, value) in matcher)
                    said[way] = way switch
                    {
                        "equals" => Literal(value, secret),
                        "items" when value is JsonArray items => new JsonArray([.. items.Select(i => Literal(i, secret))]),
                        "where" when value is JsonObject filter => new JsonObject(filter.Select(w => KeyValuePair.Create(w.Key, Literal(w.Value, secret || w.Key.Split('.').Any(Named))))),
                        _ => value?.DeepClone(),
                    };
                shown[field] = said;
            }
            return shown;
        }

        /// <summary>Names with the text each has to be (headers, the values of controls): masked under a name that says a secret.</summary>
        private JsonObject Pairs(JsonObject pairs) =>
            new(pairs.Select(p => KeyValuePair.Create(p.Key, TextOf(p.Value) is { } text ? Named(p.Key) ? Mask(text) : Written(text) : p.Value?.DeepClone())));

        /// <summary>Things looked for on a page: the text of one found by a test id or a name that says a secret is masked. What it is found by never is.</summary>
        private JsonArray Targets(JsonArray targets) =>
            new([.. targets.Select(t => t is not JsonObject target ? t?.DeepClone()
                : new JsonObject(target.Select(p => KeyValuePair.Create(p.Key, p.Key is "text" or "contains" && TextOf(p.Value) is { } text && (Named(TextOf(target["testId"])) || Named(TextOf(target["name"]))) ? Mask(text) : p.Value?.DeepClone()))))]);

        /// <summary>A path as it is shown: as written, but for the value of a parameter of its query by a name that says a secret, up to the next "&amp;" and never across a "/".</summary>
        private string Path(string path) => path.IndexOf('?') is >= 0 and var at ? path[..(at + 1)] + Parameters(path[(at + 1)..], path: true) : path;

        /// <summary>A text that is no secret by its name: shown as written, but for the parameters by such a name of a text that is form-encoded as a whole, or of what follows a "?" in it.</summary>
        private string Written(string text)
        {
            var from = text.IndexOf('?') is >= 0 and var at ? at + 1 : text.IndexOf('=') is > 0 and var eq && Parameter.IsMatch(text[..eq]) ? 0 : -1;
            return from < 0 ? text : text[..from] + Parameters(text[from..], path: false);
        }

        private string Parameters(string query, bool path)
        {
            var shown = new StringBuilder(query.Length);
            foreach (var (piece, i) in query.Split('&').Select((p, i) => (p, i)))
            {
                if (i > 0) shown.Append('&');
                var eq = piece.IndexOf('=');
                if (eq <= 0 || !Parameter.IsMatch(piece[..eq]) || !Named(Uri.UnescapeDataString(piece[..eq])))
                {
                    shown.Append(piece);
                    continue;
                }
                var value = piece[(eq + 1)..];
                var end = path && value.IndexOfAny(['/', '#']) is >= 0 and var cut ? cut : value.Length;
                shown.Append(piece, 0, eq + 1).Append(end == 0 ? "" : Mask(value[..end])).Append(value, end, value.Length - end);
            }
            return shown.ToString();
        }
    }
}

/// <summary>The drivers scenarios are written for. Each drives one kind of thing (<see cref="AppKind"/>), and none stands in for another.</summary>
internal static class AppDriverName
{
    public const string Http = "http", Browser = "browser", Desktop = "desktop";
}

/// <summary>What sort of thing an action is given.</summary>
internal static class AppArgumentType
{
    /// <summary>A path within the application's own origin (<see cref="AppPaths"/>).</summary>
    public const string Path = "path";
    /// <summary>A JSON object or list, sent as it is written.</summary>
    public const string Json = "json";
    /// <summary>Some words, with no control character in them.</summary>
    public const string Text = "text";
    /// <summary>A name (letters, digits, and . _ - between them): a test id, an automation id.</summary>
    public const string Name = "name";
    /// <summary>One of <see cref="AppActions.ClickRoles"/>.</summary>
    public const string Role = "role";
    /// <summary>One of <see cref="AppActions.Keys"/>.</summary>
    public const string Key = "key";
    /// <summary>A whole number of seconds, from 1 to the scenario's own.</summary>
    public const string Seconds = "seconds";
    /// <summary>An object of names, each with the field of the reply (<see cref="AppExpect.Field"/>) kept under it for later steps.</summary>
    public const string Captures = "captures";
}

/// <summary>One thing an action is given.</summary>
/// <param name="Type">An <see cref="AppArgumentType"/>.</param>
/// <param name="Max">The most characters of a text.</param>
internal sealed record AppArgument(string Name, string Type, bool Required = true, int Max = 0);

/// <summary>One thing a driver does.</summary>
/// <param name="Changes">Whether it may change what the application keeps. One that doesn't only looks, and may be done again; one that does is never done twice for one step.</param>
/// <param name="Either">Where the action is told what to act on in one of several ways: each list is one way, and exactly one of them is given, whole.</param>
internal sealed record AppAction(string Name, bool Changes, IReadOnlyList<AppArgument> Arguments, IReadOnlyList<IReadOnlyList<string>>? Either = null);

/// <summary>What sort of thing a step can expect.</summary>
internal static class AppExpectationType
{
    /// <summary>The reply's status: a whole number from 100 to 599.</summary>
    public const string Status = "status";
    /// <summary>Fields of the reply's JSON, each with what it has to be (<see cref="AppExpect"/>).</summary>
    public const string JsonFields = "jsonFields";
    /// <summary>Headers of the reply by name, each with the text it has to be.</summary>
    public const string Headers = "headers";
    /// <summary>Things on the page, each by role and name, by test id or by its text.</summary>
    public const string Targets = "targets";
    /// <summary>Controls by automation id, each with the text its value has to be.</summary>
    public const string Values = "values";
    /// <summary>Controls by automation id.</summary>
    public const string Names = "names";
}

/// <summary>One thing a driver can be asked to see.</summary>
/// <param name="Type">An <see cref="AppExpectationType"/>.</param>
/// <param name="Required">Whether every step of this driver that expects anything has to say it.</param>
internal sealed record AppExpectation(string Name, string Type, bool Required = false);

/// <summary>What one driver does and can be asked to see: all of it, and nothing else is taken.</summary>
internal sealed record AppDriverActions(string Driver, string Kind, IReadOnlyList<AppAction> Actions, IReadOnlyList<AppExpectation> Expectations);

/// <summary>One thing a scenario expects, as evidence has to name it (<see cref="AppAssertion.Step"/>, <see cref="AppAssertion.Id"/>) and with what it holds as expected.</summary>
internal sealed record AppExpected(string Step, string Id, string Expected);

/// <summary>
/// The actions and assertions scenarios are made of, by driver, and what holds a scenario to them. A step is only
/// ever one of these with what it is given checked by type: there is nothing here that takes a command line, a
/// script, a query, an address of somewhere else or an expression for an inspector, so no scenario can say one.
/// </summary>
/// <remarks>
/// <para>HTTP (<see cref="AppKind.Api"/>): <c>getJson</c> and <c>postJson</c>, each with a <c>path</c>; <c>postJson</c>
/// with the <c>body</c> it sends; either may <c>capture</c> fields of the reply under names. A step expects a
/// <c>status</c>, and may expect fields of the reply's <c>json</c> and <c>headers</c>.</para>
/// <para>Browser (<see cref="AppKind.Browser"/>): <c>navigate</c> to a path, <c>fill</c> a field found by its label (or
/// a test id), <c>click</c> something found by role and name (or a test id), <c>press</c> one of a closed list of
/// keys, <c>reload</c>, and <c>observe</c>, which only looks. A step expects things to be <c>visible</c> or
/// <c>absent</c>, each found by role and name, test id or text.</para>
/// <para>Desktop (<see cref="AppKind.Desktop"/>): <c>setValue</c>, <c>invoke</c> and <c>select</c>, each on a control
/// found by its automation id among those of the window LlamaTree started and owns (a scenario has no way to name
/// a window, a title, a process or a place on the screen), <c>reopen</c> and <c>observe</c>. A step expects
/// <c>values</c> of controls, and controls to be <c>visible</c> or <c>hidden</c>.</para>
/// <para>Every action may be given <c>timeoutSeconds</c> of its own, within the scenario's.</para>
/// <para>What a driver treats strictly as data. Everything a scenario says is a value and never a program, and a
/// driver that builds a selector, a pattern, a query or a command line out of one has made it one. So, for every
/// driver: a <c>fill</c>'s <c>value</c> and <c>label</c>, and a <c>click</c>'s <c>name</c>, are compared and typed
/// as the characters they are; a target's <c>name</c>, <c>text</c> and <c>contains</c> are matched literally
/// (never as a regular expression, and never by being put into a selector text); a desktop <c>value</c> and
/// <c>item</c> are set and compared as texts, and an automation id is looked up as a name, never as a path of
/// one; the whole JSON <c>body</c> is sent as it is written, with nothing filled into it; an expected header's
/// value is compared as a text; a path's query is sent as written; a captured value reaches a path only through
/// <see cref="AppPaths.Target"/>, and anything else only as the value compared (<see cref="AppExpect.Holds"/>);
/// and the reason given with a proposed change, which may hold line breaks or characters that change the direction
/// text is read in, is shown through <see cref="AppText.Shown"/> and never as markup.</para>
/// </remarks>
internal static class AppActions
{
    /// <summary>What a click may be of.</summary>
    public static readonly IReadOnlyList<string> ClickRoles = ["button", "link", "checkbox", "radio", "tab", "menuitem", "option", "switch"];

    /// <summary>What may be looked for on a page by role.</summary>
    public static readonly IReadOnlyList<string> SeenRoles =
    [
        "alert", "button", "cell", "checkbox", "columnheader", "combobox", "dialog", "form", "heading", "img", "link", "list", "listitem", "main", "menuitem",
        "navigation", "option", "radio", "region", "row", "rowheader", "status", "switch", "tab", "table", "tabpanel", "textbox",
    ];

    /// <summary>The keys a scenario may press. Nothing else is typed but through <c>fill</c>.</summary>
    public static readonly IReadOnlyList<string> Keys =
        ["Enter", "Tab", "Escape", "Space", "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight", "Backspace", "Delete", "Home", "End", "PageUp", "PageDown"];

    /// <summary>The longest label, name or text looked for, and the longest value typed.</summary>
    public const int MaxLabel = 200, MaxValue = 1000;
    /// <summary>The most things one step expects of one sort, the most a list may be said to hold, and the most parts a field's path has.</summary>
    public const int MaxTargets = 50, MaxCount = 10000, MaxFieldParts = 10;

    private static readonly AppArgument Timeout = new("timeoutSeconds", AppArgumentType.Seconds, Required: false);

    public static readonly IReadOnlyList<AppDriverActions> Drivers =
    [
        new(AppDriverName.Http, AppKind.Api,
        [
            new("getJson", false, [new("path", AppArgumentType.Path), new("capture", AppArgumentType.Captures, false), Timeout]),
            new("postJson", true, [new("path", AppArgumentType.Path), new("body", AppArgumentType.Json), new("capture", AppArgumentType.Captures, false), Timeout]),
        ],
        [new("status", AppExpectationType.Status, Required: true), new("json", AppExpectationType.JsonFields), new("headers", AppExpectationType.Headers)]),

        new(AppDriverName.Browser, AppKind.Browser,
        [
            new("navigate", false, [new("path", AppArgumentType.Path), Timeout]),
            new("fill", true, [new("label", AppArgumentType.Text, false, MaxLabel), new("testId", AppArgumentType.Name, false), new("value", AppArgumentType.Text, true, MaxValue), Timeout], [["label"], ["testId"]]),
            new("click", true, [new("role", AppArgumentType.Role, false), new("name", AppArgumentType.Text, false, MaxLabel), new("testId", AppArgumentType.Name, false), Timeout], [["role", "name"], ["testId"]]),
            new("press", true, [new("key", AppArgumentType.Key), Timeout]),
            new("reload", false, [Timeout]),
            new("observe", false, [Timeout]),
        ],
        [new("visible", AppExpectationType.Targets), new("absent", AppExpectationType.Targets)]),

        new(AppDriverName.Desktop, AppKind.Desktop,
        [
            new("setValue", true, [new("automationId", AppArgumentType.Name), new("value", AppArgumentType.Text, true, MaxValue), Timeout]),
            new("invoke", true, [new("automationId", AppArgumentType.Name), Timeout]),
            new("select", true, [new("automationId", AppArgumentType.Name), new("item", AppArgumentType.Text, true, MaxLabel), Timeout]),
            new("reopen", false, [Timeout]),
            new("observe", false, [Timeout]),
        ],
        [new("values", AppExpectationType.Values), new("visible", AppExpectationType.Names), new("hidden", AppExpectationType.Names)]),
    ];

    /// <summary>What the driver called <paramref name="driver"/> does; null when LlamaTree has no such driver.</summary>
    public static AppDriverActions? Of(string driver) => Drivers.FirstOrDefault(d => d.Driver == driver);

    /// <summary>
    /// The scenario written as <paramref name="json"/>, read strictly (<see cref="AppSpec.Read"/>: a newer version,
    /// a property twice, one this version doesn't have and a value left out are refused) and then held to its
    /// driver's actions (<see cref="Problem"/>); or the code it is refused under, and why.
    /// </summary>
    public static AppOutcome<AppSpec> Read(string? json)
    {
        var read = AppSpec.Read(json);
        if (read.Value is not { } spec) return AppOutcome<AppSpec>.No(read.Problem ?? FactProblem.Invalid, read.Why ?? "The scenario can't be read.");
        return Problem(spec) is { } refusal ? AppOutcome<AppSpec>.No(refusal) : new AppOutcome<AppSpec>(spec);
    }

    private static readonly Dictionary<string, string> Forbidden = new(StringComparer.OrdinalIgnoreCase)
    {
        ["selector"] = AppRefused.InspectorExpression, ["css"] = AppRefused.InspectorExpression, ["xpath"] = AppRefused.InspectorExpression, ["locator"] = AppRefused.InspectorExpression,
        ["eval"] = AppRefused.InspectorExpression, ["evaluate"] = AppRefused.InspectorExpression, ["expression"] = AppRefused.InspectorExpression,
        ["script"] = AppRefused.Script, ["javascript"] = AppRefused.Script, ["js"] = AppRefused.Script, ["code"] = AppRefused.Script, ["function"] = AppRefused.Script,
        ["sql"] = AppRefused.Sql, ["query"] = AppRefused.Sql, ["statement"] = AppRefused.Sql,
        ["command"] = AppRefused.Shell, ["commandLine"] = AppRefused.Shell, ["shell"] = AppRefused.Shell, ["exec"] = AppRefused.Shell, ["run"] = AppRefused.Shell, ["program"] = AppRefused.Shell,
        ["executable"] = AppRefused.Shell, ["args"] = AppRefused.Shell,
        ["url"] = AppRefused.ExternalUrl, ["href"] = AppRefused.ExternalUrl, ["origin"] = AppRefused.ExternalUrl, ["host"] = AppRefused.ExternalUrl, ["baseUrl"] = AppRefused.ExternalUrl,
    };

    /// <summary>
    /// The refusal for a property nothing here takes: under what it would have been, where its name says (a
    /// selector, a script, a query, a command, an address), and otherwise under <paramref name="otherwise"/>.
    /// </summary>
    public static AppRefusal Untaken(string where, string name, string otherwise)
    {
        var shown = name.Length > 80 ? name[..80] + "…" : name;
        return Forbidden.TryGetValue(name, out var code)
            ? new AppRefusal(code, $"{where}: \"{shown}\" is not something that is taken. Nothing is given a {What(code)} to run or to follow: only the typed actions of a driver, and what each is given.")
            : new AppRefusal(otherwise, $"{where}: \"{shown}\" is not part of it.");
    }

    private static string What(string code) => code switch
    {
        AppRefused.InspectorExpression => "selector or an expression for an inspector",
        AppRefused.Script => "script",
        AppRefused.Sql => "query for a database",
        AppRefused.Shell => "command line or a program",
        _ => "address of somewhere else",
    };

    /// <summary>
    /// What keeps <paramref name="spec"/> from being a scenario its driver can be given, as a refusal; null when
    /// every step is an action of that driver, given what that action takes and nothing else, and expects only
    /// what that driver can see.
    /// </summary>
    public static AppRefusal? Problem(AppSpec spec)
    {
        if (spec.Problem is { } whole) return new AppRefusal(FactProblem.Invalid, whole);
        if (Of(spec.Driver) is not { } driver)
            return new AppRefusal(AppRefused.UnknownDriver, $"\"{spec.Driver}\" is not a driver LlamaTree has ({string.Join(", ", Drivers.Select(d => d.Driver))}). A scenario is driven by one of those, and by no program of its own.");
        if (spec.Kind != null && spec.Kind != driver.Kind)
            return new AppRefusal(AppRefused.KindMismatch, $"The scenario says it drives a {spec.Kind}, and the {driver.Driver} driver drives a {driver.Kind}: one never stands in for the other.");
        var captured = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in spec.Steps)
        {
            var where = $"Step \"{step.Id}\"";
            if (driver.Actions.FirstOrDefault(a => a.Name == step.Action) is not { } action)
            {
                var elsewhere = Drivers.Where(d => d != driver && d.Actions.Any(a => a.Name == step.Action)).Select(d => d.Driver).ToList();
                return new AppRefusal(AppRefused.UnknownAction, $"{where}: \"{step.Action}\" is not something the {driver.Driver} driver does ({string.Join(", ", driver.Actions.Select(a => a.Name))})."
                    + (elsewhere.Count > 0 ? $" The {string.Join(" and the ", elsewhere)} driver does, and this scenario is not driven by it." : ""));
            }
            var made = new List<string>();
            using (var given = JsonDocument.Parse(step.Arguments))
                if (Given(spec, where, action, given.RootElement, captured, made) is { } refused) return refused;
            if (step.Expect != null)
            {
                using var expect = JsonDocument.Parse(step.Expect);
                if (Expects(driver, where, expect.RootElement, captured) is { } refused) return refused;
            }
            foreach (var name in made) captured.Add(name);
        }
        // What a person reads before approving is what is there: no text of a step, a name or a value, holds a character that is not seen.
        // A value that is sent or expected back may hold the joiners and selectors writing needs; they are written out where it is shown.
        foreach (var (where, text, name, sent) in Texts(spec))
            if (AppText.Hidden(text, sent && name != null) is { } hidden)
                return new AppRefusal(AppRefused.HiddenCharacter, $"{where} holds a character that is not seen or that changes how the text beside it reads ({hidden}). What is approved is what is read: write the text without it.");
        return null;
    }

    /// <summary>
    /// Every text a scenario's steps hold, with where it stands ("steps.ID.body.name", "steps.ID.expect.json.code"):
    /// each property's name (with no <c>Name</c>), and each value that is a text, with the name it is under where it
    /// has one. For what is asked of every text a person approves. <c>Sent</c> says the text is part of what the
    /// scenario sends or expects back as a value (a request's <c>body</c>, a <c>value</c> typed or set, the reply's
    /// <c>json</c>, a window's <c>values</c>), and not what something is found or named by.
    /// </summary>
    public static IEnumerable<(string Where, string Text, string? Name, bool Sent)> Texts(AppSpec spec)
    {
        var found = new List<(string, string, string?, bool)>();
        void Walk(string where, JsonElement e, string? name, bool sent, string[]? values)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var p in e.EnumerateObject())
                    {
                        found.Add((where, p.Name, null, sent));
                        Walk(where + "." + AppText.Shown(p.Name, 80), p.Value, p.Name, sent || values != null && values.Contains(p.Name), null);
                    }
                    break;
                case JsonValueKind.Array:
                    var i = 0;
                    foreach (var item in e.EnumerateArray()) Walk($"{where}[{i++}]", item, name, sent, null);
                    break;
                case JsonValueKind.String:
                    found.Add((where, e.GetString()!, name, sent));
                    break;
            }
        }
        foreach (var step in spec.Steps)
        {
            using (var given = JsonDocument.Parse(step.Arguments)) Walk("steps." + step.Id, given.RootElement, null, false, ["body", "value"]);
            if (step.Expect == null) continue;
            using var expect = JsonDocument.Parse(step.Expect);
            Walk($"steps.{step.Id}.expect", expect.RootElement, null, false, ["json", "values"]);
        }
        return found;
    }

    // ---------------------------------------------------------------- what a step is given

    private static AppRefusal? Given(AppSpec spec, string where, AppAction action, JsonElement given, HashSet<string> captured, List<string> made)
    {
        foreach (var p in given.EnumerateObject())
        {
            if (action.Arguments.FirstOrDefault(a => a.Name == p.Name) is not { } argument)
                return Untaken($"{where} ({action.Name})", p.Name, AppRefused.UnknownArgument);
            var what = $"{where}: \"{p.Name}\"";
            var refused = argument.Type switch
            {
                AppArgumentType.Path => p.Value.ValueKind == JsonValueKind.String ? AppPaths.Problem(p.Value.GetString()!, captured, what) : new AppRefusal(AppRefused.InvalidArgument, $"{what} is not a text."),
                AppArgumentType.Json => Body(what, p.Value),
                AppArgumentType.Text => Text(what, p.Value, argument.Max, AppRefused.InvalidArgument),
                AppArgumentType.Name => Name(what, p.Value, AppRefused.InvalidArgument),
                AppArgumentType.Role => OneOf(what, p.Value, ClickRoles, "a role something is clicked by", AppRefused.InvalidArgument),
                AppArgumentType.Key => OneOf(what, p.Value, Keys, "a key a scenario may press", AppRefused.InvalidArgument),
                AppArgumentType.Seconds => Whole(p.Value) is { } seconds && seconds >= 1 && seconds <= spec.TimeoutSeconds ? null
                    : new AppRefusal(AppRefused.InvalidDuration, $"{what} is not a whole number of seconds from 1 to {spec.TimeoutSeconds}, which is what the whole scenario may take."),
                _ => Captures(what, p.Value, captured, made),
            };
            if (refused != null) return refused;
        }
        foreach (var argument in action.Arguments.Where(a => a.Required))
            if (!given.TryGetProperty(argument.Name, out _))
                return new AppRefusal(AppRefused.MissingArgument, $"{where}: {action.Name} needs \"{argument.Name}\", and it is not there.");
        if (action.Either is { } ways)
        {
            var whole = ways.Where(w => w.All(n => given.TryGetProperty(n, out _))).ToList();
            var said = ways.Where(w => w.Any(n => given.TryGetProperty(n, out _))).ToList();
            var how = string.Join(", or ", ways.Select(w => string.Join(" and ", w.Select(n => $"\"{n}\""))));
            if (whole.Count == 0) return new AppRefusal(AppRefused.MissingArgument, $"{where}: {action.Name} is told what to act on by {how}, and neither is there whole.");
            if (said.Count > 1) return new AppRefusal(AppRefused.InvalidArgument, $"{where}: {action.Name} is told what to act on in one way ({how}), not two: which of them is meant would be the driver's guess.");
        }
        return null;
    }

    private static int? Whole(JsonElement v) => AppExpect.Whole(v);

    private static AppRefusal? Text(string what, JsonElement v, int max, string code, bool empty = false)
    {
        if (v.ValueKind != JsonValueKind.String) return new AppRefusal(code, $"{what} is not a text.");
        var s = v.GetString()!;
        if (!empty && string.IsNullOrWhiteSpace(s)) return new AppRefusal(code, $"{what} is empty.");
        if (s.Length > max) return new AppRefusal(code, $"{what} is longer than {max} characters.");
        return s.Any(c => c < ' ' || c == 0x7f) ? new AppRefusal(code, $"{what} has a control character in it.") : null;
    }

    private static AppRefusal? Name(string what, JsonElement v, string code) =>
        v.ValueKind == JsonValueKind.String && FactRules.Name(v.GetString()) ? null : new AppRefusal(code, $"{what} is not a name (letters, digits, and . _ - between them).");

    private static AppRefusal? OneOf(string what, JsonElement v, IReadOnlyList<string> all, string a, string code) =>
        v.ValueKind == JsonValueKind.String && all.Contains(v.GetString()!) ? null : new AppRefusal(code, $"{what} is not {a} ({string.Join(", ", all)}).");

    /// <summary>What is sent: any JSON object or list, sent as it is written. Nothing in it is filled in, so nothing in it is read as something to fill in: "Hello {{name}}", "%Y%m%d" and a JSON text inside a text are the texts they are.</summary>
    private static AppRefusal? Body(string what, JsonElement v) =>
        v.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? null : new AppRefusal(AppRefused.InvalidArgument, $"{what} is not a JSON object or list.");

    /// <summary>A name a value is kept under for later steps: a letter, then letters, digits and "_", at most 50.</summary>
    public static bool CaptureName(string? name) => name is { Length: > 0 and <= 50 } && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static AppRefusal? Captures(string what, JsonElement v, HashSet<string> captured, List<string> made)
    {
        if (v.ValueKind != JsonValueKind.Object || !v.EnumerateObject().Any()) return new AppRefusal(AppRefused.InvalidArgument, $"{what} is not an object of names, each with the field of the reply that is kept under it.");
        foreach (var p in v.EnumerateObject())
        {
            if (!CaptureName(p.Name)) return new AppRefusal(AppRefused.InvalidArgument, $"{what}: \"{(p.Name.Length > 80 ? p.Name[..80] + "…" : p.Name)}\" is not a name a value is kept under (a letter, then letters, digits and _).");
            if (captured.Contains(p.Name) || made.Contains(p.Name)) return new AppRefusal(AppRefused.InvalidArgument, $"{what}: \"{p.Name}\" is kept by an earlier step already. A name stands for one value in a scenario.");
            if (p.Value.ValueKind != JsonValueKind.String || !AppExpect.FieldPath(p.Value.GetString())) return new AppRefusal(AppRefused.InvalidArgument, $"{what}: what is kept under \"{p.Name}\" is said as a field of the reply (\"id\", \"booking.id\").");
            made.Add(p.Name);
        }
        return null;
    }

    // ---------------------------------------------------------------- what a step expects

    private static AppRefusal? Expects(AppDriverActions driver, string where, JsonElement expect, HashSet<string> captured)
    {
        foreach (var p in expect.EnumerateObject())
        {
            if (driver.Expectations.FirstOrDefault(e => e.Name == p.Name) is not { } expectation)
                return Untaken($"{where}: what it expects", p.Name, AppRefused.UnknownExpectation);
            var what = $"{where}: the expected \"{p.Name}\"";
            var refused = expectation.Type switch
            {
                AppExpectationType.Status => Whole(p.Value) is >= 100 and <= 599 ? null : new AppRefusal(AppRefused.InvalidExpectation, $"{what} is not a status (a whole number from 100 to 599)."),
                AppExpectationType.JsonFields => Fields(what, p.Value, captured),
                AppExpectationType.Headers => Headers(what, p.Value),
                AppExpectationType.Targets => Targets(what, p.Value, counted: p.Name == "visible"),
                AppExpectationType.Values => Values(what, p.Value),
                _ => Names(what, p.Value),
            };
            if (refused != null) return refused;
        }
        if (!expect.EnumerateObject().Any()) return null;
        foreach (var required in driver.Expectations.Where(e => e.Required))
            if (!expect.TryGetProperty(required.Name, out _))
                return new AppRefusal(AppRefused.InvalidExpectation, $"{where}: a step of the {driver.Driver} driver that expects anything says the \"{required.Name}\" it expects. A reply that merely reads as JSON, or merely arrived, shows nothing.");
        return null;
    }

    private static AppRefusal No(string what, string why) => new(AppRefused.InvalidExpectation, $"{what} {why}");

    private static bool Scalar(JsonElement v) => v.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null;

    private static AppRefusal? Literal(string what, JsonElement v) =>
        Scalar(v) ? null : No(what, "is not a text, a number, true, false or null.");

    private static AppRefusal? Fields(string what, JsonElement v, HashSet<string> captured)
    {
        if (v.ValueKind != JsonValueKind.Object || !v.EnumerateObject().Any()) return No(what, "is not an object of fields, each with what it has to be.");
        foreach (var p in v.EnumerateObject())
        {
            var field = $"{what} field \"{(p.Name.Length > 80 ? p.Name[..80] + "…" : p.Name)}\"";
            if (!AppExpect.FieldPath(p.Name)) return No(field, $"is not a field of the reply: names of letters, digits, _ and -, with a point between one inside another, at most {MaxFieldParts} deep.");
            var refused = p.Value.ValueKind switch
            {
                JsonValueKind.Array => No(field, "is given a list. A list is expected by its \"items\" with the \"order\" said (\"exact\" or \"any\"), so that nothing is left to how a driver compares lists."),
                JsonValueKind.Object => Matcher(field, p.Value, captured),
                _ => Literal(field, p.Value),
            };
            if (refused != null) return refused;
        }
        return null;
    }

    private static readonly string[] Ways = ["absent", "equals", "captured", "items", "type"];

    private static AppRefusal? Matcher(string field, JsonElement m, HashSet<string> captured)
    {
        foreach (var p in m.EnumerateObject())
            if (!Ways.Contains(p.Name) && p.Name is not ("order" or "count" or "where")) return Untaken(field, p.Name, AppRefused.UnknownExpectation);
        var ways = Ways.Where(w => m.TryGetProperty(w, out _)).ToList();
        if (ways.Count != 1) return No(field, $"is compared in exactly one way ({string.Join(", ", Ways)}), and {(ways.Count == 0 ? "none" : "more than one")} is said.");
        bool Has(string name) => m.TryGetProperty(name, out _);
        var way = m.GetProperty(ways[0]);
        switch (ways[0])
        {
            case "absent":
                if (way.ValueKind != JsonValueKind.True || Has("order") || Has("count") || Has("where")) return No(field, "is expected not to be there by \"absent\": true, and nothing else.");
                return null;
            case "equals":
                if (Has("order") || Has("count") || Has("where")) return No(field, "is expected to equal one value, and nothing else is said with that.");
                return Literal(field, way);
            case "captured":
                if (Has("order") || Has("count") || Has("where")) return No(field, "is expected to be a captured value, and nothing else is said with that.");
                return Captured(field, way, captured);
            case "items":
                if (way.ValueKind != JsonValueKind.Array || way.GetArrayLength() > MaxCount) return No(field, "has \"items\" that are not a list.");
                if (!m.TryGetProperty("order", out var order) || order.ValueKind != JsonValueKind.String || order.GetString() is not (AppExpect.Exact or AppExpect.Any))
                    return No(field, "is a list expected by its items, and doesn't say their \"order\": \"exact\" (the same items in the same places) or \"any\" (the same items, each as often, in whatever order).");
                if (Has("count") || Has("where")) return No(field, "is expected by its items, which says how many there are already.");
                return way.EnumerateArray().Select(i => Literal(field + " item", i)).FirstOrDefault(r => r != null);
            default:
                if (way.ValueKind != JsonValueKind.String || !AppExpect.Types.Contains(way.GetString()!)) return No(field, $"has a \"type\" that is not one JSON has ({string.Join(", ", AppExpect.Types)}).");
                if (Has("order")) return No(field, "says an \"order\" with no \"items\".");
                if (Has("where") && !Has("count")) return No(field, "says which items are meant (\"where\") and not how many of them there have to be (\"count\").");
                if ((Has("count") || Has("where")) && way.GetString() != "array") return No(field, "says a \"count\", which only a list has.");
                if (Has("count") && Whole(m.GetProperty("count")) is not (>= 0 and <= MaxCount)) return No(field, $"has a \"count\" that is not a whole number from 0 to {MaxCount}.");
                if (m.TryGetProperty("where", out var filter))
                {
                    if (filter.ValueKind != JsonValueKind.Object || !filter.EnumerateObject().Any()) return No(field, "has a \"where\" that is not an object of fields of an item, each with the value it has to be.");
                    foreach (var f in filter.EnumerateObject())
                    {
                        if (!AppExpect.FieldPath(f.Name)) return No(field, "has a \"where\" that names something that is not a field.");
                        var refused = f.Value.ValueKind != JsonValueKind.Object ? Literal(field + " where", f.Value)
                            : f.Value.EnumerateObject().Count() == 1 && f.Value.TryGetProperty("captured", out var name) ? Captured(field + " where", name, captured)
                            : No(field, "has a \"where\" whose fields are each compared with one value, or with one captured (\"captured\").");
                        if (refused != null) return refused;
                    }
                }
                return null;
        }
    }

    private static AppRefusal? Captured(string what, JsonElement name, HashSet<string> captured) =>
        name.ValueKind == JsonValueKind.String && captured.Contains(name.GetString()!) ? null
        : new AppRefusal(AppRefused.UndeclaredSubstitution, $"{what} is compared with something captured that no earlier step captured. A name stands for a value only once a step before this one has kept it (\"capture\").");

    private static AppRefusal? Headers(string what, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object || !v.EnumerateObject().Any()) return No(what, "is not an object of header names, each with the text it has to be.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in v.EnumerateObject())
        {
            if (p.Name.Length is 0 or > 100 || !char.IsAsciiLetter(p.Name[0]) || !p.Name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return No(what, "names a header that is not one (letters, digits and -).");
            if (!seen.Add(p.Name)) return No(what, $"names the header {p.Name} twice: a header's name is the same in capitals or not.");
            if (Text($"{what} header {p.Name}", p.Value, MaxValue, AppRefused.InvalidExpectation) is { } refused) return refused;
        }
        return null;
    }

    private static AppRefusal? Targets(string what, JsonElement v, bool counted)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() is 0 or > MaxTargets) return No(what, $"is not a list of 1 to {MaxTargets} things on the page.");
        var n = 0;
        foreach (var t in v.EnumerateArray())
        {
            var target = $"{what} at {++n}";
            if (t.ValueKind != JsonValueKind.Object) return No(target, "is not an object that says what is looked for (a role and its name, a test id, a text).");
            foreach (var p in t.EnumerateObject())
            {
                var refused = p.Name switch
                {
                    "role" => OneOf($"{target}: \"role\"", p.Value, SeenRoles, "a role something is found on a page by", AppRefused.InvalidExpectation),
                    "name" or "text" or "contains" => Text($"{target}: \"{p.Name}\"", p.Value, p.Name == "name" ? MaxLabel : MaxValue, AppRefused.InvalidExpectation),
                    "testId" => Name($"{target}: \"testId\"", p.Value, AppRefused.InvalidExpectation),
                    "count" when counted => Whole(p.Value) is >= 0 and <= MaxCount ? null : No(target, $"has a \"count\" that is not a whole number from 0 to {MaxCount}."),
                    _ => Untaken(target, p.Name, AppRefused.UnknownExpectation),
                };
                if (refused != null) return refused;
            }
            bool Has(string name) => t.TryGetProperty(name, out _);
            if (!Has("role") && !Has("testId") && !Has("text") && !Has("contains")) return No(target, "says nothing to find it by: a role (and its name), a test id, or its text.");
            if (Has("name") && !Has("role")) return No(target, "says a name and no role: something is found by its role and the name it has under that role.");
            if (Has("text") && Has("contains")) return No(target, "says both the whole text and a part of it: one of the two.");
        }
        return null;
    }

    private static AppRefusal? Values(string what, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Object || !v.EnumerateObject().Any() || v.EnumerateObject().Count() > MaxTargets) return No(what, $"is not an object of 1 to {MaxTargets} automation ids, each with the text its value has to be.");
        foreach (var p in v.EnumerateObject())
        {
            if (!FactRules.Name(p.Name)) return No(what, "names a control by something that is not an automation id (a name: letters, digits, and . _ - between them).");
            if (Text($"{what} of {p.Name}", p.Value, MaxValue, AppRefused.InvalidExpectation, empty: true) is { } refused) return refused;
        }
        return null;
    }

    private static AppRefusal? Names(string what, JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() is 0 or > MaxTargets) return No(what, $"is not a list of 1 to {MaxTargets} automation ids.");
        var ids = v.EnumerateArray().Select(i => i.ValueKind == JsonValueKind.String ? i.GetString() : null).ToList();
        if (ids.Any(i => !FactRules.Name(i))) return No(what, "names a control by something that is not an automation id (a name: letters, digits, and . _ - between them).");
        return FactRules.Twice(ids!, i => i!) is { } twice ? No(what, $"names {twice} twice.") : null;
    }

    // ---------------------------------------------------------------- what evidence has to name

    /// <summary>
    /// Everything <paramref name="spec"/> expects, in the order a driver comes to it, each under the name evidence
    /// has to report it by exactly once: for HTTP "status", "header.NAME" (in lower case) and "json.FIELD", and
    /// "capture.NAME" for each value a step keeps (held when the field is there as a text or a number); for a
    /// browser "visible.N" and "absent.N", counted from 1 as written; for a desktop "value.ID", "visible.ID" and
    /// "hidden.ID". Empty for a scenario its driver can't be given.
    /// </summary>
    public static IReadOnlyList<AppExpected> Expected(AppSpec spec)
    {
        var all = new List<AppExpected>();
        if (Problem(spec) != null) return all;
        foreach (var step in spec.Steps)
        {
            using (var given = JsonDocument.Parse(step.Arguments))
                if (given.RootElement.TryGetProperty("capture", out var capture))
                    foreach (var c in capture.EnumerateObject()) all.Add(new AppExpected(step.Id, "capture." + c.Name, Canonical.Text(new System.Text.Json.Nodes.JsonObject { ["field"] = c.Value.GetString() })));
            if (step.Expect == null) continue;
            using var expect = JsonDocument.Parse(step.Expect);
            var e = expect.RootElement;
            if (spec.Driver == AppDriverName.Http)
            {
                if (e.TryGetProperty("status", out var status)) all.Add(new AppExpected(step.Id, "status", Canonical.Text(status)));
                if (e.TryGetProperty("headers", out var headers))
                    foreach (var h in headers.EnumerateObject().OrderBy(h => h.Name.ToLowerInvariant(), StringComparer.Ordinal)) all.Add(new AppExpected(step.Id, "header." + h.Name.ToLowerInvariant(), Canonical.Text(h.Value)));
                if (e.TryGetProperty("json", out var json))
                    foreach (var f in json.EnumerateObject()) all.Add(new AppExpected(step.Id, "json." + f.Name, Canonical.Text(f.Value)));
            }
            else if (spec.Driver == AppDriverName.Browser)
            {
                foreach (var list in new[] { "visible", "absent" })
                    if (e.TryGetProperty(list, out var targets))
                        all.AddRange(targets.EnumerateArray().Select((t, i) => new AppExpected(step.Id, $"{list}.{(i + 1).ToString(CultureInfo.InvariantCulture)}", Canonical.Text(t))));
            }
            else
            {
                if (e.TryGetProperty("values", out var values))
                    foreach (var v in values.EnumerateObject()) all.Add(new AppExpected(step.Id, "value." + v.Name, Canonical.Text(v.Value)));
                foreach (var list in new[] { "visible", "hidden" })
                    if (e.TryGetProperty(list, out var ids))
                        all.AddRange(ids.EnumerateArray().Select(i => new AppExpected(step.Id, $"{list}.{i.GetString()}", "true")));
            }
        }
        return all;
    }
}

//// <summary>
/// A path a scenario gives the HTTP driver or a browser: within the origin the application under test was started
/// on, which the host binds (for the booking sample <c>http://127.0.0.1:PORT</c>) and no scenario names. A path
/// begins with one "/", is ASCII with anything else percent-encoded, may have a query, and is refused when it could
/// be read as leading anywhere else, as written or once what is percent-encoded in it is read, and read again until
/// nothing in it is encoded any more (a path encoded more than <see cref="MaxRounds"/> times over is refused, never
/// passed half read).
/// <list type="bullet">
/// <item>The path itself (before the first "?" as written): no address with a scheme, no "//host", no backslash, no
/// "." or ".." part (also not with a parameter after it, "..;x"), no control character, no encoded "/" or "\". What
/// is percent-encoded is read as part of the path it was written in: an encoded "?" does not end the path, so
/// nothing hides behind one.</item>
/// <item>The query: the same, and no name or value in it may begin as an address does ("//host", "scheme:/",
/// "javascript:", "vbscript:", "data:"), nor hold "://" anywhere. This is a rule about what a scenario may say, not
/// a wall: an application that redirects is still followed by a browser, so a driver for a browser blocks every
/// other origin on the network itself, whatever the scenario says.</item>
/// <item>A scheme is looked for where one would be read: at the start of the path and of a query's names and values.
/// "/docs/typescript:intro" is a path.</item>
/// <item>Nothing written to be filled in later ("{{", "${", "$(", "%NAME%"). A part that is exactly "{name}" stands
/// for the value an earlier step captured under that name; it is the only thing filled in, and
/// <see cref="Target"/> is the only thing that fills it.</item>
/// </list>
/// </summary>
internal static class AppPaths
{
    /// <summary>The longest path, how many times over it may be percent-encoded, and the longest captured value a path is filled with.</summary>
    public const int Max = 2000, MaxRounds = 8, MaxCaptured = 200;

    private static readonly Regex Scheme = new(@"^[A-Za-z][A-Za-z0-9+.\-]*:", RegexOptions.CultureInvariant);
    private static readonly Regex Runs = new(@"^(javascript|vbscript|data):", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex Leads = new(@"^[A-Za-z][A-Za-z0-9+.\-]*:[/\\]", RegexOptions.CultureInvariant);
    private static readonly Regex Marks = new(@"\{\{|\}\}|\$\{|\$\(", RegexOptions.CultureInvariant);
    private static readonly Regex Unencoded = new(@"%(?![0-9A-Fa-f]{2})", RegexOptions.CultureInvariant);
    private static readonly Regex Named = new(@"%[A-Za-z_][A-Za-z0-9_]*%", RegexOptions.CultureInvariant);
    private static readonly UTF8Encoding Strict = new(false, true);

    /// <summary>Why <paramref name="path"/> is not one a driver is given, as a refusal; null when it is. <paramref name="captured"/>: the names earlier steps captured (none when null).</summary>
    public static AppRefusal? Problem(string path, IReadOnlySet<string>? captured = null, string what = "The path")
    {
        AppRefusal No(string code, string why) => new(code, $"{what} {why}");
        if (path.Length is 0 or > Max) return No(AppRefused.InvalidPath, $"is empty or longer than {Max} characters.");
        if (path.Any(c => c < ' ' || c == 0x7f)) return No(AppRefused.PathEscapes, "has a control character in it.");
        if (Runs.IsMatch(path)) return No(AppRefused.Script, "is something a page would run. Nothing a scenario says is run as a script, in a page or anywhere else.");
        if (Scheme.IsMatch(path)) return No(AppRefused.ExternalUrl, "is an address with a scheme. A scenario says a path only, within the origin the application was started on: where that is, is the host's to say.");
        if (path.StartsWith("//", StringComparison.Ordinal) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith(@"/\", StringComparison.Ordinal) || path.StartsWith(@"\/", StringComparison.Ordinal))
            return No(AppRefused.ExternalUrl, "begins as the name of another host would (\"//host\").");
        if (path.Contains('\\')) return No(AppRefused.PathEscapes, "has a backslash in it, which some servers and browsers read as \"/\".");
        if (path[0] != '/') return No(AppRefused.InvalidPath, "doesn't begin with \"/\": it is said from the top of the application's own origin.");
        if (path.Contains('#')) return No(AppRefused.InvalidPath, "has a \"#\" in it: what follows one is never sent.");
        if (path.Any(c => c == ' ' || c > 0x7e)) return No(AppRefused.InvalidPath, "has a space or a character that isn't ASCII in it: those are written percent-encoded.");
        if (Marks.Match(path) is { Success: true } found) return Undeclared(what, found.Value);
        if (path.Contains("%7b", StringComparison.OrdinalIgnoreCase) || path.Contains("%7d", StringComparison.OrdinalIgnoreCase)) return Undeclared(what, "an encoded brace");
        // What stands for a captured value is one whole part of the path, and nothing else has a brace in it.
        var at = path.IndexOf('?');
        var (own, query) = at < 0 ? (path, "") : (path[..at], path[at..]);
        foreach (var part in own.Split('/'))
        {
            if (part.Length > 2 && part[0] == '{' && part[^1] == '}' && AppActions.CaptureName(part[1..^1]))
            {
                if (captured == null || !captured.Contains(part[1..^1])) return Undeclared(what, part);
            }
            else if (part.Contains('{') || part.Contains('}')) return Undeclared(what, part.Length > 80 ? part[..80] + "…" : part);
        }
        if (query.Contains('{') || query.Contains('}')) return Undeclared(what, "a brace in the query");
        if ((Shape(own, false) ?? Asked(query, false)) is { } raw) return No(raw.Code, raw.Why);
        if (Unencoded.IsMatch(path))
            return Named.Match(path) is { Success: true } named ? Undeclared(what, named.Value) : No(AppRefused.InvalidPath, "is not percent-encoded as a path is (\"%\" and two hexadecimal digits).");
        // What is percent-encoded is read, and read again until nothing more is: a path that only leads elsewhere once decoded leads elsewhere. The
        // path and the query are each read as what they were written as, so an encoded "?" stays in the path and hides nothing after it.
        for (var round = 0; own.Contains('%') || query.Contains('%'); round++)
        {
            if ((own + query).Contains("%2f", StringComparison.OrdinalIgnoreCase) || (own + query).Contains("%5c", StringComparison.OrdinalIgnoreCase))
                return No(AppRefused.PathEscapes, "has an encoded \"/\" or \"\\\" in it, which is one part of a path to some readers and two to others.");
            if (Decoded(own) is not { } path2 || Decoded(query) is not { } query2) return No(AppRefused.InvalidPath, "has something percent-encoded in it that is not UTF-8.");
            // Nothing in it reads as encoded any more: a "%" left is a plain one.
            if (path2 == own && query2 == query) break;
            if (round == MaxRounds) return No(AppRefused.InvalidPath, $"is percent-encoded more than {MaxRounds} times over. It is not passed on half read.");
            if ((Shape(path2, true) ?? Asked(query2, true)) is { } inside) return No(inside.Code, inside.Why);
            if (Marks.Match(path2 + query2) is { Success: true } hidden) return Undeclared(what, hidden.Value);
            if ((path2 + query2).Contains('{') && !path.Contains('{') || (path2 + query2).Contains('}') && !path.Contains('}')) return Undeclared(what, "an encoded brace");
            (own, query) = (path2, query2);
        }
        return null;
    }

    private static AppRefusal Undeclared(string what, string found) =>
        new(AppRefused.UndeclaredSubstitution, $"{what} holds \"{found}\", which is written to be filled in later. Only a name an earlier step captured stands for something, as one whole part of a path (\"/bookings/{{id}}\").");

    private static (string Code, string Why)? Anywhere(string form, string once)
    {
        if (form.Any(c => c < ' ' || c == 0x7f)) return (AppRefused.PathEscapes, $"has a control character in it{once}.");
        if (form.Contains('\\')) return (AppRefused.PathEscapes, $"has a backslash in it{once}.");
        if (form.Contains("://", StringComparison.Ordinal)) return (AppRefused.ExternalUrl, $"reads as an address of another host{once}.");
        // A letter or digit of any writing is a name; anything else beyond ASCII (a full-width point or slash) is taken by some readers for the ASCII one.
        if (form.Any(c => c > 0x7e && !char.IsLetterOrDigit(c) && char.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)))
            return (AppRefused.PathEscapes, $"has a character that is neither ASCII nor a letter or digit{once}, which some readers take for a point or a slash.");
        return null;
    }

    /// <summary>What the path itself may not be, as written or (<paramref name="read"/>) once what is percent-encoded in it is read. All of it is path: a "?" that was written encoded ends nothing.</summary>
    private static (string Code, string Why)? Shape(string form, bool read)
    {
        var once = read ? ", once what is percent-encoded in it is read" : "";
        if (Anywhere(form, once) is { } anywhere) return anywhere;
        if (form.StartsWith("//", StringComparison.Ordinal)) return (AppRefused.ExternalUrl, $"reads as an address of another host{once}.");
        // A part's parameters (";x") are no part of its name to the servers that take them: "..;x" is "..".
        if (form.Split('/', '?', '#').Any(p => p.Split(';')[0] is "." or "..")) return (AppRefused.PathEscapes, $"has a \".\" or \"..\" part{once}: it would leave the place it names.");
        return null;
    }

    /// <summary>What a query may not be: as <see cref="Shape"/>, and no name or value in it begins as an address or a script does.</summary>
    private static (string Code, string Why)? Asked(string query, bool read)
    {
        var once = read ? ", once what is percent-encoded in it is read" : "";
        if (query.Length == 0) return null;
        if (Anywhere(query, once) is { } anywhere) return anywhere;
        foreach (var said in query[1..].Split('&', '=', ';', '?', '#').Select(s => s.TrimStart(' ', '+')))
        {
            if (Runs.IsMatch(said)) return (AppRefused.Script, $"has in its query something a page would run{once}.");
            if (said.StartsWith("//", StringComparison.Ordinal) || Leads.IsMatch(said)) return (AppRefused.ExternalUrl, $"has in its query the address of another host{once}.");
        }
        return null;
    }

    /// <summary><paramref name="text"/> with what is percent-encoded in it read as UTF-8, a "%" that begins no encoded character left as it is; null when something in it is not encoded as UTF-8.</summary>
    private static string? Decoded(string text)
    {
        static bool Encoded(string t, int i) => t[i] == '%' && i + 2 < t.Length && char.IsAsciiHexDigit(t[i + 1]) && char.IsAsciiHexDigit(t[i + 2]);
        var read = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length;)
        {
            if (!Encoded(text, i))
            {
                read.Append(text[i++]);
                continue;
            }
            var bytes = new List<byte>();
            for (; i < text.Length && Encoded(text, i); i += 3) bytes.Add(byte.Parse(text.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            try { read.Append(Strict.GetString([.. bytes])); }
            catch (ArgumentException) { return null; }
        }
        return read.ToString();
    }

    /// <summary>
    /// The one way a path becomes an address a driver goes to: <paramref name="path"/> held to
    /// <see cref="Problem"/>, each "{name}" part filled with the value captured under that name, and the whole set
    /// against <paramref name="origin"/>, which is the origin the host bound the application to and nothing a
    /// scenario or the application said.
    /// </summary>
    /// <remarks>
    /// A captured value comes from the reply of the application under test, so it is data and is never trusted to
    /// be a part of a path: it is a text or a number, at most <see cref="MaxCaptured"/> characters, and is refused
    /// (<see cref="AppRefused.CapturedValue"/>), not escaped into something surprising, when it is empty or holds
    /// "/", "\", "?", "#", "%", a brace, "..", or a control character. What is left is escaped as exactly one part
    /// (<see cref="Uri.EscapeDataString(string)"/>), the filled path is held to <see cref="Problem"/> again, and the
    /// address that comes of it has to be of the origin given, with as many parts as were written.
    /// </remarks>
    /// <param name="captured">What earlier steps kept, each as JSON (as <see cref="AppExpect.Holds"/> takes them).</param>
    public static AppOutcome<Uri> Target(Uri origin, string path, IReadOnlyDictionary<string, string>? captured = null)
    {
        static AppOutcome<Uri> No(string code, string why) => AppOutcome<Uri>.No(code, why);
        if (!origin.IsAbsoluteUri || origin.Scheme is not ("http" or "https") || origin.UserInfo.Length > 0 || origin.AbsolutePath != "/" || origin.Query.Length > 0 || origin.Fragment.Length > 0 || origin.Host.Length == 0)
            return No(FactProblem.Invalid, "The origin an application was started on is a scheme (http or https), a host and a port, and nothing else.");
        var names = captured == null ? null : new HashSet<string>(captured.Keys, StringComparer.Ordinal);
        if (Problem(path, names) is { } refused) return AppOutcome<Uri>.No(refused);
        var at = path.IndexOf('?');
        var parts = (at < 0 ? path : path[..at]).Split('/');
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0 || parts[i][0] != '{') continue;
            var name = parts[i][1..^1];
            string? value = null;
            try
            {
                using var kept = JsonDocument.Parse(captured![name]);
                value = kept.RootElement.ValueKind switch { JsonValueKind.String => kept.RootElement.GetString(), JsonValueKind.Number => Canonical.Number(kept.RootElement.GetRawText()), _ => null };
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException) { }   // a text that is no text: half of a pair of surrogates, say
            if (value == null) return No(AppRefused.CapturedValue, $"What was captured as \"{name}\" is not a text or a number, so it is no part of a path.");
            if (value.Where((c, at) => char.IsSurrogate(c) && !(char.IsHighSurrogate(c) && at + 1 < value.Length && char.IsLowSurrogate(value[at + 1])) && !(char.IsLowSurrogate(c) && at > 0 && char.IsHighSurrogate(value[at - 1]))).Any())
                return No(AppRefused.CapturedValue, $"What was captured as \"{name}\" is not text that can be written in an address.");
            if (value.Length is 0 or > MaxCaptured) return No(AppRefused.CapturedValue, $"What was captured as \"{name}\" is empty or longer than {MaxCaptured} characters, so it is no part of a path.");
            if (value.IndexOfAny(['/', '\\', '?', '#', '%', '{', '}']) >= 0 || value.Contains("..", StringComparison.Ordinal) || value == "." || value.Any(c => c < ' ' || c == 0x7f || char.IsControl(c)))
                return No(AppRefused.CapturedValue, $"What was captured as \"{name}\" holds something that would be read as more than one part of a path, or as leading out of it. It came from the application under test, and is not made to fit.");
            parts[i] = Uri.EscapeDataString(value);
        }
        var filled = string.Join('/', parts) + (at < 0 ? "" : path[at..]);
        if (Problem(filled) is { } after) return AppOutcome<Uri>.No(AppRefused.CapturedValue, "Filled in with what was captured, the path is no longer one a driver is given: " + after.Why);
        if (!Uri.TryCreate(origin, filled, out var target) || target.Scheme != origin.Scheme || target.Host != origin.Host || target.Port != origin.Port || target.UserInfo.Length > 0
            || target.AbsolutePath.Split('/').Length != parts.Length)
            return No(AppRefused.PathEscapes, "The path does not come to an address of the origin the application was started on, part for part.");
        return new AppOutcome<Uri>(target);
    }
}

// <summary>
/// How what was seen is compared with what a scenario expects of a field of JSON, said once so that no driver and
/// no judge compares in a way of its own.
/// <list type="bullet">
/// <item>A field is named from the top of the reply, a point between one object and the one inside it ("booking.id").
/// A point always parts two names: a property whose own name has a point in it ("a.b" as one name), or anything but
/// letters, digits, "_" and "-", can't be named, and neither can an item of a list by its place (a list is expected
/// by its items, or by how many of them have given fields). A reply that can only be told apart by such a property
/// is not something a scenario can expect, and is to be said so, not approximated.</item>
/// <item>A whole number (a status, a count) is one however it is written: 1, 1.0 and 1e0 are the count 1, for
/// whoever reads a scenario and whoever compares with it alike (<see cref="Whole"/>).</item>
/// <item>Missing is not null. A field that isn't there holds only <c>{"absent": true}</c>; a field that is there
/// as null holds <c>null</c> and <c>{"type": "null"}</c>, and is not absent.</item>
/// <item>A value written plainly (a text, a number, true, false, null) is expected exactly, and its sort is part of
/// it: the text "1" is not the number 1, and true is not "true".</item>
/// <item>Texts are compared character for character: nothing is trimmed and capitals count.</item>
/// <item>Numbers are compared by their digits in the canonical form (<see cref="Canonical.Number(string)"/>), never
/// through a rounded form: 1, 1.0 and 1e0 are the same number, 0.1 and 0.10000000000000001 are not. A number that
/// can't be kept exactly (more than <see cref="Canonical.MaxDigits"/> digits) equals nothing.</item>
/// <item>A list is expected by <c>{"items": […], "order": "exact"}</c> (the same values in the same places) or
/// <c>"order": "any"</c> (the same values, each as often, in whatever order); never by a list written plainly, so
/// the order always is said. Its length alone by <c>{"type": "array", "count": N}</c>, and how many of its items
/// have given fields by adding <c>"where"</c>.</item>
/// <item><c>{"type": T}</c> holds for any value of that sort: string, number, boolean, null, object, array.</item>
/// <item><c>{"captured": "name"}</c> holds for the value an earlier step kept under that name, compared as above.</item>
/// </list>
/// </summary>
internal static class AppExpect
{
    public const string Exact = "exact", Any = "any";

    public static readonly IReadOnlyList<string> Types = ["string", "number", "boolean", "null", "object", "array"];

    /// <summary>
    /// The whole number <paramref name="value"/> is, however it is written (1, 1.0, 1e0); null when it is no number
    /// or not a whole one. The one definition: what reads a scenario and what compares with it both go by this.
    /// </summary>
    public static int? Whole(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var d) && d == decimal.Truncate(d) && d is >= int.MinValue and <= int.MaxValue ? (int)d : null;

    /// <summary>Whether <paramref name="path"/> names a field: names of letters, digits, "_" and "-", a point between one inside another.</summary>
    public static bool FieldPath(string? path) => path is { Length: > 0 and <= 400 } && path.Split('.') is { Length: <= AppActions.MaxFieldParts } parts
        && parts.All(p => p.Length is > 0 and <= 100 && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'));

    /// <summary>The field of <paramref name="reply"/> at <paramref name="path"/>; null when it is not there (which a field that is there as null is not).</summary>
    public static JsonElement? Field(JsonElement reply, string path)
    {
        var at = reply;
        foreach (var part in path.Split('.'))
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(part, out at)) return null;
        return at;
    }

    /// <summary>The sort of JSON <paramref name="value"/> is, as a scenario names it.</summary>
    public static string TypeOf(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => "string", JsonValueKind.Number => "number", JsonValueKind.True or JsonValueKind.False => "boolean", JsonValueKind.Object => "object", JsonValueKind.Array => "array", _ => "null",
    };

    /// <summary>Whether two values written plainly are the same value. An object or a list is the same as nothing here.</summary>
    public static bool Same(JsonElement expected, JsonElement actual) => (expected.ValueKind, actual.ValueKind) switch
    {
        (JsonValueKind.String, JsonValueKind.String) => string.Equals(expected.GetString(), actual.GetString(), StringComparison.Ordinal),
        (JsonValueKind.Number, JsonValueKind.Number) => Canonical.Number(expected.GetRawText()) is { } number && number == Canonical.Number(actual.GetRawText()),
        (JsonValueKind.True, JsonValueKind.True) or (JsonValueKind.False, JsonValueKind.False) or (JsonValueKind.Null, JsonValueKind.Null) => true,
        _ => false,
    };

    /// <summary>
    /// Whether <paramref name="actual"/> (null for a field that isn't there) is what <paramref name="expected"/>
    /// says: a value written plainly, or one of the ways of comparing above. <paramref name="captured"/>: what
    /// earlier steps kept, each as JSON. Something expected in a way nothing here knows holds for nothing.
    /// </summary>
    public static bool Holds(JsonElement expected, JsonElement? actual, IReadOnlyDictionary<string, string>? captured = null)
    {
        if (expected.ValueKind == JsonValueKind.Array) return false;
        if (expected.ValueKind != JsonValueKind.Object) return actual is { } plain && Same(expected, plain);
        if (expected.TryGetProperty("absent", out var absent)) return absent.ValueKind == JsonValueKind.True && actual == null;
        if (actual is not { } seen) return false;
        if (expected.TryGetProperty("equals", out var equals)) return Same(equals, seen);
        if (expected.TryGetProperty("captured", out var name)) return Kept(name, captured, seen);
        if (expected.TryGetProperty("items", out var items))
        {
            if (seen.ValueKind != JsonValueKind.Array || items.ValueKind != JsonValueKind.Array || seen.GetArrayLength() != items.GetArrayLength() || !expected.TryGetProperty("order", out var order)) return false;
            var (want, have) = (items.EnumerateArray().ToList(), seen.EnumerateArray().ToList());
            if (order.ValueKind == JsonValueKind.String && order.GetString() == Exact) return want.Zip(have).All(p => Same(p.First, p.Second));
            if (order.ValueKind != JsonValueKind.String || order.GetString() != Any) return false;
            foreach (var w in want)
            {
                var at = have.FindIndex(h => Same(w, h));
                if (at < 0) return false;
                have.RemoveAt(at);
            }
            return true;
        }
        if (!expected.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || TypeOf(seen) != type.GetString()) return false;
        if (!expected.TryGetProperty("count", out var count)) return true;
        if (seen.ValueKind != JsonValueKind.Array || Whole(count) is not { } n) return false;
        if (!expected.TryGetProperty("where", out var where)) return seen.GetArrayLength() == n;
        return where.ValueKind == JsonValueKind.Object && seen.EnumerateArray().Count(item => where.EnumerateObject().All(f =>
            Field(item, f.Name) is { } field && (f.Value.ValueKind == JsonValueKind.Object ? f.Value.TryGetProperty("captured", out var kept) && Kept(kept, captured, field) : Same(f.Value, field)))) == n;
    }

    private static bool Kept(JsonElement name, IReadOnlyDictionary<string, string>? captured, JsonElement seen)
    {
        if (name.ValueKind != JsonValueKind.String || captured == null || !captured.TryGetValue(name.GetString()!, out var kept)) return false;
        try
        {
            using var value = JsonDocument.Parse(kept);
            return Same(value.RootElement, seen);
        }
        catch (JsonException) { return false; }
    }
}
