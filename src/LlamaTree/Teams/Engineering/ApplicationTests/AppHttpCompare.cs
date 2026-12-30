using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>Why a reply's body is not read as JSON, in one word each. None of them is an error of the driver's: each is something seen of the reply.</summary>
internal static class AppHttpNotJson
{
    /// <summary>Shapes only, for the tests of round 2. Nothing gives them yet.</summary>
    public const string Encoding = "contentEncoding", TooDeep = "tooDeep";
    /// <summary>The reply doesn't say it is JSON: its Content-Type is not there, or is neither application/json nor a type ending in "+json".</summary>
    public const string ContentType = "contentType";
    /// <summary>It says it is JSON in another encoding than UTF-8.</summary>
    public const string Charset = "charset";
    /// <summary>It is longer than is read (<see cref="AppHttpPolicy.MaxResponseBytes"/>): what was read is only its beginning.</summary>
    public const string TooLong = "tooLong";
    /// <summary>Its bytes are not UTF-8, or begin with a mark of byte order.</summary>
    public const string NotUtf8 = "notUtf8";
    /// <summary>It is not one whole JSON value: empty, cut short, with something after its end, a comment, or nested deeper than a record is.</summary>
    public const string Syntax = "syntax";
    /// <summary>An object in it has a member of one name twice: whichever a reader took, the other would be lost.</summary>
    public const string DuplicateName = "duplicateName";
    /// <summary>A text in it is not Unicode (half of a pair standing alone).</summary>
    public const string NotText = "notText";
}

/// <summary>Shape only, for the tests of round 2: why something is reported as it is, in one word. Nothing gives one yet.</summary>
internal static class AppHttpWhy
{
    public const string NotJson = "notJson", OverLimit = "overLimit", TooLargeToKeep = "tooLargeToKeep", BodyLost = "bodyLost";

    public static bool Limit(string outcome, string? reason) => outcome == AssertionOutcome.NotObserved && reason is OverLimit or TooLargeToKeep;
}

/// <summary>
/// A reply's body read as JSON, strictly, or why it isn't read as that. Never an exception: an application that
/// answers with a page, with half a document or with a member twice has answered, and what it answered is said.
/// <list type="bullet">
/// <item>The reply has to say it is JSON (Content-Type application/json, or a type ending in "+json", with UTF-8 as
/// its charset where it names one). A body that would read as JSON under another type is not taken for JSON.</item>
/// <item>The bytes are UTF-8 with no mark of byte order, one whole JSON value with nothing after it, no comment, no
/// comma left over, at most <see cref="FactObject.MaxDepth"/> deep.</item>
/// <item>A member's name stands once in its object, compared character for character once what is escaped in it is
/// read ("a" and "\u0061" are one name). A document with a name twice is refused whole: no field of it is read,
/// neither the first of the two nor the last.</item>
/// </list>
/// </summary>
internal sealed class AppHttpJson : IDisposable
{
    /// <summary>Shape only, for the tests of round 2: how deep a body is read. As it is today: as deep as a record is.</summary>
    public const int MaxDepth = FactObject.MaxDepth;

    private static readonly UTF8Encoding Strict = new(false, true);

    private AppHttpJson(JsonDocument? document, string? problem, string? why) => (Document, Problem, Why) = (document, problem, why);

    /// <summary>The document, where the body is read as JSON; null where it isn't.</summary>
    public JsonDocument? Document { get; }
    /// <summary>An <see cref="AppHttpNotJson"/> where the body isn't read as JSON; null where it is.</summary>
    public string? Problem { get; }
    /// <summary>The same in the driver's own words, which quote nothing the application wrote.</summary>
    public string? Why { get; }

    private static AppHttpJson No(string problem, string why) => new(null, problem, why);

