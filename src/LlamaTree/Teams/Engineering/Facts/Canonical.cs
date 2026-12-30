using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering.Facts;

/// <summary>
/// The one form the kept facts of a pull request and of a test of the running application are compared and
/// fingerprinted in. Two records say the same exactly when their canonical texts are the same, whatever order their
/// properties were written in and however a number or a text was spelled:
/// <list type="bullet">
/// <item>an object's properties in the order of their names (ordinal), with nothing between them;</item>
/// <item>a list in the order it has: a record that holds a set puts it in order itself before it is written;</item>
/// <item>something absent as <c>null</c>, written, never left out;</item>
/// <item>a number in plain digits with no exponent and nothing that doesn't count (1.0 and 1e0 are 1, -0 is 0): at
/// most <see cref="MaxDigits"/> digits that count, of which at most <see cref="MaxDigits"/> before the point and at
/// most <see cref="MaxDigits"/> after it. Every number that is accepted has one text, and no two share one; a number
/// outside that (1e400, 1e-30, a thirtieth digit) has no canonical text and is refused, never rounded to a neighbour;</item>
/// <item>a text with only the quote, the backslash and what is below a space escaped, the rest as it is, in UTF-8.</item>
/// </list>
/// When something was observed is no part of it: a record leaves that out of what it gives here, so that the same
/// facts read twice are one thing.
/// </summary>
internal static class Canonical
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>The canonical text of <paramref name="node"/>.</summary>
    public static string Text(JsonNode? node) => node == null ? "null" : Text(JsonSerializer.SerializeToElement(node));

    /// <summary>The canonical text of <paramref name="value"/>.</summary>
    public static string Text(JsonElement value)
    {
        var text = new StringBuilder();
        Write(text, value);
        return text.ToString();
    }

    /// <summary>
    /// "sha256:" and the SHA-256, in lower case, of the kind of record, a line feed and the canonical text in UTF-8.
    /// The kind is part of it, so that the same contents as two kinds of record are never one identity.
    /// </summary>
    public static string Digest(string kind, JsonNode? node) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Utf8.GetBytes(kind + "\n" + Text(node))));

    /// <summary>Whether <paramref name="text"/> is a digest as <see cref="Digest"/> writes one, whole.</summary>
    public static bool IsDigest(string? text) => text is { Length: 71 } && text.StartsWith("sha256:", StringComparison.Ordinal) && text.AsSpan(7).IndexOfAnyExcept("0123456789abcdef") < 0;

    private static void Write(StringBuilder text, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                text.Append('{');
                var first = true;
                foreach (var p in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!first) text.Append(',');
                    first = false;
                    Write(text, p.Name);
                    text.Append(':');
                    Write(text, p.Value);
                }
                text.Append('}');
                break;
            case JsonValueKind.Array:
                text.Append('[');
                var start = true;
                foreach (var item in value.EnumerateArray())
                {
                    if (!start) text.Append(',');
                    start = false;
                    Write(text, item);
                }
                text.Append(']');
                break;
            case JsonValueKind.String: Write(text, value.GetString()!); break;
            case JsonValueKind.Number: text.Append(Number(value)); break;
            case JsonValueKind.True: text.Append("true"); break;
            case JsonValueKind.False: text.Append("false"); break;
            default: text.Append("null"); break;
        }
    }

    /// <summary>How many digits of a number are kept: those that count, those before the point, and those after it, each at most this.</summary>
    public const int MaxDigits = 28;

    private static string Number(JsonElement value)
    {
        var raw = value.GetRawText();
        return Number(raw) ?? throw new FactRefused(FactProblem.Invalid, $"The number {(raw.Length > 80 ? raw[..80] + "…" : raw)} can't be kept exactly: {NumberRule}");
    }

    /// <summary>What a number has to be to be kept, in words.</summary>
    public const string NumberRule = "a number is kept with at most 28 digits that count, at most 28 before the point and at most 28 after it.";

    /// <summary>
    /// The canonical text of a number as JSON writes it (<paramref name="raw"/>), worked out from its digits and
    /// never through a binary or rounded form; null when it is not one that is kept (see <see cref="MaxDigits"/>),
    /// or not a JSON number at all.
    /// </summary>
    public static string? Number(string raw)
    {
        var s = raw.AsSpan();
        var negative = s.Length > 0 && s[0] == '-';
        if (negative) s = s[1..];
        var e = s.IndexOfAny('e', 'E');
        var mantissa = e < 0 ? s : s[..e];
        long exponent = 0;
        // An exponent of more digits than this moves the point further than any number that is kept, unless the number is 0.
        var beyond = false;
        if (e >= 0)
        {
            var written = s[(e + 1)..];
            if (written.Length == 0 || !long.TryParse(written, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent) || Math.Abs(exponent) > 100000) beyond = true;
            if (written.Length == 0 || written.TrimStart("+-").IndexOfAnyExcept("0123456789") >= 0 || written.TrimStart("+-").Length == 0) return null;
        }
        var point = mantissa.IndexOf('.');
        var whole = point < 0 ? mantissa : mantissa[..point];
        var fraction = point < 0 ? [] : mantissa[(point + 1)..];
        if (whole.Length == 0 || whole.IndexOfAnyExcept("0123456789") >= 0 || fraction.IndexOfAnyExcept("0123456789") >= 0 || point >= 0 && fraction.Length == 0) return null;
        // The digits with no point, and where the point stands among them.
        var digits = string.Concat(whole, fraction).AsSpan();
        var leading = digits.IndexOfAnyExcept('0');
        if (leading < 0) return "0";
        if (beyond) return null;
        var at = whole.Length + exponent - leading;
        digits = digits[leading..].TrimEnd('0');
        if (digits.Length > MaxDigits || at > MaxDigits || digits.Length - at > MaxDigits) return null;
        var place = (int)at;
        var text = place <= 0 ? "0." + new string('0', -place) + digits.ToString()
            : place >= digits.Length ? digits.ToString() + new string('0', place - digits.Length)
            : string.Concat(digits[..place], ".", digits[place..]);
        return negative ? "-" + text : text;
    }

    /// <summary>
    /// Whether <paramref name="text"/> is JSON already in the canonical form, as a record keeps a value it doesn't
    /// read into (what a step is given, what was seen): with <paramref name="anObject"/>, a JSON object. Never throws.
    /// </summary>
    public static bool IsCanonical(string? text, bool anObject = false)
    {
        if (text == null) return false;
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = FactObject.MaxDepth });
            return (!anObject || document.RootElement.ValueKind == JsonValueKind.Object) && Text(document.RootElement) == text;
        }
        catch (Exception ex) when (ex is JsonException or FactRefused or InvalidOperationException) { return false; }
    }

    private static void Write(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (var c in value)
        {
            if (c == '"') text.Append("\\\"");
            else if (c == '\\') text.Append("\\\\");
            else if (c < ' ') text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else text.Append(c);
        }
        text.Append('"');
    }
}

