using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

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
/// <para>Which characters are not seen is said by what Unicode says of them, in tables carried here and not asked
/// of the runtime: Unicode 16.0.0, whatever the .NET this runs on knows. A code point is one nobody sees, or one
/// that changes how what is beside it reads (<see cref="Unseen(int)"/>), when</para>
/// <list type="bullet">
/// <item>its general category in Unicode 16.0.0 is Cf (a format character: the marks that turn the direction of
/// text, the joiners and spaces of no width, the soft hyphen, tag characters, and the few format characters that
/// are drawn, such as the Arabic number sign), Cc (a control character), Co (private use: what it is drawn as is
/// the font's to say), Cn (not assigned, the noncharacters among them) or Cs (half of a pair standing alone). A
/// code point a later Unicode assigns (an emoji of 17.0) is not assigned here, and is refused until these tables
/// are replaced with that version's;</item>
/// <item>or it has the property Default_Ignorable_Code_Point (DerivedCoreProperties.txt of Unicode 16.0.0, the
/// ranges written out in <see cref="Ignorable"/>): the selectors of how a character is drawn, the Hangul fillers
/// (which are letters, and drawn as nothing), the joiner of marks, the Khmer vowels nobody writes, the Mongolian
/// selectors and the shorthand controls among them;</item>
/// <item>or it is one of the few characters of other categories that are drawn as nothing where a letter or a
/// sign is expected (<see cref="Empty"/>): the empty Braille pattern, the Khitan filler, the musical notehead
/// that is none, and the character that stands for an object that is not there.</item>
/// </list>
/// <para>Which of them a text may hold all the same (<see cref="Hidden"/>), the same for every field of one sort:</para>
/// <list type="bullet">
/// <item>wherever a scenario has a text (a value, a label, a name something is found by, a field's name, a
/// reason): the two joiners (U+200C, U+200D) and the selectors of how a character is drawn (U+FE00 to U+FE0F,
/// U+E0100 to U+E01EF). Persian, the scripts of India and a picture made of several need them, and a button is
/// clicked by the name it has;</item>
/// <item>in a value that is sent or expected back (a request's body, a value typed or set, a field or a header
/// of the reply, a control's value, the text looked for on a page), besides: what ordinary writing holds. The
/// soft hyphen (U+00AD), the space of no width (U+200B: Thai, Khmer), the marks of direction that are no
/// override (U+200E, U+200F, U+061C), the Arabic signs that are drawn (U+0600 to U+0605, U+06DD), a mark of byte
/// order as the very first character (U+FEFF: a file's content pasted), and the tag characters of a flag made
/// with them (U+1F3F4, tags U+E0020 to U+E007E, and U+E007F to end it). A name, a label and whatever something
/// is found by hold none of these: they are what a person reads to know what is acted on;</item>
/// <item>nowhere: the overrides and isolates of direction (U+202A to U+202E, U+2066 to U+2069), the word joiner
/// and the invisible operators, private use, what is not assigned, a control character other than a tab and the
/// two ends of a line, and everything else <see cref="Unseen(int)"/> says. In an id, a run's or an actor's, and
/// in a program's command line nothing unseen stands at all.</item>
/// </list>
/// <para>Whatever is accepted is still never shown as itself: <see cref="Shown"/> and <see cref="Json"/> write
/// every such character out as its number ("\u200B"), so what a person approves is what they were shown.</para>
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

    /// <summary>Ranges written as hexadecimal numbers, "A-B" or "A", with blanks between: as first and last, in order.</summary>
    private static (int First, int Last)[] Ranges(string written) =>
        [.. written.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split('-')).Select(r => (int.Parse(r[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture), int.Parse(r[^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture)))];

    private static bool In((int First, int Last)[] ranges, int point)
    {
        var (low, high) = (0, ranges.Length - 1);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (point < ranges[middle].First) high = middle - 1;
            else if (point > ranges[middle].Last) low = middle + 1;
            else return true;
        }
        return false;
    }

    /// <summary>The code points with the property Default_Ignorable_Code_Point, as DerivedCoreProperties.txt of Unicode 16.0.0 lists them.</summary>
    private static readonly (int First, int Last)[] Ignorable = Ranges("AD 34F 61C 115F-1160 17B4-17B5 180B-180F 200B-200F 202A-202E 2060-206F 3164 FE00-FE0F FEFF FFA0 FFF0-FFF8 1BCA0-1BCA3 1D173-1D17A E0000-E0FFF");

    /// <summary>Characters of other categories that are drawn as nothing where something is expected: the empty Braille pattern, the character that stands for an object, the Khitan filler, the musical notehead that is none.</summary>
    private static readonly (int First, int Last)[] Empty = Ranges("2800 FFFC 16FE4 1D159");

    /// <summary>General category Cf of Unicode 16.0.0 (UnicodeData.txt): 170 code points.</summary>
    private static readonly (int First, int Last)[] Format = Ranges("AD 600-605 61C 6DD 70F 890-891 8E2 180E 200B-200F 202A-202E 2060-2064 2066-206F FEFF FFF9-FFFB 110BD 110CD 13430-1343F 1BCA0-1BCA3 1D173-1D17A E0001 E0020-E007F");

    /// <summary>General categories Cc (65 code points), Cs (the halves of pairs) and Co (private use, 137,468) of Unicode 16.0.0.</summary>
    private static readonly (int First, int Last)[] Other = Ranges("0-1F 7F-9F D800-DFFF E000-F8FF F0000-FFFFD 100000-10FFFD");

    /// <summary>General category Cn of Unicode 16.0.0: every code point that version assigns nothing to, the 66 noncharacters among them (819,533 code points, 731 ranges, from DerivedGeneralCategory.txt).</summary>
    private static readonly (int First, int Last)[] Unassigned = Ranges(
        "378-379 380-383 38B 38D 3A2 530 557-558 58B-58C 590 5C8-5CF 5EB-5EE 5F5-5FF 70E 74B-74C 7B2-7BF 7FB-7FC 82E-82F 83F 85C-85D 85F 86B-86F 88F 892-896 "
        + "984 98D-98E 991-992 9A9 9B1 9B3-9B5 9BA-9BB 9C5-9C6 9C9-9CA 9CF-9D6 9D8-9DB 9DE 9E4-9E5 9FF-A00 A04 A0B-A0E A11-A12 A29 A31 A34 A37 A3A-A3B A3D "
        + "A43-A46 A49-A4A A4E-A50 A52-A58 A5D A5F-A65 A77-A80 A84 A8E A92 AA9 AB1 AB4 ABA-ABB AC6 ACA ACE-ACF AD1-ADF AE4-AE5 AF2-AF8 B00 B04 B0D-B0E B11-B12 "
        + "B29 B31 B34 B3A-B3B B45-B46 B49-B4A B4E-B54 B58-B5B B5E B64-B65 B78-B81 B84 B8B-B8D B91 B96-B98 B9B B9D BA0-BA2 BA5-BA7 BAB-BAD BBA-BBD BC3-BC5 BC9 "
        + "BCE-BCF BD1-BD6 BD8-BE5 BFB-BFF C0D C11 C29 C3A-C3B C45 C49 C4E-C54 C57 C5B-C5C C5E-C5F C64-C65 C70-C76 C8D C91 CA9 CB4 CBA-CBB CC5 CC9 CCE-CD4 "
        + "CD7-CDC CDF CE4-CE5 CF0 CF4-CFF D0D D11 D45 D49 D50-D53 D64-D65 D80 D84 D97-D99 DB2 DBC DBE-DBF DC7-DC9 DCB-DCE DD5 DD7 DE0-DE5 DF0-DF1 DF5-E00 "
        + "E3B-E3E E5C-E80 E83 E85 E8B EA4 EA6 EBE-EBF EC5 EC7 ECF EDA-EDB EE0-EFF F48 F6D-F70 F98 FBD FCD FDB-FFF 10C6 10C8-10CC 10CE-10CF 1249 124E-124F 1257 "
        + "1259 125E-125F 1289 128E-128F 12B1 12B6-12B7 12BF 12C1 12C6-12C7 12D7 1311 1316-1317 135B-135C 137D-137F 139A-139F 13F6-13F7 13FE-13FF 169D-169F "
        + "16F9-16FF 1716-171E 1737-173F 1754-175F 176D 1771 1774-177F 17DE-17DF 17EA-17EF 17FA-17FF 181A-181F 1879-187F 18AB-18AF 18F6-18FF 191F 192C-192F "
        + "193C-193F 1941-1943 196E-196F 1975-197F 19AC-19AF 19CA-19CF 19DB-19DD 1A1C-1A1D 1A5F 1A7D-1A7E 1A8A-1A8F 1A9A-1A9F 1AAE-1AAF 1ACF-1AFF 1B4D 1BF4-1BFB "
        + "1C38-1C3A 1C4A-1C4C 1C8B-1C8F 1CBB-1CBC 1CC8-1CCF 1CFB-1CFF 1F16-1F17 1F1E-1F1F 1F46-1F47 1F4E-1F4F 1F58 1F5A 1F5C 1F5E 1F7E-1F7F 1FB5 1FC5 1FD4-1FD5 "
        + "1FDC 1FF0-1FF1 1FF5 1FFF 2065 2072-2073 208F 209D-209F 20C1-20CF 20F1-20FF 218C-218F 242A-243F 244B-245F 2B74-2B75 2B96 2CF4-2CF8 2D26 2D28-2D2C "
        + "2D2E-2D2F 2D68-2D6E 2D71-2D7E 2D97-2D9F 2DA7 2DAF 2DB7 2DBF 2DC7 2DCF 2DD7 2DDF 2E5E-2E7F 2E9A 2EF4-2EFF 2FD6-2FEF 3040 3097-3098 3100-3104 3130 318F "
        + "31E6-31EE 321F A48D-A48F A4C7-A4CF A62C-A63F A6F8-A6FF A7CE-A7CF A7D2 A7D4 A7DD-A7F1 A82D-A82F A83A-A83F A878-A87F A8C6-A8CD A8DA-A8DF A954-A95E "
        + "A97D-A97F A9CE A9DA-A9DD A9FF AA37-AA3F AA4E-AA4F AA5A-AA5B AAC3-AADA AAF7-AB00 AB07-AB08 AB0F-AB10 AB17-AB1F AB27 AB2F AB6C-AB6F ABEE-ABEF ABFA-ABFF "
        + "D7A4-D7AF D7C7-D7CA D7FC-D7FF FA6E-FA6F FADA-FAFF FB07-FB12 FB18-FB1C FB37 FB3D FB3F FB42 FB45 FBC3-FBD2 FD90-FD91 FDC8-FDCE FDD0-FDEF FE1A-FE1F FE53 "
        + "FE67 FE6C-FE6F FE75 FEFD-FEFE FF00 FFBF-FFC1 FFC8-FFC9 FFD0-FFD1 FFD8-FFD9 FFDD-FFDF FFE7 FFEF-FFF8 FFFE-FFFF 1000C 10027 1003B 1003E 1004E-1004F "
        + "1005E-1007F 100FB-100FF 10103-10106 10134-10136 1018F 1019D-1019F 101A1-101CF 101FE-1027F 1029D-1029F 102D1-102DF 102FC-102FF 10324-1032C 1034B-1034F "
        + "1037B-1037F 1039E 103C4-103C7 103D6-103FF 1049E-1049F 104AA-104AF 104D4-104D7 104FC-104FF 10528-1052F 10564-1056E 1057B 1058B 10593 10596 105A2 105B2 "
        + "105BA 105BD-105BF 105F4-105FF 10737-1073F 10756-1075F 10768-1077F 10786 107B1 107BB-107FF 10806-10807 10809 10836 10839-1083B 1083D-1083E 10856 "
        + "1089F-108A6 108B0-108DF 108F3 108F6-108FA 1091C-1091E 1093A-1093E 10940-1097F 109B8-109BB 109D0-109D1 10A04 10A07-10A0B 10A14 10A18 10A36-10A37 "
        + "10A3B-10A3E 10A49-10A4F 10A59-10A5F 10AA0-10ABF 10AE7-10AEA 10AF7-10AFF 10B36-10B38 10B56-10B57 10B73-10B77 10B92-10B98 10B9D-10BA8 10BB0-10BFF "
        + "10C49-10C7F 10CB3-10CBF 10CF3-10CF9 10D28-10D2F 10D3A-10D3F 10D66-10D68 10D86-10D8D 10D90-10E5F 10E7F 10EAA 10EAE-10EAF 10EB2-10EC1 10EC5-10EFB "
        + "10F28-10F2F 10F5A-10F6F 10F8A-10FAF 10FCC-10FDF 10FF7-10FFF 1104E-11051 11076-1107E 110C3-110CC 110CE-110CF 110E9-110EF 110FA-110FF 11135 11148-1114F "
        + "11177-1117F 111E0 111F5-111FF 11212 11242-1127F 11287 11289 1128E 1129E 112AA-112AF 112EB-112EF 112FA-112FF 11304 1130D-1130E 11311-11312 11329 11331 "
        + "11334 1133A 11345-11346 11349-1134A 1134E-1134F 11351-11356 11358-1135C 11364-11365 1136D-1136F 11375-1137F 1138A 1138C-1138D 1138F 113B6 113C1 "
        + "113C3-113C4 113C6 113CB 113D6 113D9-113E0 113E3-113FF 1145C 11462-1147F 114C8-114CF 114DA-1157F 115B6-115B7 115DE-115FF 11645-1164F 1165A-1165F "
        + "1166D-1167F 116BA-116BF 116CA-116CF 116E4-116FF 1171B-1171C 1172C-1172F 11747-117FF 1183C-1189F 118F3-118FE 11907-11908 1190A-1190B 11914 11917 11936 "
        + "11939-1193A 11947-1194F 1195A-1199F 119A8-119A9 119D8-119D9 119E5-119FF 11A48-11A4F 11AA3-11AAF 11AF9-11AFF 11B0A-11BBF 11BE2-11BEF 11BFA-11BFF 11C09 "
        + "11C37 11C46-11C4F 11C6D-11C6F 11C90-11C91 11CA8 11CB7-11CFF 11D07 11D0A 11D37-11D39 11D3B 11D3E 11D48-11D4F 11D5A-11D5F 11D66 11D69 11D8F 11D92 "
        + "11D99-11D9F 11DAA-11EDF 11EF9-11EFF 11F11 11F3B-11F3D 11F5B-11FAF 11FB1-11FBF 11FF2-11FFE 1239A-123FF 1246F 12475-1247F 12544-12F8F 12FF3-12FFF "
        + "13456-1345F 143FB-143FF 14647-160FF 1613A-167FF 16A39-16A3F 16A5F 16A6A-16A6D 16ABF 16ACA-16ACF 16AEE-16AEF 16AF6-16AFF 16B46-16B4F 16B5A 16B62 "
        + "16B78-16B7C 16B90-16D3F 16D7A-16E3F 16E9B-16EFF 16F4B-16F4E 16F88-16F8E 16FA0-16FDF 16FE5-16FEF 16FF2-16FFF 187F8-187FF 18CD6-18CFE 18D09-1AFEF 1AFF4 "
        + "1AFFC 1AFFF 1B123-1B131 1B133-1B14F 1B153-1B154 1B156-1B163 1B168-1B16F 1B2FC-1BBFF 1BC6B-1BC6F 1BC7D-1BC7F 1BC89-1BC8F 1BC9A-1BC9B 1BCA4-1CBFF "
        + "1CCFA-1CCFF 1CEB4-1CEFF 1CF2E-1CF2F 1CF47-1CF4F 1CFC4-1CFFF 1D0F6-1D0FF 1D127-1D128 1D1EB-1D1FF 1D246-1D2BF 1D2D4-1D2DF 1D2F4-1D2FF 1D357-1D35F "
        + "1D379-1D3FF 1D455 1D49D 1D4A0-1D4A1 1D4A3-1D4A4 1D4A7-1D4A8 1D4AD 1D4BA 1D4BC 1D4C4 1D506 1D50B-1D50C 1D515 1D51D 1D53A 1D53F 1D545 1D547-1D549 1D551 "
        + "1D6A6-1D6A7 1D7CC-1D7CD 1DA8C-1DA9A 1DAA0 1DAB0-1DEFF 1DF1F-1DF24 1DF2B-1DFFF 1E007 1E019-1E01A 1E022 1E025 1E02B-1E02F 1E06E-1E08E 1E090-1E0FF "
        + "1E12D-1E12F 1E13E-1E13F 1E14A-1E14D 1E150-1E28F 1E2AF-1E2BF 1E2FA-1E2FE 1E300-1E4CF 1E4FA-1E5CF 1E5FB-1E5FE 1E600-1E7DF 1E7E7 1E7EC 1E7EF 1E7FF "
        + "1E8C5-1E8C6 1E8D7-1E8FF 1E94C-1E94F 1E95A-1E95D 1E960-1EC70 1ECB5-1ED00 1ED3E-1EDFF 1EE04 1EE20 1EE23 1EE25-1EE26 1EE28 1EE33 1EE38 1EE3A 1EE3C-1EE41 "
        + "1EE43-1EE46 1EE48 1EE4A 1EE4C 1EE50 1EE53 1EE55-1EE56 1EE58 1EE5A 1EE5C 1EE5E 1EE60 1EE63 1EE65-1EE66 1EE6B 1EE73 1EE78 1EE7D 1EE7F 1EE8A 1EE9C-1EEA0 "
        + "1EEA4 1EEAA 1EEBC-1EEEF 1EEF2-1EFFF 1F02C-1F02F 1F094-1F09F 1F0AF-1F0B0 1F0C0 1F0D0 1F0F6-1F0FF 1F1AE-1F1E5 1F203-1F20F 1F23C-1F23F 1F249-1F24F "
        + "1F252-1F25F 1F266-1F2FF 1F6D8-1F6DB 1F6ED-1F6EF 1F6FD-1F6FF 1F777-1F77A 1F7DA-1F7DF 1F7EC-1F7EF 1F7F1-1F7FF 1F80C-1F80F 1F848-1F84F 1F85A-1F85F "
        + "1F888-1F88F 1F8AE-1F8AF 1F8BC-1F8BF 1F8C2-1F8FF 1FA54-1FA5F 1FA6E-1FA6F 1FA7D-1FA7F 1FA8A-1FA8E 1FAC7-1FACD 1FADD-1FADE 1FAEA-1FAEF 1FAF9-1FAFF 1FB93 "
        + "1FBFA-1FFFF 2A6E0-2A6FF 2B73A-2B73F 2B81E-2B81F 2CEA2-2CEAF 2EBE1-2EBEF 2EE5E-2F7FF 2FA1E-2FFFF 3134B-3134F 323B0-E0000 E0002-E001F E0080-E00FF "
        + "E01F0-EFFFF FFFFE-FFFFF 10FFFE-10FFFF ");

    /// <summary>The version of Unicode <see cref="Unseen(int)"/> goes by, whatever the runtime's own tables are of.</summary>
    public const string Unicode = "16.0.0";

    /// <summary>
    /// Whether the code point <paramref name="point"/> is not seen where it stands, or changes how what is beside
    /// it reads: by its general category in Unicode <see cref="Unicode"/> (Cf, Cc, Co, Cn, Cs), by the property
    /// Default_Ignorable_Code_Point, or as one of the few that are drawn as nothing (the remarks of the type say
    /// each). The tables are carried here: the answer is the same on every runtime. A tab and the two characters
    /// of a line break are among them, being control characters: <see cref="Hidden"/> lets those three be.
    /// </summary>
    public static bool Unseen(int point)
    {
        if (point is < 0 or > 0x10FFFF) return true;
        if (point < 0x7F) return point < 0x20;
        return In(Ignorable, point) || In(Empty, point) || In(Format, point) || In(Other, point) || In(Unassigned, point);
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

    /// <summary>Whether <paramref name="point"/> is one of the few unseen characters any text of a scenario may hold, because writing needs them: the two joiners (U+200C, U+200D: Persian, the scripts of India, a picture made of several) and the selectors of how a character is drawn (U+FE00 to U+FE0F, U+E0100 to U+E01EF).</summary>
    private static bool Written(int point) => point is 0x200C or 0x200D or >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF;

    /// <summary>Whether <paramref name="point"/> is one of the unseen characters ordinary writing holds, which a value that is sent or expected back may hold besides: the soft hyphen, the space of no width, the marks of direction that are no override, and the Arabic signs that are drawn.</summary>
    private static bool Ordinary(int point) => point is 0x00AD or 0x200B or 0x200E or 0x200F or 0x061C or 0x06DD or >= 0x0600 and <= 0x0605;

    /// <summary>The length in UTF-16 units of the flag made with tag characters that begins at <paramref name="at"/> (U+1F3F4, one or more of U+E0020 to U+E007E, and U+E007F); 0 when none begins there.</summary>
    private static int Flag(string text, int at)
    {
        if (at + 1 >= text.Length || !char.IsSurrogatePair(text, at) || char.ConvertToUtf32(text, at) != 0x1F3F4) return 0;
        var (i, tags) = (at + 2, 0);
        while (i + 1 < text.Length && char.IsSurrogatePair(text, i) && char.ConvertToUtf32(text, i) is >= 0xE0020 and <= 0xE007E) (i, tags) = (i + 2, tags + 1);
        return tags > 0 && i + 1 < text.Length && char.IsSurrogatePair(text, i) && char.ConvertToUtf32(text, i) == 0xE007F ? i + 2 - at : 0;
    }

    /// <summary>
    /// The first character of <paramref name="text"/> that is not seen (<see cref="Unseen(int)"/>, half of a pair
    /// standing alone among them) and that a text of this sort may not hold, as its number ("U+202E"); null when
    /// there is none. A tab, a line feed and a carriage return are passed over: whether a text may hold one of
    /// those is said where the text is taken. The joiners and the selectors writing needs are let through in
    /// every text of a scenario, the same for each (the remarks of the type say which, and why).
    /// </summary>
    /// <param name="sent">
    /// That the text is a value the scenario sends or expects back, or the application's own writing that something is found by (a label, a name, an item, a title), and not an id, the name of a field or a reason:
    /// then what ordinary writing holds is let through too (the soft hyphen, the space of no width, the marks of
    /// direction that are no override, the Arabic signs that are drawn, a mark of byte order at the very start,
    /// the tags of a flag). All of it is written out where the value is shown (<see cref="Shown"/>, <see cref="Json"/>).
    /// </param>
    /// <param name="exact">That the text is an id or a part of a program's command line: nothing that is not seen is let through at all.</param>
    public static string? Hidden(string? text, bool sent = false, bool exact = false)
    {
        if (text == null) return null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\t' or '\n' or '\r') continue;
            if (!char.IsSurrogate(c))
            {
                if (Unseen(c) && (exact || !(Written(c) || sent && (Ordinary(c) || c == '\uFEFF' && i == 0)))) return "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture);
                continue;
            }
            if (!char.IsHighSurrogate(c) || i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1])) return "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture);
            if (sent && !exact && Flag(text, i) is > 0 and var flag)
            {
                i += flag - 1;
                continue;
            }
            if (char.ConvertToUtf32(c, text[++i]) is var point && Unseen(point) && (exact || !Written(point))) return "U+" + point.ToString("X5", CultureInfo.InvariantCulture);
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
/// approved is kept and shown in clear. What a provider issued is known by one list, the journal's
/// (<see cref="JournalSecrets.IssuedShapes"/>): none is kept here beside it, and what that list misses or takes
/// a word for is put right there. Besides it, a few forms in which a text carries a password or a key by how it
/// is built are known here (a sign-in in an address, a connection string, a signed address, an Authorization
/// value, a registry's token); a word that stands where a password would ("Password=required") is no password.</para>
/// <para>Everything else is kept as written, because a scenario has to be able to say it: a sign-in that sends a
/// password, a validation that sends a short one and expects a refusal, an expected error text "token: expired", a
/// commit's id, a digest, a picture in base64. A text that stands under a name that says it is a secret
/// (<see cref="Named"/>) is masked wherever the store shows it (<see cref="View"/>): in its place stands
/// "(not shown #1, 7 characters)", numbered within the one thing that is shown (one change with its before and
/// after, one scenario), so that two values that are the same are seen to be the same and two that differ to
/// differ. A mask says how long the value is and whether it has blanks in it, and nothing else of it: a name
/// that says a secret hides what is under it from whoever approves, so a worker could hide what a step sends by
/// naming it "pin", and a sentence under that name is seen to be no PIN. Outside that one view the number says
/// nothing. A text that was written and holds the words a mask begins with is shown with "(as written: " before
/// them (<see cref="View.Literal(string)"/>), so nothing written is ever read as a mask; and a text that is no
/// JSON, which can't be looked at name by name, is masked whole. What is kept, and what is sent, is the value itself: the masking is of what a person is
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
/// of a parameter by such a name, up to the next "&amp;" or ";" and never across a "/"; a credential of a known
/// shape in a path is refused, not masked. A name that says it only of a text ("session") says nothing of an
/// object under it, whose fields go by their own names. What follows a "?" is read as parameters only where
/// nothing before it has a blank: a sentence with a question in it is a sentence.</para>
/// <para>What this does not see, said plainly: a secret under a name that says nothing ("p", "field3", "value"
/// by itself) or says it in another language ("Passwort", "contraseña"); one in a sentence ("the password is …"),
/// in a JSON text inside a text, in a header or cookie line inside a text, or written as "name:password"; a
/// token that is one part of a path ("/reset/…"); a value typed into something found by a test id that says
/// nothing; and a credential of a shape not listed. The lists are what is known, not a promise.</para>
/// </remarks>
internal static partial class AppSecrets
{
    // ---------------------------------------------------------------- the shapes that are known
    // What a provider issued is asked of the journal's classifier (JournalSecrets.IsIssued over IssuedShapes): that
    // is the one list of issued shapes, and none is kept here. What is kept here is not such a list: the few
    // forms in which a text carries a password or a key by how it is built (a sign-in in an address, a
    // connection string, a signed address, an Authorization value), which the journal counts among what stands
    // under a secret's name and which a scenario never needs written out. Everything else the journal counts
    // there ("password=…" in a text) a scenario has to be able to say, and it is masked, not refused.

