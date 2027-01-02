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
    /// <summary>The reply doesn't say it is JSON: its Content-Type is not there, is neither application/json nor a type ending in "+json", or is said twice in two ways.</summary>
    public const string ContentType = "contentType";
    /// <summary>It says it is JSON in another encoding than UTF-8, or says its encoding twice.</summary>
    public const string Charset = "charset";
    /// <summary>It says its body is packed (a Content-Encoding other than "identity"). The driver asks for none and unpacks none.</summary>
    public const string Encoding = "contentEncoding";
    /// <summary>Its bytes are not UTF-8, or begin with a mark of byte order.</summary>
    public const string NotUtf8 = "notUtf8";
    /// <summary>It is not one whole JSON value: empty, cut short, with something after its end, a comment or a comma left over.</summary>
    public const string Syntax = "syntax";
    /// <summary>An object in it has a member of one name twice: whichever a reader took, the other would be lost.</summary>
    public const string DuplicateName = "duplicateName";
    /// <summary>A text in it is not Unicode (half of a pair standing alone).</summary>
    public const string NotText = "notText";

    /// <summary>
    /// The two that are no finding about the reply but a limit of the driver's own: the body is longer than is read
    /// (<see cref="AppHttpPolicy.MaxResponseBytes"/>), or nested deeper than is read (<see cref="AppHttpJson.MaxDepth"/>).
    /// What they keep from being seen was not looked at; nothing is said to be missing or wrong by them.
    /// </summary>
    public const string TooLong = "tooLong", TooDeep = "tooDeep";
}

/// <summary>
/// Why something the scenario expects is reported as it is, where the comparison itself doesn't say: one word, kept
/// beside the go with each thing compared (<see cref="AppHttpCompared.Reason"/>). The evidence record has no place
/// for it, so it is not in the evidence.
/// </summary>
internal static class AppHttpWhy
{
    /// <summary>Failed: the reply was answered whole and its body is not JSON where the scenario expects fields of JSON. Which rule it broke is an <see cref="AppHttpNotJson"/>, in <see cref="AppHttpCompared.Rule"/>.</summary>
    public const string NotJson = "notJson";
    /// <summary>Not looked at: the body is longer, or deeper, than the driver reads. The limit is named in <see cref="AppHttpCompared.Rule"/> (<see cref="AppHttpNotJson.TooLong"/>, <see cref="AppHttpNotJson.TooDeep"/>).</summary>
    public const string OverLimit = "overLimit";
    /// <summary>
    /// The value was read whole and the evidence record has no way to keep it (see <see cref="AppHttpCompare.Kept"/>).
    /// Of a field that is expected: not looked at. Of what a step keeps: failed, since a value that can't be kept is
    /// none a later step can be given.
    /// </summary>
    public const string TooLargeToKeep = "tooLargeToKeep";
    /// <summary>Not looked at: the reply's status was read and its body did not come whole.</summary>
    public const string BodyLost = "bodyLost";

    /// <summary>Those that are a limit of the driver's or of the record's, and not something seen of the application: a go with one of them did not see everything, and is no whole go.</summary>
    public static bool Limit(string outcome, string? reason) => outcome == AssertionOutcome.NotObserved && reason is OverLimit or TooLargeToKeep;
}

/// <summary>
/// A reply's body read as JSON, strictly, or why it isn't read as that. Never an exception: an application that
/// answers with a page, with half a document or with a member twice has answered, and what it answered is said.
/// <list type="bullet">
/// <item>The reply has to say it is JSON (Content-Type application/json, or a type ending in "+json", with UTF-8 as
/// its charset where it names one, and named once). The header sent twice with the same words is read as sent
/// once; sent twice with different words it says nothing. A body that would read as JSON under another type is
/// not taken for JSON.</item>
/// <item>The body is as it was sent: a reply that says it is packed (Content-Encoding) is not unpacked, and is not JSON.</item>
/// <item>The bytes are UTF-8 with no mark of byte order, one whole JSON value with nothing after it, no comment, no
/// comma left over.</item>
/// <item>A member's name stands once in its object, compared character for character once what is escaped in it is
/// read ("a" and "\u0061" are one name). A document with a name twice is refused whole: no field of it is read,
/// neither the first of the two nor the last.</item>
/// <item>At most <see cref="MaxDepth"/> deep. That is the driver's own limit, like the length that is read, and
/// neither is a finding about the reply (<see cref="Limit"/>).</item>
/// </list>
/// </summary>
internal sealed class AppHttpJson : IDisposable
{
    /// <summary>
    /// How deep a body is read: 30, an object or a list in the body counted as one each (a body that is one object
    /// of plain values is 1 deep). A value compared is a field of the body, so it is at most 29 deep, and the
    /// evidence record puts three more around it (the record, its list of things seen, the thing seen): 32, which is
    /// as deep as a record is read (<see cref="FactObject.MaxDepth"/>). So whatever is read here can be kept, as far
    /// as its depth goes, and read back.
    /// </summary>
    public const int MaxDepth = FactObject.MaxDepth - 2;

