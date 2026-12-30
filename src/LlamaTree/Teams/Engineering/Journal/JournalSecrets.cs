using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>
/// Whether a text has the shape of a credential: what keeps one out of the journal and out of what a run keeps of a
/// command. Wider than what is redacted when something is shown (<see cref="RecordRedaction.Tokens"/>), because
/// here the cost of a wrong yes is only that the caller names the thing by an id instead: a token of a known make
/// anywhere in the text, a bearer or authorization header, and anything given to a name that says it is a secret.
/// A record is looked at value by value, as the texts are and not as JSON writes them.
/// </summary>
/// <remarks>
/// This is a guard against mistakes, not a guarantee. It knows shapes, and a credential need not have one: a short
/// password in a sentence, a token of a make it has not heard of, a key split over two fields all pass. What keeps
/// credentials out of the journal is that nothing which holds one is ever given to it: its callers pass ids,
/// digests, states and a few words of their own, and never what a host or a program answered. The fields that take
/// free words are short and of one line for the same reason.
/// </remarks>
internal static partial class JournalSecrets
{
    [GeneratedRegex("""(?:gh[pousr]|github_pat)_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_\-]{10,}|\bbearer\s+[A-Za-z0-9._~+/=\-]{8,}|\bauthorization\s*[:=]|(?:password|passwd|pwd|secret|api[_\-]?key|access[_\-]?key|private[_\-]?key|token)\s*[=:]\s*[^\s&]{4,}""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shapes();

    // What free words are looked at for besides: the head of a key block, a Basic header's value, a cookie, and
    // runs long enough to be a key or a token (hexadecimal from 32, base64 from 40 with digits and both cases in it).
    [GeneratedRegex("""-----BEGIN [A-Z0-9 ]+-----|(?i:\bbasic)\s+(?=[A-Za-z0-9+/]*(?:[0-9+/]|[a-z][A-Z]))[A-Za-z0-9+/]{8,}={0,2}(?![A-Za-z0-9])|(?i:\b(?:set-)?cookie)\s*[:=]|(?<![A-Za-z0-9])[0-9a-fA-F]{32,}(?![A-Za-z0-9])|(?<![A-Za-z0-9+/_\-])(?=[A-Za-z0-9+/_\-]*[0-9])(?=[A-Za-z0-9+/_\-]*[A-Z])(?=[A-Za-z0-9+/_\-]*[a-z])[A-Za-z0-9+/_\-]{40,}""",
        RegexOptions.CultureInvariant)]
    private static partial Regex Runs();

    /// <summary>
    /// As <see cref="In(string?)"/>, for words a caller made up (why something is paused, what a host answered):
    /// also a key block, a Basic header, a cookie, and any long run of hexadecimal or base64. Not for an id, a
    /// digest or a cursor's value, which are such runs and are meant to be.
    /// </summary>
    public static bool InWords(string? text) => text != null && (In(text) || Runs().IsMatch(text));

    /// <summary>A shape only as yet (third review): whether a text looks like a path or has the account's name in it. Says no.</summary>
    public static bool Personal(string? text, bool account = false, string? name = null) => false;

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
