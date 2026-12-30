using System.Text;
using System.Text.Json.Nodes;

namespace LlamaTree.Git.GitHub;

/// <summary>
/// Takes the credential out of an answer that repeats it, after the answer is read as JSON: so an escape in the
/// answer's text (<c>\u0067hp_…</c>) is the character it stands for by then. Every text in the answer, and every
/// property's name, is looked at for the credential as it is, percent-encoded (in part or whole), in base64 at any
/// offset inside something longer (the usual alphabet and the one for addresses), and in hexadecimal. Found as it is,
/// just that part is replaced; found any other way, the whole text is.
/// </summary>
/// <remarks>
/// What it can't find: the credential encoded twice or some other way (compressed, encrypted, reversed, with its
/// letters' case changed), cut in pieces across several texts, or as part of a number. An answer never has a reason to
/// hold any of these; this is a last guard on what is shown, not what keeps the credential from GitHub's own host.
/// </remarks>
internal static class CredentialScrub
{
    /// <summary>Not there yet (second review of G1).</summary>
    public const int MinLength = 8;

    /// <summary>What is put in place of the credential.</summary>
    public const string Scrubbed = GitHubClient.Scrubbed;

    /// <summary>Whether <paramref name="text"/> holds the credential in any of the ways that are looked for.</summary>
    public static bool Holds(string text, string credential) => text.Contains(credential, StringComparison.Ordinal) || Encoded(text, credential);

    /// <summary><paramref name="text"/> without the credential.</summary>
    public static string Clean(string text, string credential) =>
        Encoded(text, credential) ? Scrubbed : text.Contains(credential, StringComparison.Ordinal) ? text.Replace(credential, Scrubbed, StringComparison.Ordinal) : text;

    /// <summary>The answer with the credential taken out of every text and name in it; the same node when there is none.</summary>
    public static JsonNode? Clean(JsonNode? node, string credential)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (name, value) in o.ToList())
                {
                    var cleaned = Clean(value, credential);
                    if (Holds(name, credential))
                    {
                        o.Remove(name);
                        if (!ReferenceEquals(cleaned, value)) o[Scrubbed] = cleaned;
                        else o[Scrubbed] = value?.DeepClone();
                    }
                    else if (!ReferenceEquals(cleaned, value)) o[name] = cleaned;
                }
                return o;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                    if (Clean(a[i], credential) is var cleaned && !ReferenceEquals(cleaned, a[i])) a[i] = cleaned;
                return a;
            case JsonValue v when v.TryGetValue<string>(out var text) && Holds(text, credential):
                return JsonValue.Create(Clean(text, credential));
            default:
                return node;
        }
    }

    private static bool Encoded(string text, string credential)
    {
        if (text.Contains('%'))
        {
            string decoded;
            try { decoded = Uri.UnescapeDataString(text); }
            catch (Exception ex) when (ex is UriFormatException or ArgumentException) { decoded = text; }
            if (!ReferenceEquals(decoded, text) && decoded.Contains(credential, StringComparison.Ordinal)) return true;
        }
        var bytes = Encoding.UTF8.GetBytes(credential);
        if (text.Contains(Convert.ToHexString(bytes), StringComparison.OrdinalIgnoreCase)) return true;
        if (bytes.Length < 6) return false;   // too short for a part of its base64 to mean anything
        var plain = text.Replace('-', '+').Replace('_', '/');
        for (var offset = 0; offset < 3; offset++)
        {
            // In base64 three bytes make four characters, so where the credential begins inside a longer text decides
            // how it reads. The characters that only its own bytes decide are the same wherever it ends: those are looked for.
            var encoded = Convert.ToBase64String([.. new byte[offset], .. bytes]).TrimEnd('=');
            var first = offset == 0 ? 0 : offset + 1;
            var last = encoded.Length - ((offset + bytes.Length) % 3 == 0 ? 0 : 1);
            if (last - first >= 8 && plain.Contains(encoded[first..last], StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