    private static readonly UTF8Encoding Strict = new(false, true);

    private AppHttpJson(JsonDocument? document, string? problem, string? why) => (Document, Problem, Why) = (document, problem, why);

    /// <summary>The document, where the body is read as JSON; null where it isn't.</summary>
    public JsonDocument? Document { get; }
    /// <summary>An <see cref="AppHttpNotJson"/> where the body isn't read as JSON; null where it is.</summary>
    public string? Problem { get; }
    /// <summary>The same in the driver's own words, which quote nothing the application wrote.</summary>
    public string? Why { get; }
    /// <summary>The body isn't read because of a limit of the driver's own (too long, too deep): nothing is known of what it holds.</summary>
    public bool Limit => Problem is AppHttpNotJson.TooLong or AppHttpNotJson.TooDeep;

    private static AppHttpJson No(string problem, string why) => new(null, problem, why);

    /// <summary>What <paramref name="body"/> comes to, sent under <paramref name="contentType"/> (the header as it was written; null where there was none). <paramref name="cut"/>: the body was longer than is read.</summary>
    public static AppHttpJson Read(string? contentType, ReadOnlyMemory<byte> body, bool cut) => Read(contentType == null ? [] : [contentType], [], body, cut);

    /// <summary>The same, from every line of the two headers as they were sent.</summary>
    public static AppHttpJson Read(IReadOnlyList<string> contentTypes, IReadOnlyList<string> contentEncodings, ReadOnlyMemory<byte> body, bool cut)
    {
        var said = contentTypes.Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (said.Count == 0) return No(AppHttpNotJson.ContentType, "The reply names no content type, so it doesn't say it is JSON.");
        if (said.Count > 1) return No(AppHttpNotJson.ContentType, "The reply names its content type twice, in two ways, so it doesn't say what it is.");
        if (!MediaTypeHeaderValue.TryParse(said[0], out var type) || type.MediaType is not { } media
            || !(media.Equals("application/json", StringComparison.OrdinalIgnoreCase) || media.EndsWith("+json", StringComparison.OrdinalIgnoreCase)))
            return No(AppHttpNotJson.ContentType, "The reply's content type is not JSON's.");
        if (type.Parameters.Count(p => string.Equals(p.Name, "charset", StringComparison.OrdinalIgnoreCase)) > 1) return No(AppHttpNotJson.Charset, "The reply says twice which encoding it is in.");
        if (type.CharSet is { Length: > 0 } charset && !charset.Trim('"').Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            return No(AppHttpNotJson.Charset, "The reply says it is JSON in another encoding than UTF-8.");
        if (contentEncodings.SelectMany(e => e.Split(',')).Select(e => e.Trim()).Any(e => e.Length > 0 && !e.Equals("identity", StringComparison.OrdinalIgnoreCase)))
            return No(AppHttpNotJson.Encoding, "The reply says its body is packed (Content-Encoding). None was asked for and none is unpacked: what was sent is not JSON.");
        if (cut) return No(AppHttpNotJson.TooLong, "The reply is longer than is read: what was read of it is only its beginning, which is no document.");
        var bytes = body.Span;
        if (bytes.StartsWith("\uFEFF"u8)) return No(AppHttpNotJson.NotUtf8, "The reply begins with a mark of byte order, which JSON doesn't.");
        try { Strict.GetCharCount(bytes); }
        catch (ArgumentException) { return No(AppHttpNotJson.NotUtf8, "The reply's bytes are not UTF-8."); }
        // Read once token by token, however deep, to tell a document that is too deep from one that is none.
        int deepest;
        try
        {
            deepest = 0;
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = int.MaxValue, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });
            while (reader.Read())
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) deepest = Math.Max(deepest, reader.CurrentDepth + 1);
        }
        catch (JsonException) { return No(AppHttpNotJson.Syntax, bytes.Length == 0 ? "The reply is empty where JSON is expected." : "The reply is not one whole JSON value."); }
        if (deepest > MaxDepth)
            return No(AppHttpNotJson.TooDeep, $"The reply is nested deeper than is read ({MaxDepth.ToString(System.Globalization.CultureInfo.InvariantCulture)}, so that what is read of it can be kept).");
        JsonDocument document;
        try { document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = MaxDepth + 2, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow }); }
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
/// <param name="Reason">Why, in one word (an <see cref="AppHttpWhy"/>), where the comparison itself doesn't say.</param>
/// <param name="Rule">Which rule or limit <paramref name="Reason"/> is of (an <see cref="AppHttpNotJson"/>), where it is of one.</param>
/// <param name="Why">The same in the driver's words, quoting nothing of the reply.</param>
internal sealed record AppHttpSeen(string Outcome, string Actual, bool Absent = false, AppCut? Cut = null, string? Reason = null, string? Rule = null, string? Why = null)
{
    public static AppHttpSeen NotObserved(string? reason = null, string? rule = null, string? why = null) => new(AssertionOutcome.NotObserved, "null", Reason: reason, Rule: rule, Why: why);
}