/// <summary>
/// Git's names for a commit or a tree. Only the full one is an identity (40 hexadecimal digits, or 64 in a repository
/// that uses SHA-256, in lower case as git writes them): a short name, a branch and a tag can each come to mean
/// something else, and are for showing only.
/// </summary>
internal static class GitIds
{
    /// <summary>Whether <paramref name="id"/> is a full object id.</summary>
    public static bool Full(string? id) => id is { Length: 40 or 64 } && id.AsSpan().IndexOfAnyExcept("0123456789abcdef") < 0;

    /// <summary>The first twelve digits, to show. Never kept and never compared.</summary>
    public static string Short(string? id) => id == null ? "none" : id.Length > 12 ? id[..12] : id;
}

/// <summary>Why a kept fact couldn't be read.</summary>
internal static class FactProblem
{
    /// <summary>It isn't one whole JSON object, or is larger or deeper than any record is.</summary>
    public const string NotJson = "notJson";
    /// <summary>A property is there twice: whichever a reader took, the other would be lost.</summary>
    public const string Duplicate = "duplicateProperty";
    /// <summary>A value that has to be there isn't. Something that may be absent has to be written as null.</summary>
    public const string Missing = "missingValue";
    /// <summary>A value is there and isn't what it has to be (a short name where a full id belongs, a word this version doesn't have).</summary>
    public const string Invalid = "invalidValue";
    /// <summary>A property this version of the record doesn't have.</summary>
    public const string Unknown = "unknownProperty";
    /// <summary>It was written by a newer LlamaTree. It is never read as the shape this one knows.</summary>
    public const string Newer = "newerVersion";
    /// <summary>Its version is none there ever was.</summary>
    public const string Version = "unknownVersion";
    /// <summary>The fingerprint kept with it isn't the fingerprint of what it holds.</summary>
    public const string Fingerprint = "fingerprintMismatch";
}

