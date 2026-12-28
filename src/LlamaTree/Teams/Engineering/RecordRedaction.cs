using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LlamaTree.Teams.Engineering;

/// <summary>What of this computer a shared record leaves out: the account's name and home folder, the temporary folder and the computer's name.</summary>
/// <param name="User">The account's name; left alone when shorter than three characters, which would be found inside ordinary words.</param>
internal sealed record MachineDetails(string? User, string? Home, string? Temp, string? Host)
{
    /// <summary>This computer's, as the process sees them.</summary>
    public static MachineDetails Here() => new(Environment.UserName,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 3 } home ? home : null,
        Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) is { Length: > 3 } temp ? temp : null, Environment.MachineName);
}

/// <summary>
/// A run's record as it may be given to someone else (<see cref="Shared"/>): the same record, with what is this
/// computer's and what looks like a secret taken out, each place marked where something was. The record a run writes
/// by default is the full one, and stays on this computer; this copy is made only when the person asks for it.
/// </summary>
/// <remarks>
/// It works by rule, not by knowing what a secret is: an argument after a flag that names a secret, a value given to
/// such a name, the sign-in part of a URL, and tokens in the shapes well-known services issue them. A secret in none
/// of those shapes is not found, and the copy says so. Commit ids, trees and digests are left as they are: they are
/// what the record is checked by.
/// </remarks>
internal static partial class RecordRedaction
{
    public const string Mark = "<redacted>";