/// <summary>
/// How the HTTP driver compares what a reply held with what the approved scenario expects, and how it writes what
/// it saw. The comparison itself is the one every driver and the judge use (<see cref="AppExpect.Holds"/>): nothing
/// is compared here in a way of the driver's own. What is decided here is said once:
/// <list type="bullet">
/// <item>Missing is not null. A declared field that is not in the reply is reported as not there
/// (<see cref="AppAssertion.Absent"/>) and holds only where the scenario expects it not to be there; a field that
/// is there as null is reported as null and is not absent. "Not there" is said only of a body that was read as
/// JSON: nothing else shows that a field is missing.</item>
/// <item>Numbers are compared by their digits (<see cref="Canonical.Number(string)"/>), never through a double or a
/// decimal: 1, 1.0 and 1e0 are one number, 9007199254740993 is not 9007199254740992. A number is kept as its
/// canonical digits, as many as a record keeps (<see cref="Canonical.MaxDigits"/>).</item>
/// <item>Texts are compared ordinally, character for character: nothing is trimmed, folded or normalised. A header's
/// value is compared the same way, as the text it was sent as; several lines of one header are one text, joined
/// with ", ".</item>
/// <item>A list is compared as the scenario says and in no other way: <c>"order": "exact"</c> or <c>"any"</c> with
/// its items, or by how many of its items have given fields. A scenario can't leave the order unsaid, so the driver
/// has no order of its own to fall back on.</item>
/// <item>A sort is part of a value: the text "1" is not the number 1.</item>
/// <item>A reply that was answered whole and whose body is not JSON (<see cref="AppHttpJson"/>: another content
/// type, packed, not UTF-8, no document, a name twice) fails every field the scenario declares of it, and what a
/// step keeps of it, with the reason <see cref="AppHttpWhy.NotJson"/> and the rule beside the go. It is written as
/// "null" and not as absent: evidence has no other way to write a failure with nothing seen.</item>
/// <item>A body the driver did not read because of a limit of its own (longer than is read, deeper than is read)
/// shows nothing: every field of it is reported as not looked at (<see cref="AppHttpWhy.OverLimit"/>), never as
/// missing and never as failed, and the go is no whole go.</item>
/// <item>What was seen is written as evidence keeps it, whole: canonical JSON of at most
/// <see cref="AppEvidence.MaxValue"/> characters, so that what it comes to can be worked out again from the record.
/// A text longer than that is kept as its beginning (<see cref="FactObject.MaxText"/> characters as it is written)
/// with <see cref="AppCut"/> (cut between two characters, as far as may be, with the whole's length and digest),
/// and is still compared whole here. Anything else that long (a list, an object), and a number of more digits than
/// a record keeps, was read whole and can't be kept: it is reported as not looked at
/// (<see cref="AppHttpWhy.TooLargeToKeep"/>), and the go is no whole go. So is what no longer fits a record's file
/// with everything seen before it in the go (the driver keeps count; see <see cref="AppHttpDriver"/>). It is not
/// called failed even where the driver saw it differ: the judge compares again from what the evidence holds, and a
/// driver's word alone is never the verdict.</item>
/// </list>
/// </summary>
internal static class AppHttpCompare
{
    /// <summary>
    /// A text as evidence keeps it: whole while it is within what a record keeps of one thing
    /// (<see cref="AppEvidence.MaxValue"/> characters as it is written), and only beyond that its beginning, as long
    /// as any other text of a record may be, with how long the whole was and its digest (<see cref="AppCut"/>).
    /// </summary>
    public static (string Actual, AppCut? Cut) Text(string text)
    {
        var whole = Canonical.Text(JsonValue.Create(text));
        if (whole.Length <= AppEvidence.MaxValue) return (whole, null);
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

    /// <summary>
    /// A value of the reply as evidence keeps it; null when evidence has no way to write it: a list or an object of
    /// more than <see cref="AppEvidence.MaxValue"/> characters in the canonical form, a number of more digits than
    /// <see cref="Canonical.MaxDigits"/> (alone or anywhere inside it), a text that is not Unicode.
    /// </summary>
    public static (string Actual, AppCut? Cut)? Kept(JsonElement value)
    {
        try
        {
            if (value.ValueKind == JsonValueKind.String) return Text(value.GetString()!);
            if (value.ValueKind == JsonValueKind.Number && Canonical.Number(value.GetRawText()) == null) return null;
            var written = Canonical.Text(value);
            return written.Length <= AppEvidence.MaxValue && Canonical.IsCanonical(written) ? (written, null) : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FactRefused or ArgumentException or EncoderFallbackException or FormatException) { return null; }
    }

    private static readonly AppHttpSeen CantKeep = AppHttpSeen.NotObserved(AppHttpWhy.TooLargeToKeep,
        why: $"What was read can't be written as evidence keeps it: a list or an object of more than {AppEvidence.MaxValue} characters, a number of more than {Canonical.MaxDigits} digits, or a text that is not Unicode. It is reported as not looked at.");

    private static bool Holds(JsonElement expected, JsonElement? actual, IReadOnlyDictionary<string, string> captured)
    {
        // A text that is not Unicode, or a number that can't be read, is the same as nothing.
        try { return AppExpect.Holds(expected, actual, captured); }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException) { return false; }
    }