/// <summary>What reading a kept fact came to: the record, or the problem (a <see cref="FactProblem"/>) and why in words. Never part of a record.</summary>
internal sealed record FactRead<T>(T? Value, string? Problem = null, string? Why = null) where T : class;

/// <summary>A kept fact that can't be read, and why: what <see cref="FactObject.Read"/> turns into a <see cref="FactRead{T}"/>.</summary>
internal sealed class FactRefused(string problem, string why) : Exception(why)
{
    public string Problem { get; } = problem;
}

/// <summary>
/// One JSON object of a kept fact, read strictly: every property that is taken is marked, and <see cref="Done"/>
/// refuses any that wasn't. A value that has to be there and isn't is <see cref="FactProblem.Missing"/> (so is null
/// where null isn't allowed); one of the wrong sort is <see cref="FactProblem.Invalid"/>. The methods ending in
/// "OrNull" still need the property written: something absent is said to be.
/// </summary>
internal sealed class FactObject
{
    /// <summary>No text of a record is longer than this, no list longer than <see cref="MaxItems"/>, no file larger than <see cref="MaxBytes"/>.</summary>
    public const int MaxText = 4000, MaxItems = 2000, MaxBytes = 4 * 1024 * 1024, MaxDepth = 32;

    private readonly JsonElement _value;
    private readonly string _where;
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);

    private FactObject(JsonElement value, string where) => (_value, _where) = (value, where);

    /// <summary>
    /// <paramref name="json"/> read as a record of <paramref name="what"/> whose versions up to
    /// <paramref name="schema"/> this LlamaTree knows. The version is looked at before anything else, so that a newer
    /// record is refused as newer and never for what it holds that this one doesn't know.
    /// </summary>
    public static FactRead<T> Read<T>(string? json, string what, int schema, Func<FactObject, T> read) where T : class
    {
        try
        {
            if (json == null || Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new FactRefused(FactProblem.NotJson, $"{what} is not one JSON object of a size a record has: {MaxBytes} bytes at most, as UTF-8.");
            JsonDocument document;
            try { document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxDepth }); }
            catch (JsonException ex) { throw new FactRefused(FactProblem.NotJson, $"{what} is not whole JSON: {ex.Message}"); }
            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object) throw new FactRefused(FactProblem.NotJson, $"{what} is not a JSON object.");
                // The version before anything else, whatever else is in it: a newer record may hold what this one would
                // refuse for other reasons, and it is refused as newer. Where the version is there twice, the newest is believed.
                foreach (var p in document.RootElement.EnumerateObject())
                    if (p.NameEquals("schema") && p.Value.ValueKind == JsonValueKind.Number && double.TryParse(p.Value.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out var said) && said > schema)
                        throw new FactRefused(FactProblem.Newer, $"{what} was written by a newer LlamaTree (version {Shown(p.Value.GetRawText())} of the record; this one reads up to {schema}). It isn't read as an older one: update LlamaTree to open it.");
                Twice(document.RootElement, what);
                var o = new FactObject(document.RootElement, what);
                if (!o._value.TryGetProperty("schema", out var v) || v.ValueKind == JsonValueKind.Null) throw new FactRefused(FactProblem.Missing, $"{what} doesn't say which version of the record it is (\"schema\"), so nothing says what shape it has.");
                var version = o.Int("schema", int.MinValue, int.MaxValue);
                if (version > schema) throw new FactRefused(FactProblem.Newer, $"{what} was written by a newer LlamaTree (version {version} of the record; this one reads up to {schema}). It isn't read as an older one: update LlamaTree to open it.");
                if (version < 1) throw new FactRefused(FactProblem.Version, $"{what} says it is version {version} of the record, and there is no such version.");
                var value = read(o);
                o.Done();
                return new FactRead<T>(value);
            }
        }
        catch (FactRefused refused) { return new FactRead<T>(null, refused.Problem, refused.Message); }
        // A text that isn't Unicode (half of a pair) can't be put in the canonical form.
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or EncoderFallbackException or ArgumentException or FormatException) { return new FactRead<T>(null, FactProblem.Invalid, $"{what} holds a value that can't be read: {ex.Message}"); }
    }

    private static void Twice(JsonElement value, string where)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in value.EnumerateObject())
            {
                if (!seen.Add(p.Name)) throw new FactRefused(FactProblem.Duplicate, $"{where} has \"{Shown(p.Name)}\" twice. Whichever of the two was meant, the other would be lost, so neither is read.");
                Twice(p.Value, where + "." + Shown(p.Name));
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            var i = 0;
            foreach (var item in value.EnumerateArray()) Twice(item, $"{where}[{i++}]");
        }
        // A number that can't be kept exactly, wherever it is: it would be compared and fingerprinted as another number.
        else if (value.ValueKind == JsonValueKind.Number && Canonical.Number(value.GetRawText()) == null)
            throw new FactRefused(FactProblem.Invalid, $"{where} is the number {Shown(value.GetRawText())}, which can't be kept exactly: {Canonical.NumberRule}");
    }

    private static string Shown(string text) => text.Length > 80 ? text[..80] + "…" : text;

    private FactRefused No(string problem, string name, string why) => new(problem, $"{_where}: \"{name}\" {why}");

    private JsonElement? Take(string name, bool nullable, bool optional = false)
    {
        _taken.Add(name);
        if (!_value.TryGetProperty(name, out var v)) return optional ? null : throw No(FactProblem.Missing, name, nullable ? "is not there. Something absent is written as null, so that it is known to be absent and not lost." : "is not there.");
        if (v.ValueKind == JsonValueKind.Null) return nullable || optional ? null : throw No(FactProblem.Missing, name, "has no value.");
        return v;
    }

    /// <summary>Refuses any property nothing took: one this version of the record doesn't have.</summary>
    public void Done()
    {
        foreach (var p in _value.EnumerateObject())
            if (!_taken.Contains(p.Name)) throw new FactRefused(FactProblem.Unknown, $"{_where}: \"{Shown(p.Name)}\" is not part of this version of the record.");
    }

    /// <summary>The properties nothing has taken yet, each then taken: for a part whose other properties are kept as they are.</summary>
    public IReadOnlyList<JsonProperty> Rest()
    {
        var rest = _value.EnumerateObject().Where(p => !_taken.Contains(p.Name)).ToList();
        foreach (var p in rest) _taken.Add(p.Name);
        return rest;
    }

    private string TextOf(string name, JsonElement v, int max)
    {
        if (v.ValueKind != JsonValueKind.String) throw No(FactProblem.Invalid, name, "is not a text.");
        var s = v.GetString()!;
        if (s.Length == 0 || s.Length > max || string.IsNullOrWhiteSpace(s)) throw No(FactProblem.Invalid, name, s.Length > max ? $"is longer than {max} characters." : "is empty.");
        return s;
    }

    public string Text(string name, int max = MaxText) => TextOf(name, Take(name, false)!.Value, max);
    public string? TextOrNull(string name, int max = MaxText) => Take(name, true) is { } v ? TextOf(name, v, max) : null;
    /// <summary>As <see cref="TextOrNull"/>, for a file a person writes: the property may be left out.</summary>
    public string? TextIfAny(string name, int max = MaxText) => Take(name, true, optional: true) is { } v ? TextOf(name, v, max) : null;

    private int IntOf(string name, JsonElement v, int min, int max)
    {
        // A whole number however it is spelled (30, 30.0, 3e1), and nothing else.
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetDecimal(out var d) || d != decimal.Truncate(d) || d < min || d > max) throw No(FactProblem.Invalid, name, min == int.MinValue ? "is not a whole number." : $"is not a whole number from {min} to {max}.");
        return (int)d;
    }

    public int Int(string name, int min = 1, int max = int.MaxValue) => IntOf(name, Take(name, false)!.Value, min, max);
    public int? IntOrNull(string name, int min = 1, int max = int.MaxValue) => Take(name, true) is { } v ? IntOf(name, v, min, max) : null;
    public int? IntIfAny(string name, int min = 1, int max = int.MaxValue) => Take(name, true, optional: true) is { } v ? IntOf(name, v, min, max) : null;

    public long Long(string name, long min = 0)
    {
        var v = Take(name, false)!.Value;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetDecimal(out var d) || d != decimal.Truncate(d) || d < min || d > long.MaxValue) throw No(FactProblem.Invalid, name, "is not a whole number.");
        return (long)d;
    }

    private bool BoolOf(string name, JsonElement v) => v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw No(FactProblem.Invalid, name, "is neither true nor false.");
    public bool Bool(string name) => BoolOf(name, Take(name, false)!.Value);
    public bool? BoolOrNull(string name) => Take(name, true) is { } v ? BoolOf(name, v) : null;

    /// <summary>
    /// A time as it is written for a record: UTC, in the round-trip form ("2030-01-15T08:05:00.0000000Z"). A time with
    /// no zone, or in another form, is not one anybody can compare.
    /// </summary>
    public DateTime Time(string name)
    {
        var s = Text(name, 40);
        return s.EndsWith('Z') && DateTime.TryParseExact(s, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) && at.Kind == DateTimeKind.Utc ? at
            : throw No(FactProblem.Invalid, name, "is not a time in UTC as a record writes one (2030-01-15T08:05:00.0000000Z).");
    }

    public FactObject Object(string name) => ObjectOf(name, Take(name, false)!.Value);
    public FactObject? ObjectOrNull(string name) => Take(name, true) is { } v ? ObjectOf(name, v) : null;
    public FactObject? ObjectIfAny(string name) => Take(name, true, optional: true) is { } v ? ObjectOf(name, v) : null;
    private FactObject ObjectOf(string name, JsonElement v) => v.ValueKind == JsonValueKind.Object ? new FactObject(v, _where + "." + name) : throw No(FactProblem.Invalid, name, "is not an object.");

    /// <summary>A list of objects, each read by <paramref name="read"/> and then held to have nothing else in it.</summary>
    public IReadOnlyList<T> List<T>(string name, Func<FactObject, T> read) => [.. Items(name, false).Select((v, i) =>
    {
        if (v.ValueKind != JsonValueKind.Object) throw No(FactProblem.Invalid, name, $"has something at {i} that is not an object.");
        var o = new FactObject(v, $"{_where}.{name}[{i}]");
        var item = read(o);
        o.Done();
        return item;
    })];

    /// <summary>A list of texts.</summary>
    public IReadOnlyList<string> Texts(string name, bool optional = false, int max = MaxText) => [.. Items(name, optional).Select(v => TextOf(name, v, max))];

    private List<JsonElement> Items(string name, bool optional)
    {
        if (Take(name, false, optional) is not { } v) return [];
        if (v.ValueKind != JsonValueKind.Array) throw No(FactProblem.Invalid, name, "is not a list.");
        if (v.GetArrayLength() > MaxItems) throw No(FactProblem.Invalid, name, $"has more than {MaxItems} things in it.");
        return [.. v.EnumerateArray()];
    }

    /// <summary>
    /// Any JSON value, kept as its canonical text ("null" for null) of <paramref name="max"/> characters at most. The
    /// property has to be there. A record that holds something longer than any other text may be says how long with
    /// a number of its own (<c>AppEvidence.MaxValue</c>); the file as a whole is still <see cref="MaxBytes"/> at most.
    /// </summary>
    public string Json(string name, int max = MaxText)
    {
        _taken.Add(name);
        return _value.TryGetProperty(name, out var v) ? Bounded(name, Canonical.Text(v), max) : throw No(FactProblem.Missing, name, "is not there.");
    }

    /// <summary>A JSON object kept as its canonical text; null when the property is left out.</summary>
    public string? JsonObjectIfAny(string name)
    {
        if (Take(name, true, optional: true) is not { } v) return null;
        return v.ValueKind == JsonValueKind.Object ? Bounded(name, Canonical.Text(v)) : throw No(FactProblem.Invalid, name, "is not an object.");
    }

    /// <summary>What a kept value may be at most, as canonical text: more than that is not something a scenario or a go holds.</summary>
    public string Bounded(string name, string canonical, int max = MaxText) => canonical.Length <= max ? canonical : throw No(FactProblem.Invalid, name, $"is more than {max} characters as it is kept.");

    /// <summary>Refuses the record: <paramref name="why"/> says what about <paramref name="name"/> isn't what it has to be.</summary>
    public FactRefused Invalid(string name, string why) => No(FactProblem.Invalid, name, why);

    /// <summary>Refuses the record as a whole: each value is of the right sort, and together they aren't a record. <paramref name="why"/> says what isn't.</summary>
    public FactRefused NotWhole(string why) => new(FactProblem.Invalid, $"{_where} is not whole. {why}");
}

