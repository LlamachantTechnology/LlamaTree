using System.Text;
using System.Text.Json.Nodes;

namespace LlamaTree.Git.GitHub;

/// <summary>
/// Takes the credential out of an answer that repeats it, after the answer is read as JSON: so an escape in the
/// answer's text (<c>\u0067hp_…</c>) is the character it stands for by then. Every text in the answer, and every
/// property's name, is looked at for the credential:
/// <list type="bullet">
/// <item>as it is, also with spaces, line ends or control characters between its characters;</item>
/// <item>percent-encoded, written as HTML entities by number (and the few by name that .NET knows), or with JSON's
/// escapes once more (JSON kept as a text inside the answer), each in part or whole, and one of these inside another;</item>
/// <item>in base64, in the usual alphabet and the one for addresses, at any offset inside something longer, broken
/// into lines or groups;</item>
/// <item>in hexadecimal, in either case, with or without separators (<c>67:68</c>, <c>67 68</c>, <c>0x67, 0x68</c>, <c>\x67</c>);</item>
/// <item>the last two also of the credential in two-byte characters (UTF-16, either byte order).</item>
/// </list>
/// Found as it is, just that part is replaced; found any other way, the whole text is.
/// </summary>
/// <remarks>
/// <para>
/// A credential shorter than <see cref="MinLength"/> characters is not looked for at all: a few characters are in
/// every answer, and taking them out would leave no answer readable. (GitHub's are 40 characters and more.)
/// </para>
/// <para>
/// What it can't find: an encoding inside the same encoding (percent-encoded twice) or more than two deep; base32,
/// base85, quoted-printable and other encodings; entities by a name .NET doesn't know; other character sets than
/// UTF-8 and UTF-16; the credential compressed, encrypted, hashed, reversed or with its letters' case changed; cut
/// in pieces across several texts or names; as part of a number; or with other characters than spaces and control
/// characters put between its own. An answer has no reason to hold any of these; this is a last guard on what is
/// shown, not what keeps the credential from leaving for anywhere but GitHub's own host.
/// </para>
/// </remarks>
internal static class CredentialScrub
{
    /// <summary>The shortest credential that is looked for.</summary>
    public const int MinLength = 8;

    /// <summary>What is put in place of the credential.</summary>
    public const string Scrubbed = GitHubClient.Scrubbed;

    /// <summary>Whether <paramref name="text"/> holds the credential in any of the ways that are looked for.</summary>
    public static bool Holds(string text, string credential) => Needles.For(credential) is { } needles && needles.Holds(text);

    /// <summary><paramref name="text"/> without the credential.</summary>
    public static string Clean(string text, string credential) => Needles.For(credential) is { } needles ? needles.Clean(text) : text;

    /// <summary>The answer with the credential taken out of every text and name in it; the same node when there is none.</summary>
    public static JsonNode? Clean(JsonNode? node, string credential) => Needles.For(credential) is { } needles ? Clean(node, needles) : node;