    private static string Word(bool held) => held ? AssertionOutcome.Held : AssertionOutcome.Failed;

    /// <summary>What is said of anything expected of a body that is not read as JSON: not looked at where a limit of the driver's kept it from being read, failed where the reply itself is no JSON.</summary>
    private static AppHttpSeen Unread(AppHttpJson json) => json.Limit
        ? AppHttpSeen.NotObserved(AppHttpWhy.OverLimit, json.Problem, json.Why)
        : new AppHttpSeen(AssertionOutcome.Failed, "null", Reason: AppHttpWhy.NotJson, Rule: json.Problem, Why: json.Why);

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
        if (json.Document is not { } document) return Unread(json);
        if (AppExpect.Field(document.RootElement, path) is not { } value) return new AppHttpSeen(Word(Holds(expected, null, captured)), "null", Absent: true);
        return Kept(value) is { } kept ? new AppHttpSeen(Word(Holds(expected, value, captured)), kept.Actual, Cut: kept.Cut) : CantKeep;
    }

    /// <summary>
    /// What a step keeps of the field at <paramref name="path"/>: held when the field is there as a text or a
    /// number, as the judge holds it, and failed for anything else an answered reply holds there: nothing (the
    /// field is not there: absent), null, a value of another sort, a number of more digits than a record keeps, or
    /// a body that is no JSON. Not looked at only where the body was not read for a limit of the driver's own. <paramref name="whole"/> is then the value
    /// whole, as canonical JSON, for later steps to be filled and compared with (never the beginning a long text
    /// is kept as); null where nothing is kept.
    /// </summary>
    public static AppHttpSeen Capture(AppHttpJson json, string path, out string? whole)
    {
        whole = null;
        if (json.Document is not { } document) return Unread(json);
        if (AppExpect.Field(document.RootElement, path) is not { } value) return new AppHttpSeen(AssertionOutcome.Failed, "null", Absent: true);
        // Answered, whole, read: what stands there can't be kept, so the step has not kept it. That is a failure, and no limit that hides anything.
        if (Kept(value) is not { } kept) return new AppHttpSeen(AssertionOutcome.Failed, "null", Reason: AppHttpWhy.TooLargeToKeep, Why: CantKeep.Why);
        var keeps = value.ValueKind is JsonValueKind.String or JsonValueKind.Number;
        if (keeps) whole = Canonical.Text(value);
        return new AppHttpSeen(Word(keeps), kept.Actual, Cut: kept.Cut);
    }
}