/// <summary>What the records of kept facts are held to, said one way wherever one is found not to be whole.</summary>
internal static class FactRules
{
    /// <summary>A name something is known by: letters, digits, and . _ - between them, no spaces, at most 200 characters.</summary>
    public static bool Name(string? text) => text is { Length: > 0 and <= 200 } && char.IsAsciiLetterOrDigit(text[0]) && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    /// <summary>An id something outside gave (a provider's, the host's): something to see, with no space or control character in it.</summary>
    public static bool Id(string? text) => text is { Length: > 0 and <= 400 } && text.All(c => c > ' ' && c != 0x7f);

    /// <summary>Some words: not empty, not only spaces.</summary>
    public static bool Words(string? text) => text is { Length: <= FactObject.MaxText } && !string.IsNullOrWhiteSpace(text);

    /// <summary>A host by its canonical name: lower case, no scheme, no port, no path.</summary>
    public static bool Host(string? text) => text is { Length: > 0 and <= 253 } && char.IsAsciiLetterOrDigit(text[0]) && char.IsAsciiLetterOrDigit(text[^1])
        && text.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-') && !text.Contains("..", StringComparison.Ordinal);

    /// <summary>A ref in full ("refs/heads/main"): a branch's name alone is not one, and can come to mean another thing.</summary>
    public static bool Ref(string? text) => text is { Length: > 5 and <= 400 } && text.StartsWith("refs/", StringComparison.Ordinal) && text[^1] is not ('/' or '.')
        && text.All(c => c > ' ' && c != 0x7f && c is not ('~' or '^' or ':' or '?' or '*' or '[' or '\\')) && !text.Contains("..", StringComparison.Ordinal) && !text.Contains("//", StringComparison.Ordinal)
        && !text.Contains("@{", StringComparison.Ordinal) && !text.EndsWith(".lock", StringComparison.Ordinal);