    private const RegexOptions Linear = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    /// <summary>One form: what it is called, how it is found, and (where the pattern alone would take a word for one) what else has to hold of what was found.</summary>
    /// <param name="With">What the text as a whole has to hold besides: asked once of a text, before the pattern, and not once for each thing found.</param>
    private sealed record Shape(string Kind, Regex Pattern, Func<string, Match, bool>? Holds = null, Regex? With = null);

    private const string Issued = "a token a provider issued, by how it begins and how long it is", Block = "a private key, as a key block";

    private static readonly Regex Placeholder = new(@"^(?:required|optional|none|null|nil|empty|true|false|yes|no|redacted|hidden|masked|placeholder|change[-_ ]?me|example|sample|dummy|password|secret|your[-_ ]?\w+|x{3,}|\*+|\.{3,}|<.*>|\{.*\}|\[.*\]|\$\{?\w+\}?|%\w+%)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // What says where a database is. A user's name beside a password says no such thing ("user=ada;password=…" is a form's text, and masked by its name).
    private const string ServerKey = "(?:Server|Data Source|Host|Addr|Address|Network Address|Initial Catalog|Database|DSN)";

    private static readonly Regex SaysFor = new(@"[?&](?:sv|se|sp|sr|X-Amz-Credential|X-Amz-Expires)=", Linear);

    // How long a look takes. Every pattern here that is run over a text a stranger wrote is of the kind that takes time in proportion to the text and
    // no more (Linear: no backtracking, so no time limit is needed and none can run out); what is not (Placeholder, and the patterns for names) is run
    // from the start of a text only, over one piece of it, or over a name of 200 characters at most; and what is asked of each thing found is asked of that thing, never of the whole text again. The journal's list is asked through IsIssued, which
    // answers "issued" where it could not look through a text in its time, and never through its pattern, which throws there.
    private static readonly Shape[] Shapes =
    [
        // Numbers on both sides of the colon are a time ("meet://12:30@noon"), and up to five digits after it a port ("proto://host:8080@room"): neither is a name and its password.
        new("an address with a name and a password in it", new(@"[A-Za-z][A-Za-z0-9+.\-]*://(?<user>[^/\s:@?#]*):(?<pw>[^/\s@?#]+)@", Linear), (_, m) => m.Groups["pw"].Value is var pw && !(pw.All(char.IsAsciiDigit) && (pw.Length <= 5 || m.Groups["user"].Value.All(char.IsAsciiDigit)))),
        new("an address with a token in the place of a name", new(@"[A-Za-z][A-Za-z0-9+.\-]*://[A-Za-z0-9_\-]{20,}@", Linear)),
        new("a registry's token as its settings file writes it", new(@":_(?:authToken|auth|password)=[^\s""']{8,}", Linear), (_, m) => !m.Value.Contains("=$", StringComparison.Ordinal)),
        new("a connection string with its password or key", new(@"(?:^|;)\s*(?:AccountKey|SharedAccessKey|SharedAccessSignature)\s*=\s*[^;\s]{8,}", Linear | RegexOptions.IgnoreCase)),
        new("a connection string with its password or key", new(@"(?:^|[;=\s""'])\s*" + ServerKey + @"\s*=[^;]*;(?:[^;]*;)*\s*(?:Password|Pwd)\s*=\s*(?<pw>[^;]+)", Linear | RegexOptions.IgnoreCase), Said),
        new("a connection string with its password or key", new(@"(?:^|[;=\s""'])\s*(?:Password|Pwd)\s*=\s*(?<pw>[^;]+);(?:[^;]*;)*\s*" + ServerKey + @"\s*=", Linear | RegexOptions.IgnoreCase), Said),
        new("a connection string with its password or key", new(@"jdbc:[A-Za-z0-9]+:\S*[;?&](?:password|pwd)=(?<pw>[^;&\s]+)", Linear | RegexOptions.IgnoreCase), Said),
        // A signature in an address is a credential where the address says for how long or for what it holds, as a storage service's and a cloud's signed addresses do; "sig=" alone is any application's parameter.
        new("an address signed for whoever holds it", new(@"[?&](?:sig|X-Amz-Signature)=[A-Za-z0-9%+/=_\-]{20,}", Linear), With: SaysFor),
        // A token, not a long word with a year in it: digits and letters change places several times, or it is written with a token's own signs.
        new("what a request is authorized by", new(@"\b[Bb]earer\s+(?<v>[A-Za-z0-9._~+/=\-]{24,})", Linear), (_, m) => Mixed(m.Groups["v"].Value)),
        new("what a request is authorized by", new(@"^\s*[Tt]oken\s+(?<v>[A-Za-z0-9._~+/=\-]{30,})\s*$", Linear)),
        // A name and a password as Basic writes them: what stands there is base64 of a text with a colon in it ("Basic UserInfo" is a heading).
        new("what a request is authorized by", new(@"\b[Bb]asic\s+(?<v>[A-Za-z0-9+/]{8,}={0,2})", Linear), (_, m) => Pair(m.Groups["v"].Value)),
    ];

    /// <summary>Whether <paramref name="value"/> reads as a token and not as a word: digits and letters change places three times or more, it has eight digits or more, or it holds one of the signs tokens are written with.</summary>
    private static bool Mixed(string value)
    {
        if (!value.Any(char.IsAsciiDigit) || !value.Any(char.IsAsciiLetter)) return false;
        if (value.Any(c => c is '.' or '_' or '~' or '+' or '/' or '=' or '-')) return true;
        var changes = 0;
        for (var i = 1; i < value.Length; i++) if (char.IsAsciiDigit(value[i]) != char.IsAsciiDigit(value[i - 1])) changes++;
        return changes >= 3 || value.Count(char.IsAsciiDigit) >= 8;
    }

    /// <summary>Whether <paramref name="value"/> is base64 of a readable text with a colon in it, as a name and a password are written for Basic.</summary>
    private static bool Pair(string value)
    {
        if (value.Length % 4 != 0) return false;
        var bytes = new byte[value.Length];
        return Convert.TryFromBase64String(value, bytes, out var written) && written >= 3 && bytes.AsSpan(0, written).IndexOf((byte)':') > 0 && !bytes.AsSpan(0, written).ContainsAnyExceptInRange((byte)0x20, (byte)0x7E);
    }

    private static readonly Regex BeginLine = new(@"-----(?:BEGIN|END) [A-Z0-9 ]+-----", Linear);
    /// <summary>
    /// A private key with key material under its first line: "PRIVATE KEY" alone or after what kind it is (RSA, EC, DSA, OPENSSH, ENCRYPTED), or "PGP
    /// PRIVATE KEY BLOCK"; then line ends (written out as "\n" too) and the headers a block may have; then sixteen characters or more of what a key is
    /// written in, with no blank among them. A first line alone, or in a sentence, holds no key.
    /// </summary>
    private static readonly Regex PrivateKey = new(@"-----BEGIN (?:[A-Z0-9]+ )*PRIVATE KEY(?: BLOCK)?-----(?:\s|\\n|\\r)*(?:[A-Za-z][A-Za-z0-9\-]*: [^\n\\]*(?:\s|\\n|\\r)+)*[A-Za-z0-9+/=]{16,}", Linear);

    /// <summary>Whether what stands where a password would is one: not a word that says one is needed, and nothing left to be filled in.</summary>
    private static bool Said(string text, Match m) => !Placeholder.IsMatch(m.Groups["pw"].Value.Trim());

    /// <summary>
    /// What kind of credential <paramref name="text"/> has in it, in words ("a token a provider issued…"), or
    /// null when it has none that is known. Never the text. What a provider issued is what the journal's
    /// classifier says is (<see cref="JournalSecrets.IsIssued"/>, but for its taking every first line of a block for one: a key block is one here only as a private key with its key in it):
    /// its list is the one list of issued shapes, and what it misses or
    /// takes a word for is its to put right. Besides those, the forms kept here: a sign-in in an address, a connection
    /// string with its password or key, an address signed for its holder, and an Authorization value.
    /// </summary>
    public static string? Known(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        // Its list of issued shapes alone, and not all it classifies: what it counts as standing under a secret's name a scenario has to be able to say.
        // A key block is a credential when it is a private key's and has the key in it. The first line of a public key, of a certificate or of a request
        // for one says nothing secret, and neither does a sentence that quotes such a line, nor a private key's first line with nothing under it. (The
        // journal's classifier takes every "-----BEGIN …-----" for one; so it is asked of the text with those lines taken out, and the blocks are judged here.)
        if (text.Contains("-----BEGIN ", StringComparison.Ordinal))
        {
            if (PrivateKey.IsMatch(text)) return Block;
            text = BeginLine.Replace(text, " ");
        }
        if (JournalSecrets.IsIssued(text)) return Issued;
        foreach (var shape in Shapes)
        {
            if (shape.With != null && !shape.With.IsMatch(text)) continue;
            for (var m = shape.Pattern.Match(text); m.Success; m = m.NextMatch())
                if (shape.Holds == null || shape.Holds(text, m)) return shape.Kind;
        }
        return null;
    }

    // ---------------------------------------------------------------- the names that say a secret

    [GeneratedRegex(@"[A-Z]+(?![a-z])|[A-Z]?[a-z]+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    /// <summary>What says it wherever it ends a name, joined to what is before it or not ("newpassword", "X-Api-Key", "clientSecret", "aws_secret_access_key").</summary>
    private static readonly string[] Ends =
    [
        "password", "passwd", "passcode", "passphrase", "secret", "token", "credential", "sessionid", "sessid", "connectsid", "authorization", "signature", "clientassertion", "samlresponse", "samlassertion",
        "connectionstring", "connstring", "connstr", "databaseurl", "databaseuri", "dburl", "cardnumber", "seedphrase", "recoveryphrase", "privkey", "sessionkey",
        "apikey", "privatekey", "secretkey", "accesskey", "signingkey", "encryptionkey", "masterkey", "sharedkey", "sshkey", "licensekey", "subscriptionkey", "authkey", "functionskey", "functionkey", "accountkey", "consumerkey", "hmackey", "storagekey", "clientkey",
    ];
    /// <summary>Names short enough to end other words ("spin"): they say it as the whole name or as its last word ("pwd", "db_pw", "userOtp").</summary>
    private static readonly string[] Alone = ["pwd", "pw", "otp", "totp", "jwt", "cvv", "cvc", "bearer", "creds", "ssn", "csrf", "xsrf", "psk", "mnemonic"];
    /// <summary>"2fa" as a word of a name ("2fa", "user2FA", "2fa_code"): digits are dropped from a name's words, so it is looked for as written.</summary>
    private static readonly Regex TwoFactor = new(@"(?<![A-Za-z0-9])2[fF][aA](?![a-z])|(?<=[a-z])2FA(?![a-z])", RegexOptions.CultureInvariant);
    /// <summary>Names that are ordinary words as a part of a longer name ("trainingSession", "mapPin", "fortuneCookie") and say it only as the whole of one.</summary>
    private static readonly string[] Whole = ["pin", "session", "cookie", "cookies", "setcookie", "dsn", "sig", "sid", "auth"];
    /// <summary>Words that stand after such a name and leave it one ("passwordConfirm", "token_new", "passwordHash", "private_key_pem", "id_token_hint").</summary>
    private static readonly string[] After = ["new", "old", "confirm", "confirmation", "current", "repeat", "again", "box", "textbox", "input", "field", "edit", "entry", "value", "text", "hash", "base", "pem", "der", "hint", "encrypted", "plain", "digest"];
    /// <summary>What a password's name follows when it names something done with one, or said of one, and not the password ("forgotPassword", "showPasswordText", "requiresPassword").</summary>
    private static readonly string[] Does = ["forgot", "forgotten", "reset", "show", "hide", "toggle", "has", "is", "require", "requires", "required", "needs", "must", "can", "allow", "enable", "remember", "expire", "expired", "min", "max", "generate"];
    /// <summary>What a token's name follows when the token is a place in a list or a piece of a text, not a credential ("nextPageToken", "continuationToken", "designTokens", "stopToken").</summary>
    private static readonly string[] Places = ["page", "next", "previous", "prev", "continuation", "cursor", "pagination", "sync", "delta", "skip", "stop", "start", "end", "design", "max", "min", "num", "total", "input", "output", "prompt", "completion", "cancellation", "eos", "bos", "pad"];
    /// <summary>Whose PIN a name says ("loginPin", "cardPin"): any other word before "pin" names a pin on a map or a board.</summary>
    private static readonly string[] Pins = ["login", "user", "card", "security", "account", "sim", "atm", "debit", "bank", "access", "parental", "unlock", "device"];
    /// <summary>Which code a name says ("verificationCode", "recoveryCodes", "mfaCode"): any other code is a country's, a colour's, a status.</summary>
    private static readonly string[] Codes = ["verification", "recovery", "mfa", "auth", "authorization", "otp", "totp", "pin", "security", "backup", "sms", "tfa", "pass", "access", "reset", "factor", "twofactor", "onetime"];
    /// <summary>What "pass" follows when it is no password ("firstPass", "boardingPass", "bypass" is one word).</summary>
    private static readonly string[] Passes = ["first", "second", "single", "multi", "low", "high", "band", "boarding", "season", "did", "is", "has", "must", "can", "test"];

    /// <summary>The words of <paramref name="name"/> in lower case, digits dropped, without the words that only say which one or in what form.</summary>
    private static List<string> Parts(string name)
    {
        var words = Words().Matches(name).Select(w => w.Value.ToLowerInvariant()).ToList();
        // "base64" reads as "base" once its digits are dropped.
        while (words.Count > 1 && After.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        return words;
    }

    /// <summary>
    /// Whether <paramref name="name"/> (a field's name, a header's, a parameter's, a label, an id) says that what
    /// is under it is a secret.
    /// </summary>
    /// <remarks>
    /// <para>One normalisation: the name is taken apart into its words (by capitals, "_", "-", "." and anything
    /// else that is no letter), digits are dropped, a last word that only says which one or in what form is passed
    /// over (new, old, confirm, current, repeat, again, value, text, field, box, hash, base64, pem, hint and their
    /// like), and the words are joined in lower case. It says a secret when</para>
    /// <list type="bullet">
    /// <item>that, or that without a final "s", ends in password, passwd, passcode, passphrase, secret, token,
    /// credential, sessionid, sessid, authorization, signature, connectionstring, databaseurl, cardnumber,
    /// clientassertion, samlresponse, or a key that is one: apikey, privatekey, secretkey, accesskey, signingkey,
    /// encryptionkey, masterkey, sharedkey, sshkey, licensekey, subscriptionkey, authkey, functionskey,
    /// accountkey ("newPassword", "refresh_token", "X-Api-Key", "aws_secret_access_key", "X-Hub-Signature-256",
    /// "Ocp-Apim-Subscription-Key", "PHPSESSID", "connect.sid", "DATABASE_URL", "passwordHash");</item>
    /// <item>the whole of it, or its last word, is pwd, pw, otp, totp, jwt, cvv, cvc, bearer, creds, ssn, csrf, xsrf,
    /// psk or mnemonic, or its first word is otp ("otpCode"); or it holds "2fa" as a word and does not begin with
    /// what is done with it ("2fa", "user2FA", and not "enable2fa"); or it ends in seedphrase, recoveryphrase,
    /// privkey or sessionkey;</item>
    /// <item>the whole of it is pin, session, cookie, cookies, dsn, sig, sid or auth (with "Set-" or "X-" before it or not);</item>
    /// <item>its last word is "pass" after another word ("user_pass", "DB_PASS"), "pin" after whose it is
    /// ("loginPin", "cardPin") or before "code" ("pinCode"), or "code" after which code ("verificationCode",
    /// "recoveryCodes", "mfaCode", "authCode", "resetCode", "oneTimeCode", "twoFactorCode", "securityCode",
    /// "passCode"): no other code is one.</item>
    /// </list>
    /// <para>It is not "any word in the name", and some names that end so say something else and are shown: a
    /// password's name after what is done with one ("forgotPassword", "resetPassword", "showPasswordText"); a
    /// token's after a place in a list or a piece of a text ("nextPageToken", "pageToken", "continuationToken",
    /// "designTokens"); "topSecret"; a cookie, a pin or a session inside a longer name
    /// ("acceptCookies", "mapPin", "trainingSession"); and "tokenCount", "sortKey", "key", "pass", "code",
    /// "authorizationStatus", "passwordPolicy". Two things this leaves as they are, knowingly: what stands under
    /// "key" alone is shown, also when it is a key ("key": "my-api-key-1"), since "key" is the name of every
    /// second thing; and every text of a list under "tokens" alone is masked, also when they are the words of a
    /// sentence, since "tokens" is what a sign-in's are called. A name in another language says nothing here, nor one written
    /// with a letter of another writing that looks the same.</para>
    /// </remarks>
    public static bool Named(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 200) return false;
        // Letters of full width, and other forms that only show an ordinary letter differently, are read as the letter.
        // (A name with half of a pair standing alone in it can't be read that way, and is read as it is: nothing here throws on a text someone wrote.)
        if (name.Any(c => c > 0x7E))
            try { name = name.Normalize(NormalizationForm.FormKC); }
            catch (ArgumentException) { }
        var words = Parts(name);
        if (words.Count == 0) return false;
        static string One(string word) => word.Length > 1 && word[^1] == 's' ? word[..^1] : word;
        var (whole, last, before) = (string.Concat(words), words[^1], words.Count > 1 ? words[^2] : null);
        // What ends as a secret's name and says something else.
        if (before != null && One(last) is "password" or "passwd" or "passcode" or "passphrase" or "pwd" or "pw" && Does.Contains(before)) return false;
        if (One(last) == "token" && before != null && Places.Contains(before)) return false;
        if (One(last) == "secret" && before == "top") return false;
        if (Ends.Any(e => whole.EndsWith(e, StringComparison.Ordinal) || One(whole).EndsWith(e, StringComparison.Ordinal))) return true;
        // A setting's section that holds them, whatever each is called under it ("ConnectionStrings__Default", "ConnectionStrings:Main").
        if (whole.StartsWith("connectionstring", StringComparison.Ordinal)) return true;
        if (Alone.Contains(whole) || Alone.Contains(last) || Alone.Contains(One(last)) || words[0] == "otp") return true;
        // "2fa", unless the name says something done with it or said of it ("enable2fa", "has2FA").
        if (TwoFactor.IsMatch(name) && !Does.Contains(words[0])) return true;
        // With what only says how it is carried before it: "Set-Cookie", "X-Session".
        var bare = string.Concat(words.SkipWhile(w => w is "x" or "http" or "set"));
        if (Whole.Contains(whole) || Whole.Contains(bare)) return true;
        if (before == null) return false;
        return last == "pass" && !Passes.Contains(before)
            || last == "pin" && Pins.Contains(before)
            || last is "code" or "number" && before == "pin" && words.Count == 2
            || One(last) == "code" && (Codes.Contains(before) || before == "time" && words.Count > 2 && words[^3] == "one");
    }

    /// <summary>
    /// Whether <paramref name="name"/> says a secret only of a text that stands directly under it: "session" is
    /// a sign-in's token as a text, and the name of an ordinary thing as an object ("session": { "title": … }),
    /// whose own fields are looked at by their own names.
    /// </summary>
    internal static bool Shallow(string? name) => !string.IsNullOrEmpty(name) && name.Length <= 200 && string.Concat(Parts(name)) is "session" or "sessions";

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

        /// <summary>How a mask begins, and what is put before those words where a text that was written holds them (<see cref="Literal(string)"/>).</summary>
        private const string Begins = "(not shown", AsWritten = "(as written: ";

        /// <summary>
        /// What stands where <paramref name="text"/> is not shown: "(not shown #n, 7 characters)", n being this
        /// view's number for that very text. How long the text is, and whether it has blanks in it, are said
        /// (", has blanks"): a name that says a secret hides what is under it from whoever approves, and a
        /// sentence hidden under "pin" is seen to be no PIN. Nothing else of the text is in it.
        /// </summary>
        public string Mask(string text)
        {
            text = text.Replace(AsWritten + Begins, Begins, StringComparison.Ordinal);   // as it was written, where it came through Literal
            if (!_numbers.TryGetValue(text, out var number)) _numbers[text] = number = _numbers.Count + 1;
            var length = text.Length == 0 ? "empty" : text.Length == 1 ? "1 character" : text.Length.ToString(CultureInfo.InvariantCulture) + " characters";
            return $"(not shown #{number.ToString(CultureInfo.InvariantCulture)}, {length}{(text.Any(c => char.IsWhiteSpace(c) || AppText.Blank(c)) ? ", has blanks" : "")})";
        }

        /// <summary>
        /// A text that was written, so that it is never read as a mask: where it holds the words a mask begins with
        /// ("(not shown"), "(as written: " is put before them. A mask is the whole of a value or stands right after
        /// a "=", and never after those words; so "(as written: (not shown #1, 7 characters)" is a text someone
        /// wrote to look like a mask, and is seen to be.
        /// </summary>
        public static string Literal(string text) => text.Contains(Begins, StringComparison.Ordinal) ? text.Replace(Begins, AsWritten + Begins, StringComparison.Ordinal) : text;

        /// <summary><paramref name="node"/> with every text in it, the names of its members among them, as <see cref="Literal(string)"/> writes it.</summary>
        private static JsonNode? Literal(JsonNode? node) => node switch
        {
            JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(Literal(p.Key), Literal(p.Value)))),
            JsonArray a => new JsonArray([.. a.Select(Literal)]),
            _ => TextOf(node) is { } text ? JsonValue.Create(Literal(text)) : node?.DeepClone(),
        };

        /// <summary>
        /// <paramref name="json"/> (what a step is given, what it expects, or a whole step, as canonical JSON) as it
        /// is shown: every text that the remarks of <see cref="AppSecrets"/> say is masked, masked, and every
        /// character that is not seen written out (<see cref="AppText.Json"/>), and every text that was written
        /// to look like a mask marked as written (<see cref="Literal(string)"/>). It is still JSON. Null stays
        /// null. A text that is no JSON, or that can't be taken name by name (a name twice, a lone half of a pair, a number too long to keep), is not looked at and none of it is shown: it is masked whole. It never throws.
        /// </summary>
        public string? Shown(string? json)
        {
            if (json == null) return null;
            // Nothing here throws on a text someone wrote. What is no JSON, and what is JSON this can't take name by name (a name twice in one object, half
            // of a pair standing alone in a text, a number that can't be kept as it is written), is masked whole: none of it is shown.
            try
            {
                var node = Literal(JsonNode.Parse(json));
                return AppText.Json(Canonical.Text(node is JsonObject step ? Step(step) : Sent(node, false)));
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
            {
                return Mask(json);
            }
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
                    if (Literal(steps[i]) is JsonObject step) steps[i] = Step(step);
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
                        // A name that says it only of a text ("session") says nothing of what is inside an object under it.
                        shown[name] = Sent(value, secret || Named(name) && (!Shallow(name) || TextOf(value) != null) || pair && PairValue.Contains(name) && (!PairName.Any(n => Shallow(TextOf(o[n]))) || TextOf(value) != null));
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

        /// <summary>A path as it is shown: as written, but for the value of a parameter of its query by a name that says a secret, up to the next "&amp;" or ";" and never across a "/".</summary>
        private string Path(string path) => path.IndexOf('?') is >= 0 and var at ? path[..(at + 1)] + Parameters(path[(at + 1)..], path: true) : path;

        /// <summary>A text that is no secret by its name: shown as written, but for the parameters by such a name of a text that is form-encoded as a whole, or of what follows a "?" in it.</summary>
        private string Written(string text)
        {
            // What follows a "?" is read as parameters where what is before it is one word, as an address is ("/login?token=…"), and not in a sentence ("Are you sure? pin=…").
            var from = text.IndexOf('?') is >= 0 and var at && !text.AsSpan(0, at).ContainsAny(' ', '\t', '\n') ? at + 1 : text.IndexOf('=') is > 0 and var eq && Parameter.IsMatch(text[..eq]) ? 0 : -1;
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
                var end = path && value.IndexOfAny(['/', '#', ';']) is >= 0 and var cut ? cut : value.Length;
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
            var status = false;
            if (step.Expect != null)
            {
                using var expect = JsonDocument.Parse(step.Expect);
                if (Expects(driver, where, expect.RootElement, captured) is { } refused) return refused;
                status = expect.RootElement.TryGetProperty("status", out _);
            }
            // A value that is kept and is not there is a failure of the change only where the reply was seen to be answered; and what says it was
            // answered is its status, looked at. A step that keeps a value and expects no status leaves "answered without it" and "not answered" the same.
            if (made.Count > 0 && !status)
                return new AppRefusal(AppRefused.InvalidExpectation, $"{where} keeps a value of the reply (\"{made[0]}\") and expects no status. A step that keeps a value says which status the reply has (\"expect\": {{ \"status\": 201 }}): a value that is missing from a reply that was answered is a failure of the change, and that it was answered is seen by its status.");
            foreach (var name in made) captured.Add(name);
        }
        // What a person reads before approving is what is there: no text of a step, a name or a value, holds a character that is not seen.
        // Any of them may hold the joiners and selectors writing needs, and a value that is sent or expected back what ordinary writing holds besides
        // (AppText says which); all of it is written out where it is shown.
        // What something is found by as people read it (a label, a name, an item of a list, a title, the text it shows) is the application's own writing,
        // and is matched as the application writes it: it may hold what a value may. An id, a role and the name of a field may not.
        foreach (var (where, text, name, sent) in Texts(spec))
            if (AppText.Hidden(text, name != null && (sent || ReadBy.Contains(name))) is { } hidden)
                return new AppRefusal(AppRefused.HiddenCharacter, $"{where} holds a character that is not seen or that changes how the text beside it reads ({hidden}). What is approved is what is read: write the text without it.");
        // Everything a scenario expects is reported under a name of its own, and a record of what was seen holds such a name to MaxExpectedId characters.
        if (Named(spec).FirstOrDefault(x => x.Id.Length > MaxExpectedId) is { } longer)
            return new AppRefusal(AppRefused.InvalidExpectation, $"Step \"{longer.Step}\": \"{longer.Id[..60]}…\" is {longer.Id.Length.ToString(CultureInfo.InvariantCulture)} characters, and what a step expects is reported under a name of at most {MaxExpectedId} (\"json.\" and the field, \"header.\" and the header, \"capture.\" and the name, \"value.\" and the id). Name the field more shortly, or expect the object above it.");
        // And a record of what was seen lists no more than MaxExpected things: a scenario that expects more could be driven and never be read back.
        if (Named(spec).Count is > MaxExpected and var count)
            return new AppRefusal(AppRefused.InvalidExpectation, $"The scenario expects {count.ToString(CultureInfo.InvariantCulture)} things in all (each status, header, field, value kept, and thing looked for is one), and a record of what was seen lists at most {MaxExpected}: what it saw could never be read. Expect fewer things, or make two scenarios of it.");
        return null;
    }

    /// <summary>The longest name something a step expects is reported under (<see cref="Expected"/>): what a record of what was seen holds the name of an assertion to.</summary>
    public const int MaxExpectedId = 200;

    /// <summary>
    /// How many things a scenario may expect in all (<see cref="Expected"/>): as many as a record of what was seen
    /// lists, which is as long as any list of a record (<see cref="FactObject.MaxItems"/>). Said here, in one
    /// place, until the evidence record names its own limits; then it is that number.
    /// </summary>
    public const int MaxExpected = FactObject.MaxItems;

    /// <summary>
    /// Every text a scenario's steps hold, with where it stands ("steps.ID.body.name", "steps.ID.expect.json.code"):
    /// each property's name (with no <c>Name</c>), and each value that is a text, with the name it is under where it
    /// has one. For what is asked of every text a person approves. <c>Sent</c> says the text is part of what the
    /// scenario sends or expects back as a value (a request's <c>body</c>, a <c>value</c> typed or set, the reply's
    /// <c>json</c>, a window's <c>values</c>), and not what something is found or named by.
    /// </summary>
    /// <summary>What a step finds something by as a person reads it on the page or in the window: the application's own text, matched exactly, and shown with what is not seen in it written out.</summary>
    private static readonly string[] ReadBy = ["label", "name", "item", "title", "text", "contains", "placeholder"];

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
                        // What is looked for on a page is found by a role, a name or a test id; the text it has to show is a value expected back.
                        Walk(where + "." + AppText.Shown(p.Name, 80), p.Value, p.Name, sent || values != null && values.Contains(p.Name), p.Name is "visible" or "absent" ? ["text", "contains"] : null);
                    }
                    break;
                case JsonValueKind.Array:
                    var i = 0;
                    foreach (var item in e.EnumerateArray()) Walk($"{where}[{i++}]", item, name, sent, values);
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
            Walk($"steps.{step.Id}.expect", expect.RootElement, null, false, ["json", "values", "headers"]);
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
    public static IReadOnlyList<AppExpected> Expected(AppSpec spec) => Problem(spec) != null ? [] : Named(spec);

    /// <summary>As <see cref="Expected"/>, of a scenario whose steps were looked at already.</summary>
    private static List<AppExpected> Named(AppSpec spec)
    {
        var all = new List<AppExpected>();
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