    private static JsonNode? Clean(JsonNode? node, Needles needles)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (name, value) in o.ToList())
                {
                    var cleaned = Clean(value, needles);
                    if (needles.Holds(name))
                    {
                        o.Remove(name);
                        o[Scrubbed] = ReferenceEquals(cleaned, value) ? value?.DeepClone() : cleaned;
                    }
                    else if (!ReferenceEquals(cleaned, value)) o[name] = cleaned;
                }
                return o;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                    if (Clean(a[i], needles) is var cleaned && !ReferenceEquals(cleaned, a[i])) a[i] = cleaned;
                return a;
            case JsonValue v when v.TryGetValue<string>(out var text) && needles.Holds(text):
                return JsonValue.Create(needles.Clean(text));
            default:
                return node;
        }
    }

    /// <summary>What is looked for, worked out once for an answer.</summary>
    private sealed class Needles
    {
        private readonly string credential;
        private readonly List<string> hex = [], base64 = [];

        private Needles(string credential)
        {
            this.credential = credential;
            foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
            {
                var bytes = encoding.GetBytes(credential);
                hex.Add(Convert.ToHexString(bytes));
                for (var offset = 0; offset < 3; offset++)
                {
                    // In base64 three bytes make four characters, so where the credential begins inside a longer text decides
                    // how it reads. The characters that only its own bytes decide are the same wherever it ends: those are looked for.
                    var encoded = Convert.ToBase64String([.. new byte[offset], .. bytes]).TrimEnd('=');
                    var first = offset == 0 ? 0 : offset + 1;
                    var last = encoded.Length - ((offset + bytes.Length) % 3 == 0 ? 0 : 1);
                    if (last - first >= 8) base64.Add(encoded[first..last]);
                }
            }
        }

        public static Needles? For(string? credential) => credential is { Length: >= MinLength } ? new(credential) : null;

        public bool Holds(string text) => text.Contains(credential, StringComparison.Ordinal) || Encoded(text);

        public string Clean(string text) =>
            Encoded(text) ? Scrubbed : text.Contains(credential, StringComparison.Ordinal) ? text.Replace(credential, Scrubbed, StringComparison.Ordinal) : text;

        private bool Encoded(string text)
        {
            if (text.Length < MinLength) return false;
            foreach (var form in Forms(text))
            {
                if (!ReferenceEquals(form, text) && form.Contains(credential, StringComparison.Ordinal)) return true;
                // Without what a line break, a group of four or a stray control character puts between.
                var squeezed = form.Any(Between) ? string.Concat(form.Where(c => !Between(c))) : form;
                // (Where the credential is there as it is, the words around it run into it once squeezed: that is not another find.)
                if (!ReferenceEquals(squeezed, form) && !form.Contains(credential, StringComparison.Ordinal) && squeezed.Contains(credential, StringComparison.Ordinal)) return true;
                var plain = squeezed.Replace('-', '+').Replace('_', '/');
                foreach (var part in base64)
                    if (plain.Contains(part, StringComparison.Ordinal)) return true;
                // Only its hexadecimal digits, so whatever separates them (":", " ", "-", ", 0x", "\x") is gone.
                var digits = string.Concat(form.Replace("0x", "", StringComparison.OrdinalIgnoreCase).Where(char.IsAsciiHexDigit));
                if (digits.Length >= 2 * MinLength)
                    foreach (var part in hex)
                        if (digits.Contains(part, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool Between(char c) => char.IsWhiteSpace(c) || char.IsControl(c);

        /// <summary>The text as it is and as it reads with one kind of encoding undone, and then another: at most two deep, and a handful in all.</summary>
        private static List<string> Forms(string text)
        {
            var forms = new List<string> { text };
            if (text.AsSpan().IndexOfAny('%', '&', '\\') < 0) return forms;
            for (var pass = 0; pass < 2; pass++)
                foreach (var form in forms.ToArray())
                    foreach (var decoded in new[] { Percent(form), Entities(form), Escapes(form) })
                        if (decoded != null && decoded != form && forms.Count < 12 && !forms.Contains(decoded)) forms.Add(decoded);
            return forms;
        }

        private static string? Percent(string text)
        {
            if (!text.Contains('%')) return null;
            try { return Uri.UnescapeDataString(text); }
            catch (Exception ex) when (ex is UriFormatException or ArgumentException) { return null; }
        }

        private static string? Entities(string text) => text.Contains('&') ? System.Net.WebUtility.HtmlDecode(text) : null;

        /// <summary>JSON's escapes undone once, wherever they are in the text: it need not be JSON as a whole.</summary>
        private static string? Escapes(string text)
        {
            if (!text.Contains('\\')) return null;
            var read = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] != '\\' || i + 1 == text.Length) { read.Append(text[i]); continue; }
                var next = text[++i];
                if (next == 'u' && i + 4 < text.Length && ushort.TryParse(text.AsSpan(i + 1, 4), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out var code))
                {
                    read.Append((char)code);
                    i += 4;
                }
                else read.Append(next switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', _ => next });
            }
            return read.ToString();
        }
    }
}