    /// <summary>A path, or a folder ending in "/", inside the repository: forward slashes, no way out of it.</summary>
    public static bool Path(string? text) => text is { Length: > 0 and <= 400 } && text[0] != '/' && !text.Contains('\\') && !text.Contains(':') && text.All(c => c >= ' ' && c != 0x7f)
        && text.Split('/').All(part => part is not (".." or "."));

    /// <summary>The first thing two of <paramref name="items"/> share a key in, or null when each is there once.</summary>
    public static string? Twice<T>(IEnumerable<T> items, Func<T, string> key)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items) if (key(item) is var k && !seen.Add(k)) return k;
        return null;
    }

    /// <summary>A time as a record writes it: UTC, in the round-trip form.</summary>
    /// <remarks>A time that doesn't say which zone it is in is taken to be UTC already, and is never moved by where the machine is; a local time is the moment it is.</remarks>
    public static string Time(DateTime at) => (at.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : at.ToUniversalTime()).ToString("o", CultureInfo.InvariantCulture);

    /// <summary>A list of texts as JSON, in the order given.</summary>
    public static JsonArray Array(IEnumerable<string> items) => new([.. items.Select(i => (JsonNode?)i)]);

    /// <summary>A set of texts as JSON: in one order (ordinal), whatever order it was gathered in.</summary>
    public static JsonArray Set(IEnumerable<string> items) => Array(items.Order(StringComparer.Ordinal));

    /// <summary>Canonical JSON text kept in a record, as a node again.</summary>
    public static JsonNode? Node(string canonical) => JsonNode.Parse(canonical);
}