    /// <summary>What <paramref name="body"/> comes to, sent under <paramref name="contentType"/> (the header as it was written; null where there was none). <paramref name="cut"/>: the body was longer than is read.</summary>
    public static AppHttpJson Read(string? contentType, ReadOnlyMemory<byte> body, bool cut)
    {
        if (contentType == null || !MediaTypeHeaderValue.TryParse(contentType, out var type) || type.MediaType is not { } media
            || !(media.Equals("application/json", StringComparison.OrdinalIgnoreCase) || media.EndsWith("+json", StringComparison.OrdinalIgnoreCase)))
            return No(AppHttpNotJson.ContentType, contentType == null ? "The reply names no content type, so it doesn't say it is JSON." : "The reply's content type is not JSON's.");
        if (type.CharSet is { Length: > 0 } charset && !charset.Trim('"').Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            return No(AppHttpNotJson.Charset, "The reply says it is JSON in another encoding than UTF-8.");
        if (cut) return No(AppHttpNotJson.TooLong, "The reply is longer than is read: what was read of it is only its beginning, which is no document.");
        var bytes = body.Span;
        if (bytes.StartsWith("\uFEFF"u8)) return No(AppHttpNotJson.NotUtf8, "The reply begins with a mark of byte order, which JSON doesn't.");
        try { Strict.GetCharCount(bytes); }
        catch (ArgumentException) { return No(AppHttpNotJson.NotUtf8, "The reply's bytes are not UTF-8."); }
        JsonDocument document;
        try { document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = FactObject.MaxDepth, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow }); }
        catch (JsonException) { return No(AppHttpNotJson.Syntax, bytes.Length == 0 ? "The reply is empty where JSON is expected." : "The reply is not one whole JSON value."); }
        try
        {
            if (Twice(document.RootElement))
            {
                document.Dispose();
                return No(AppHttpNotJson.DuplicateName, "An object in the reply has a member of one name twice: whichever were read, the other would be lost, so no field of the reply is read.");
            }
        }
        catch (InvalidOperationException)
        {
            document.Dispose();
            return No(AppHttpNotJson.NotText, "A name in the reply is not Unicode text.");
        }
        return new AppHttpJson(document, null, null);
    }

    /// <summary>Whether any object in <paramref name="value"/> has a member of one name twice.</summary>
    private static bool Twice(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in value.EnumerateObject())
                if (!seen.Add(p.Name) || Twice(p.Value)) return true;
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray())
                if (Twice(item)) return true;
        return false;
    }

    public void Dispose() => Document?.Dispose();
}

/// <summary>One thing compared, before it has its place in the order of doing: what evidence says of it, and the driver's own reason where it has one.</summary>
/// <param name="Outcome">An <see cref="AssertionOutcome"/>.</param>
/// <param name="Actual">What was seen, as canonical JSON, as evidence keeps it ("null" for what was not there or not looked at).</param>
/// <param name="Why">Why, where the comparison itself doesn't say: the reply was not JSON, the value can't be kept. The driver's words, quoting nothing of the reply.</param>
internal sealed record AppHttpSeen(string Outcome, string Actual, bool Absent = false, AppCut? Cut = null, string? Why = null)
{
    public static AppHttpSeen NotObserved(string? why = null) => new(AssertionOutcome.NotObserved, "null", Why: why);
}

