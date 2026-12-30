using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>
/// Whether a text has the shape of a credential: what keeps one out of the journal and out of what a run keeps of a
/// command. Wider than what is redacted when something is shown (<see cref="RecordRedaction.Tokens"/>), because
/// here the cost of a wrong yes is only that the caller names the thing by an id instead: a token of a known make
/// anywhere in the text (also a cloud account's key id, a chat or package token, a signed token of three parts), a
/// bearer or authorization header, a user and password in an address, and anything given to a name that says it is a
/// secret (a password under any of its short names, a key, an account key, a signature).
/// A record is looked at value by value, as the texts are and not as JSON writes them.
/// </summary>
/// <remarks>
/// This is a guard against mistakes, not a guarantee. It knows shapes, and a credential need not have one: a short
/// password in a sentence, a token of a make it has not heard of, a key split over two fields all pass. What keeps
/// credentials out of the journal is that nothing which holds one is ever given to it: its callers pass ids,
/// digests, states and a few words of their own, and never what a host or a program answered. The fields that take
/// free words are short and of one line for the same reason.
/// </remarks>
internal enum SecretKind { Issued, Keyed, Run }

internal static partial class JournalSecrets
{
    // Shapes only as yet (fourth review): the rules are the ones of before under these names.
    public static System.Text.RegularExpressions.Regex IssuedShapes => Shapes();
    public static bool IsIssued(string? text) => In(text);
    public static IReadOnlyList<(int Start, int Length)> Armoured(string? text) => [];
    public static SecretKind? Kind(string? text, bool words = false) => (words ? InWords(text) : In(text)) ? SecretKind.Keyed : null;
    public const string AccountMark = "(account)";
    public static string? AccountName(string? name = null) => name ?? Environment.UserName;
    public static string Unnamed(string text, string? name = null) => text;

    [GeneratedRegex("""(?:gh[pousr]|github_pat)_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_\-]{10,}|\bbearer\s+[A-Za-z0-9._~+/=\-]{8,}|\bauthorization\s*[:=]|(?:password|passwd|pwd|secret|api[_\-]?key|access[_\-]?key|private[_\-]?key|token)\s*[=:]\s*[^\s&]{4,}|(?:account[_\-]?key|shared[_\-]?access[_\-]?key|client[_\-]?secret|passphrase)\s*[=:]\s*[^\s&;]{4,}|(?<![A-Za-z])(?:sig|pw|pass)\s*[=:]\s*[^\s&;]{4,}|://[^\s/:@]+:[^\s/@]+@|(?-i:(?<![A-Za-z0-9])(?:AKIA[0-9A-Z]{16}(?![A-Za-z0-9])|xox[abprs]-[A-Za-z0-9\-]{10,}|sk-[A-Za-z0-9_\-]{20,}|npm_[A-Za-z0-9]{36}|AIza[0-9A-Za-z_\-]{35}|eyJ[A-Za-z0-9_\-]{8,}\.eyJ[A-Za-z0-9_\-]{4,}))""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shapes();

    // A path: a drive, a share, a folder under the root or the account's own, or a name the system puts the account's folder in place of.
    [GeneratedRegex("""(?<![A-Za-z0-9])[A-Za-z]:[\\/]|\\\\[^\s\\/]+[\\/]|(?<![A-Za-z0-9.:/_\-])~?/[A-Za-z0-9._\-]+/[A-Za-z0-9._\-]+|(?<![A-Za-z0-9])~[\\/]|%(?:USERPROFILE|APPDATA|LOCALAPPDATA|HOMEPATH|TEMP|TMP)%|\$\{?HOME\b""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Paths();

    /// <summary>
    /// Whether <paramref name="text"/> looks like a path (a drive, a share, a folder under the root or the account's
    /// own), which is how a person's name and where their things are get into a text: a holder's name and a reason
    /// are words of LlamaTree's own, and never one. With <paramref name="account"/>, also whether it has the account's
    /// name in it as a word (<paramref name="name"/>; the signed-in account's when not given): asked of a holder's
    /// name, which a program makes up. It is not asked of a reason, which is a sentence: an account can be called by
    /// a word any sentence may have ("test", "owner"), and every such reason would be refused.
    /// </summary>
    public static bool Personal(string? text, bool account = false, string? name = null)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (Paths().IsMatch(text)) return true;
        if (!account) return false;
        name ??= Environment.UserName;
        return name.Length >= 3 && Regex.IsMatch(text, "(?<![A-Za-z0-9])" + Regex.Escape(name) + "(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    // What free words are looked at for besides: the head of a key block, a Basic header's value, a cookie, and
    // runs long enough to be a key or a token (hexadecimal from 32, base64 from 40 with digits and both cases in it).
    [GeneratedRegex("""-----BEGIN [A-Z0-9 ]+-----|(?i:\bbasic)\s+(?=[A-Za-z0-9+/]*(?:[0-9+/]|[a-z][A-Z]))[A-Za-z0-9+/]{8,}={0,2}(?![A-Za-z0-9])|(?i:\b(?:set-)?cookie)\s*[:=]|(?<![A-Za-z0-9])[0-9a-fA-F]{32,}(?![A-Za-z0-9])|(?<![A-Za-z0-9+/_\-])(?=[A-Za-z0-9+/_\-]*[0-9])(?=[A-Za-z0-9+/_\-]*[A-Z])(?=[A-Za-z0-9+/_\-]*[a-z])[A-Za-z0-9+/_\-]{40,}|(?<![A-Za-z])(?i:pass|pw|pwd|passwd|password)\s+(?=\S*[0-9])(?=\S*[A-Za-z])\S{6,}""",
        RegexOptions.CultureInvariant)]
    private static partial Regex Runs();

    /// <summary>
    /// As <see cref="In(string?)"/>, for words a caller made up (why something is paused, what a host answered):
    /// also a key block, a Basic header, a cookie, any long run of hexadecimal or base64, and a word with letters and
    /// digits in it right after "pass" or "pw". Not for an id, a
    /// digest or a cursor's value, which are such runs and are meant to be.
    /// </summary>
    public static bool InWords(string? text) => text != null && (In(text) || Runs().IsMatch(text));

    public static bool In(string? text) => text != null && (RecordRedaction.Tokens(text) != text || Shapes().IsMatch(text));

    /// <summary>Whether any text anywhere in <paramref name="node"/> has such a shape.</summary>
    public static bool In(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(p => In(p.Value)),
        JsonArray a => a.Any(In),
        JsonValue v => v.TryGetValue<string>(out var text) && In(text),
        _ => false,
    };

    /// <summary>
    /// <paramref name="problem"/>, which is what a record says is wrong with itself, with nothing of the record's own
    /// contents in it: wherever it quotes one of the record's texts, that is left out. A refusal says which part is
    /// wrong, never what was in it.
    /// </summary>
    public static string Unquoted(string problem, JsonNode? record)
    {
        var texts = new List<string>();
        void Collect(JsonNode? node)
        {
            if (node is JsonObject o) foreach (var p in o) Collect(p.Value);
            else if (node is JsonArray a) foreach (var i in a) Collect(i);
            else if (node is JsonValue v && v.TryGetValue<string>(out var text) && text.Length >= 3) texts.Add(text);
        }
        Collect(record);
        foreach (var text in texts.Distinct().OrderByDescending(t => t.Length)) problem = problem.Replace(text, "…", StringComparison.Ordinal);
        return problem;
    }
}