    // Names that say what follows is a secret, as flags and settings spell them.
    [GeneratedRegex(@"(?i)(?:token|secret|passw(?:or)?d|pwd|api[-_]?key|access[-_]?key|private[-_]?key|credential|auth|bearer|connection[-_]?string|signature|sas)")]
    private static partial Regex SecretName();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.-]*$")]
    private static partial Regex Bare();

    // The sign-in part of a URL: scheme://name:secret@host, or scheme://secret@host.
    [GeneratedRegex(@"(?<scheme>[A-Za-z][A-Za-z0-9+.-]*://)(?<userinfo>[^/\s@""']+)@")]
    private static partial Regex UrlSignIn();

    // Tokens in the shapes they are issued in: GitHub, OpenAI and Anthropic, Slack, AWS access keys, Google API keys, npm, and a signed web token.
    [GeneratedRegex(@"\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|sk-[A-Za-z0-9_-]{20,}|xox[abprs]-[A-Za-z0-9-]{10,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{30,}|npm_[A-Za-z0-9]{30,}|eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,})\b")]
    private static partial Regex TokenShape();

    /// <summary>How many places were redacted, by what was there.</summary>
    internal sealed class Count
    {
        public int Arguments, Tokens, Machine, Repeated;
        /// <summary>Every value that was replaced as a secret, as it was written: what is then looked for in everything else (<see cref="Again"/>). Null: not kept.</summary>
        public HashSet<string>? Values;

        public void Saw(string value)
        {
            // A value that is part of the mark itself would be found in every mark.
            if (value.Length > 0 && !Mark.Contains(value, StringComparison.Ordinal)) Values?.Add(value);
        }
    }

    /// <summary>
    /// A command's arguments with the ones that look like secrets replaced by <see cref="Mark"/>: the value after a
    /// flag that names a secret, the value given to such a name in the same argument, the sign-in part of a URL, and
    /// anything in a token's shape. The flag itself stays, so the command can still be read for what it does.
    /// </summary>
    public static List<string> Arguments(IReadOnlyList<string> arguments, Count? count = null)
    {
        var shown = new List<string>(arguments.Count);
        var next = false;   // the argument before this one was a flag that names a secret, and this is its value
        foreach (var a in arguments)
        {
            if (next && !a.StartsWith('-'))
            {
                next = false;
                if (count != null) { count.Arguments++; count.Saw(a); }
                shown.Add(Mark);
                continue;
            }
            next = false;
            if (Named(a) is { } at)
            {
                if (count != null) { count.Arguments++; count.Saw(a[(at + 1)..]); }
                shown.Add(a[..(at + 1)] + Mark);
            }
            else
            {
                if ((a.StartsWith('-') || a.StartsWith('/')) && !a.Contains('=') && SecretName().IsMatch(a) && !a.Contains(Path.DirectorySeparatorChar) && a.IndexOf('/', 1) < 0) next = true;
                shown.Add(Tokens(a, count));
            }
        }
        return shown;
    }

    /// <summary>
    /// Where in <paramref name="argument"/> a value begins that is given to a name which says it is a secret: the first
    /// "=" or ":" with such a name before it ("--token=abc", "/p:ApiKey=abc", "-p:Password=abc", "DB_PASSWORD=abc").
    /// Null when there is none. A path or a URL isn't a name.
    /// </summary>
    private static int? Named(string argument)
    {
        for (var i = 1; i < argument.Length - 1; i++)
        {
            if (argument[i] is not ('=' or ':')) continue;
            var name = argument[..i];
            if (name.IndexOf('/', 1) >= 0 || name.Contains('\\') || argument.AsSpan(i).StartsWith("://")) return null;
            if ((name[0] is '-' or '/' || Bare().IsMatch(name)) && SecretName().IsMatch(name)) return i;
        }
        return null;
    }

    /// <summary>A command as one line (as <see cref="EngineeringBoard.Line"/> writes it), with the same redactions made word by word.</summary>
    public static string Line(string line, Count? count = null)
    {
        // Split where the line was joined: a quoted argument is one word, quotes kept.
        var words = Regex.Matches(line, @"""[^""]*""|\S+").Select(m => m.Value).ToList();
        if (words.Count == 0) return line;
        var bare = words.Select(w => w.Length >= 2 && w[0] == '"' && w[^1] == '"' ? w[1..^1] : w).ToList();
        var shown = Arguments(bare, count);
        return string.Join(' ', shown.Select((s, i) => words[i].StartsWith('"') && s != Mark ? $"\"{s}\"" : s));
    }

    /// <summary>Text with URL sign-ins and anything in a token's shape replaced.</summary>
    public static string Tokens(string text, Count? count = null)
    {
        text = UrlSignIn().Replace(text, m =>
        {
            if (count != null)
            {
                // The password of a sign-in, or a sign-in that is one secret with no name before it.
                count.Tokens++;
                var signIn = m.Groups["userinfo"].Value;
                count.Saw(signIn.IndexOf(':') is var colon and >= 0 ? signIn[(colon + 1)..] : signIn);
            }
            return m.Groups["scheme"].Value + Mark + "@";
        });
        return TokenShape().Replace(text, _ => { if (count != null) count.Tokens++; return Mark; });
    }

    /// <summary>
    /// Text with every one of <paramref name="values"/> replaced wherever it is written: a value that was taken out of
    /// a command as a secret is one in a sentence that repeats the command too. A value of six characters or more is
    /// replaced wherever it occurs, also inside a longer word; a shorter one only where it stands by itself (no letter
    /// or digit beside it), since two or three characters are found inside ordinary words.
    /// </summary>
    public static string Again(string text, IReadOnlyCollection<string> values, Count? count = null)
    {
        foreach (var value in values.OrderByDescending(v => v.Length).ThenBy(v => v, StringComparer.Ordinal))
            for (var at = text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at, StringComparison.Ordinal))
            {
                if (value.Length < 6 && ((at > 0 && char.IsLetterOrDigit(text[at - 1])) || (at + value.Length < text.Length && char.IsLetterOrDigit(text[at + value.Length])))) { at += value.Length; continue; }
                text = string.Concat(text.AsSpan(0, at), Mark, text.AsSpan(at + value.Length));
                at += Mark.Length;
                if (count != null) count.Repeated++;
            }
        return text;
    }

    /// <summary>Text with this computer's folders and names replaced: the home folder by ~, the temporary folder by &lt;temp&gt;, the account by &lt;user&gt; and the computer by &lt;host&gt;.</summary>
    public static string Machine(string text, MachineDetails machine, Count? count = null)
    {
        var how = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string Swap(string of, string? what, string with, bool wholeWord)
        {
            if (string.IsNullOrEmpty(what) || what.Length < 3) return of;
            for (var at = of.IndexOf(what, how); at >= 0; at = of.IndexOf(what, at, how))
            {
                static bool Word(char c) => char.IsLetterOrDigit(c) || c is '_' or '-';
                if (wholeWord && ((at > 0 && Word(of[at - 1])) || (at + what.Length < of.Length && Word(of[at + what.Length])))) { at += what.Length; continue; }
                of = string.Concat(of.AsSpan(0, at), with, of.AsSpan(at + what.Length));
                at += with.Length;
                if (count != null) count.Machine++;
            }
            return of;
        }
        // Folders first, each as it is written with either separator and as JSON-free text; then the names on their own.
        foreach (var (folder, with) in new[] { (machine.Temp, "<temp>"), (machine.Home, "~") })
            foreach (var form in new[] { folder, folder?.Replace('\\', '/'), folder?.Replace('/', '\\') }.Distinct())
                text = Swap(text, form, with, wholeWord: false);
        text = Swap(text, machine.User, "<user>", wholeWord: true);
        return Swap(text, machine.Host, "<host>", wholeWord: true);
    }

    /// <summary>The names under which a record holds a command, whole or in its parts.</summary>
    private static readonly HashSet<string> CommandKeys = new(StringComparer.Ordinal) { "command", "asked", "line" };

    /// <summary>
    /// A copy of <paramref name="record"/> to give to someone else. Every command has its secret-looking arguments
    /// replaced, every text its tokens and this computer's folders and names, and the fingerprint of the computer the
    /// checks ran on is left out. It says that it is such a copy, how many places were changed, and what the rules
    /// can't find. The record it was made from isn't changed.
    /// </summary>
    public static JsonObject Shared(JsonObject record, MachineDetails? machine = null)
    {
        machine ??= MachineDetails.Here();
        var copy = (JsonObject)record.DeepClone();
        // Twice over the record. The first time only to learn every value the rules take for a secret, wherever it is
        // first written: a sentence that repeats a command comes before the command in some places and after it in
        // others. The second time for the copy, where each such value is then replaced in every text there is.
        var found = new Count { Values = new(StringComparer.Ordinal) };
        Walk(null, record.DeepClone(), found, []);
        var count = new Count();
        var values = found.Values.ToList();
        Walk(null, copy, count, values);
        JsonNode? Walk(string? key, JsonNode? node, Count tally, IReadOnlyCollection<string> known)
        {
            switch (node)
            {
                case JsonObject o:
                    foreach (var name in o.Select(p => p.Key).ToList())
                    {
                        // The command in its parts: redacted as parts, where a flag and its value are two of them.
                        if (name == "arguments" && o[name] is JsonArray parts && parts.All(p => p is JsonValue v && v.TryGetValue<string>(out _)))
                            o[name] = new JsonArray([.. Arguments([.. parts.Select(p => p!.GetValue<string>())], tally).Select(a => (JsonNode)Machine(Again(a, known, tally), machine, tally))]);
                        // The computer the checks ran on, as a fingerprint of its system and where its programs are.
                        else if (name == "machine" && o[name] is JsonValue) { o[name] = Mark; tally.Machine++; }
                        else if (o[name] is { } child && Walk(name, child, tally, known) is var shownChild && !ReferenceEquals(shownChild, child)) o[name] = shownChild;
                    }
                    return o;
                case JsonArray a:
                    for (var i = 0; i < a.Count; i++) if (a[i] is { } item && Walk(key, item, tally, known) is var shownItem && !ReferenceEquals(shownItem, item)) a[i] = shownItem;
                    return a;
                case JsonValue v when v.TryGetValue<string>(out var text):
                    var shown = key != null && CommandKeys.Contains(key) ? Line(text, tally) : Tokens(text, tally);
                    shown = Machine(Again(shown, known, tally), machine, tally);
                    return shown == text ? node : JsonValue.Create(shown);
                default:
                    return node;
            }
        }
        copy["shared"] = true;
        copy["redacted"] = new JsonObject
        {
            ["arguments"] = count.Arguments, ["tokens"] = count.Tokens, ["repeated"] = count.Repeated, ["machine"] = count.Machine,
            ["text"] = $"This is a copy made to share. {Places(count.Arguments + count.Tokens + count.Repeated)} that looked like a secret and {Places(count.Machine)} naming this computer (its account, home and temporary folders, name and fingerprint) "
                + $"were replaced by {Mark}, ~, <temp>, <user> or <host>. That is done by rule (flags and names that say a secret follows, sign-ins in URLs, tokens in well-known shapes, and every value those rules replaced wherever else it is written): a secret written any other way is not found, so read it before you send it. "
                + "A command with a redacted argument can't be replayed from this copy.",
        };
        return copy;
    }

    private static string Places(int n) => n == 1 ? "1 place" : n + " places";
}