/// <summary>
/// How the HTTP driver compares what a reply held with what the approved scenario expects, and how it writes what
/// it saw. The comparison itself is the one every driver and the judge use (<see cref="AppExpect.Holds"/>): nothing
/// is compared here in a way of the driver's own. What is decided here is said once:
/// <list type="bullet">
/// <item>Missing is not null. A declared field that is not in the reply is reported as not there
/// (<see cref="AppAssertion.Absent"/>) and holds only where the scenario expects it not to be there; a field that
/// is there as null is reported as null and is not absent.</item>
/// <item>Numbers are compared by their digits (<see cref="Canonical.Number(string)"/>), never through a double or a
/// decimal: 1, 1.0 and 1e0 are one number, 9007199254740993 is not 9007199254740992, and a number of more digits
/// than a record keeps (<see cref="Canonical.MaxDigits"/>) equals nothing and is reported as not looked at, since
/// evidence has no way to write it.</item>
/// <item>Texts are compared ordinally, character for character: nothing is trimmed, folded or normalised. A header's
/// value is compared the same way, as the text it was sent as; several lines of one header are one text, joined
/// with ", ".</item>
/// <item>A list is compared as the scenario says and in no other way: <c>"order": "exact"</c> or <c>"any"</c> with
/// its items, or by how many of its items have given fields. A scenario can't leave the order unsaid, so the driver
/// has no order of its own to fall back on.</item>
/// <item>A sort is part of a value: the text "1" is not the number 1.</item>
/// <item>A reply that is not read as JSON (<see cref="AppHttpJson"/>) has no field that can be read. Each field
/// the scenario declares is then reported as not there and failed, with the reason kept beside it; but for a field
/// the scenario expects not to be there, which is reported as not looked at: a body that can't be read doesn't
/// show that something is missing from it.</item>
/// <item>What was seen is written as evidence keeps it: canonical JSON of at most <see cref="FactObject.MaxText"/>
/// characters. A longer text is kept as its beginning with <see cref="AppCut"/> (cut between two characters, as far
/// as may be, with the whole's length and digest), and is still compared whole here. Anything else that long, a
/// list or an object, can't be kept, and is reported as not looked at.</item>
/// </list>
/// </summary>
internal static class AppHttpCompare
{
    /// <summary>A text as evidence keeps it: whole where it fits, and otherwise its beginning with how long the whole was and its digest (<see cref="AppCut"/>).</summary>
    public static (string Actual, AppCut? Cut) Text(string text)
    {
        var whole = Canonical.Text(JsonValue.Create(text));
        if (whole.Length <= FactObject.MaxText) return (whole, null);
        var written = 2;   // its two quotes
        var end = 0;
        while (end < text.Length)
        {
            var c = text[end];
            var pair = char.IsHighSurrogate(c) && end + 1 < text.Length && char.IsLowSurrogate(text[end + 1]);
            var cost = pair ? 2 : c is '"' or '\\' ? 2 : c < ' ' ? 6 : 1;
            if (written + cost > FactObject.MaxText) break;
            written += cost;
            end += pair ? 2 : 1;
        }
        return (Canonical.Text(JsonValue.Create(text[..end])), new AppCut(text.Length, "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))));
    }

    /// <summary>A value of the reply as evidence keeps it; null when evidence has no way to write it (a number of too many digits, a list or an object too long, a text that is not Unicode).</summary>
    public static (string Actual, AppCut? Cut)? Kept(JsonElement value)
    {
        try
        {
            if (value.ValueKind == JsonValueKind.String) return Text(value.GetString()!);
            var written = Canonical.Text(value);
            return written.Length <= FactObject.MaxText ? (written, null) : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FactRefused or ArgumentException or EncoderFallbackException) { return null; }
    }

    private const string CantKeep = "What was seen can't be written as evidence keeps it (a number of too many digits, a list or an object too long, or a text that is not Unicode), so it is reported as not looked at.";

    private static bool Holds(JsonElement expected, JsonElement? actual, IReadOnlyDictionary<string, string> captured)
    {
        // A text that is not Unicode, or a number that can't be read, is the same as nothing.
        try { return AppExpect.Holds(expected, actual, captured); }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException) { return false; }
    }

    private static string Word(bool held) => held ? AssertionOutcome.Held : AssertionOutcome.Failed;

    /// <summary>The reply's status against the one expected: a whole number, compared as a number.</summary>
    public static AppHttpSeen Status(JsonElement expected, int status) =>
        new(Word(AppExpect.Whole(expected) == status), status.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>A header of the reply (null where it has none of that name) against the text expected.</summary>
    public static AppHttpSeen Header(JsonElement expected, string? value)
    {
        if (value == null) return new AppHttpSeen(AssertionOutcome.Failed, "null", Absent: true);
        var (actual, cut) = Text(value);
        return new AppHttpSeen(Word(expected.ValueKind == JsonValueKind.String && string.Equals(expected.GetString(), value, StringComparison.Ordinal)), actual, Cut: cut);
    }

    /// <summary>
    /// The field at <paramref name="path"/> of the reply against what the scenario expects of it.
    /// <paramref name="json"/>: the reply's body as it was read; <paramref name="captured"/>: what earlier steps kept, each whole.
    /// </summary>
    public static AppHttpSeen Field(JsonElement expected, AppHttpJson json, string path, IReadOnlyDictionary<string, string> captured)
    {
        var wantsAbsent = expected.ValueKind == JsonValueKind.Object && expected.TryGetProperty("absent", out _);
        if (json.Document is not { } document)
            return wantsAbsent ? AppHttpSeen.NotObserved(json.Why + " Whether the field is missing can't be seen in a body that isn't read.")
                : new AppHttpSeen(AssertionOutcome.Failed, "null", Absent: true, Why: json.Why);
        if (AppExpect.Field(document.RootElement, path) is not { } value) return new AppHttpSeen(Word(Holds(expected, null, captured)), "null", Absent: true);
        return Kept(value) is { } kept ? new AppHttpSeen(Word(Holds(expected, value, captured)), kept.Actual, Cut: kept.Cut) : AppHttpSeen.NotObserved(CantKeep);
    }

    /// <summary>
    /// What a step keeps of the field at <paramref name="path"/>: held when the field is there as a text or a
    /// number, as the judge holds it. <paramref name="whole"/> is then the value whole, as canonical JSON, for
    /// later steps to be filled and compared with; null where nothing is kept.
    /// </summary>
    public static AppHttpSeen Capture(AppHttpJson json, string path, out string? whole)
    {
        whole = null;
        if (json.Document is not { } document) return new AppHttpSeen(AssertionOutcome.Failed, "null", Absent: true, Why: json.Why);
        if (AppExpect.Field(document.RootElement, path) is not { } value) return new AppHttpSeen(AssertionOutcome.Failed, "null", Absent: true);
        if (Kept(value) is not { } kept) return AppHttpSeen.NotObserved(CantKeep);
        var keeps = value.ValueKind is JsonValueKind.String or JsonValueKind.Number;
        if (keeps) whole = Canonical.Text(value);
        return new AppHttpSeen(Word(keeps), kept.Actual, Cut: kept.Cut);
    }
}
