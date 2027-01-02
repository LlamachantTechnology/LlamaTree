using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.ApplicationTests;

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
/// It works by rule, not by knowing what a secret is, and by what each part of a record is, not by looking for a
/// value in everything:
/// <list type="bullet">
/// <item>A command in its parts (<c>executable</c> and <c>arguments</c>) has the value after an option that names a
/// secret, and the value given to such a name, replaced (<see cref="Arguments"/>).</item>
/// <item>A command written as a line, alone or inside a sentence LlamaTree wrote, is written again from those
/// redacted parts. A text LlamaTree wrote that still shows such an option, or repeats a value taken out, with no
/// parts to write it again from, is left out whole and says so: a sentence isn't mended word by word.</item>
/// <item>What has a fixed set of values (outcomes, states, labels, ids, commits, digests, dates) is never searched
/// for a value: a secret that happens to be "passed" doesn't take the outcomes with it.</item>
/// <item>What people wrote (the goal, constraints, reasons, what a session said) keeps its words; a value taken out
/// of a command is replaced there where it is written again and is six characters or longer, or stands right after
/// its option.</item>
/// </list>
/// Everywhere, the sign-in part of a URL and tokens in the shapes well-known services issue them are replaced. A
/// secret in none of those shapes and after no such option is not found, and the copy says so.
/// </remarks>
internal static partial class RecordRedaction
{
    public const string Mark = "<redacted>";

    /// <summary>What stands where a text was that quotes a command and couldn't be written again from the command's parts.</summary>
    public const string LeftOutCommand = "Left out of the copy made to share: this text quotes a command with an option that names a secret, and couldn't be written again from the command's parts.";

    /// <summary>What stands where a text was that repeats a value taken out of a command.</summary>
    public const string LeftOutValue = "Left out of the copy made to share: this text repeats a value that was taken out of a command as a secret.";

    /// <summary>A value shorter than this is only replaced in a command, in a text written again from one, and right after its option: two or three characters are found inside ordinary words.</summary>
    public const int Shortest = 6;

    // Names that say what follows is a secret, as flags and settings spell them.
    [GeneratedRegex(@"(?i)(?:token|secret|passw(?:or)?d|pwd|api[-_]?key|access[-_]?key|private[-_]?key|credential|auth|bearer|connection[-_]?string|signature|sas)")]
    private static partial Regex SecretName();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_.-]*$")]
    private static partial Regex Bare();

    // The sign-in part of a URL: scheme://name:secret@host, or scheme://secret@host.
    [GeneratedRegex(@"(?<scheme>[A-Za-z][A-Za-z0-9+.-]*://)(?<userinfo>[^/\s@""']+)@")]
    private static partial Regex UrlSignIn();

    // A value given to a name in a URL's query: ?name=value or &name=value. Whether the name says it is a secret is asked of SecretName.
    [GeneratedRegex(@"(?<=[?&])(?<name>[A-Za-z0-9_.\-]+)=(?<value>[^&#\s""'<>]+)")]
    private static partial Regex UrlQuery();

    // Tokens in the shapes they are issued in: GitHub, OpenAI and Anthropic, Slack, AWS access keys, Google API keys, npm, and a signed web token.
    [GeneratedRegex(@"\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|sk-[A-Za-z0-9_-]{20,}|xox[abprs]-[A-Za-z0-9-]{10,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{30,}|npm_[A-Za-z0-9]{30,}|eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,})\b")]
    private static partial Regex TokenShape();

    /// <summary>How many places were redacted, by what was there, and what was learnt of the secrets on the way.</summary>
    internal sealed class Count
    {
        public int Arguments, Tokens, Machine, Repeated;
        /// <summary>Every value that was replaced as a secret, as it was written. Null: not kept.</summary>
        public HashSet<string>? Values;
        /// <summary>Each option that had its value replaced, as it was spelled, with that value: "--token" and "red", or "--signature=" and what followed.</summary>
        public HashSet<(string Option, string Value)>? Options;
        /// <summary>Where in the record a text was written again from a command's parts, and where one was left out.</summary>
        public List<string> Regenerated = [], LeftOut = [];

        public void Saw(string value)
        {
            if (value.Length > 0) Values?.Add(value);
        }

        public void Saw(string option, string value)
        {
            Saw(value);
            if (value.Length > 0) Options?.Add((option, value));
        }
    }

    /// <summary>
    /// A command's arguments with the ones that look like secrets replaced by <see cref="Mark"/>: the value after an
    /// option that names a secret, whatever that value begins with, the value given to such a name in the same
    /// argument ("--name=value", "name:value"), the sign-in part of a URL, and anything in a token's shape. The option
    /// itself stays, so the command can still be read for what it does.
    /// </summary>
    /// <remarks>
    /// An option is written with "-" or "--" before its name, or with "/" where that can't be a path: on Windows, and
    /// elsewhere when nothing of that name is there (<paramref name="exists"/>). A value that opens a quote it doesn't
    /// close was split at its spaces when the command was set (no shell reads a check's line): the arguments up to the
    /// one that closes the quote are that one value, and all of them are replaced.
    /// </remarks>
    /// <param name="windows">Whether "/name" is always an option. Null: as on this computer.</param>
    /// <param name="exists">Whether a path is there, asked only off Windows of an argument like "/name". Null: this computer's files.</param>
    public static List<string> Arguments(IReadOnlyList<string> arguments, Count? count = null, bool? windows = null, Func<string, bool>? exists = null)
    {
        var slash = windows ?? OperatingSystem.IsWindows();
        exists ??= static path => File.Exists(path) || Directory.Exists(path);
        bool Option(string a)
        {
            if (a.Length < 2 || a.Contains('=') || a[0] is not ('-' or '/')) return false;
            var name = a[0] == '-' ? a.TrimStart('-') : a[1..];
            if (name.Length == 0 || name.Contains('/') || name.Contains('\\') || !SecretName().IsMatch(name)) return false;
            return a[0] == '-' || slash || !exists(a);
        }
        var shown = new List<string>(arguments.Count);
        string? after = null;   // the option before this argument names a secret, and this is its value
        for (var i = 0; i < arguments.Count; i++)
        {
            var a = arguments[i];
            if (after != null)
            {
                // A value in quotes that was split at its spaces: one value, to where the quote closes.
                var last = i;
                if (a.Length > 0 && (a[0] is '\'' or '"') && !(a.Length > 1 && a[^1] == a[0]))
                    for (var j = i + 1; j < arguments.Count; j++)
                        if (arguments[j].EndsWith(a[0])) { last = j; break; }
                // An option that names a secret, standing where a value was expected, is replaced as one, and its own value after it too.
                var option = last == i && Option(a);
                if (count != null)
                {
                    count.Arguments += last - i + 1;
                    if (!option) count.Saw(after, string.Join(' ', arguments.Skip(i).Take(last - i + 1)));
                }
                for (var j = i; j <= last; j++) shown.Add(Mark);
                after = option ? a : null;
                i = last;
                continue;
            }
            if (Named(a) is { } at)
            {
                // The value given to the name, in quotes and split at its spaces as one after an option is: to where the quote closes.
                var (value, last) = (a[(at + 1)..], i);
                if (value.Length > 0 && (value[0] is '\'' or '"') && !(value.Length > 1 && value[^1] == value[0]))
                    for (var j = i + 1; j < arguments.Count; j++)
                        if (arguments[j].EndsWith(value[0])) { last = j; break; }
                if (count != null) { count.Arguments += last - i + 1; count.Saw(a[..(at + 1)], string.Join(' ', arguments.Skip(i + 1).Take(last - i).Prepend(value))); }
                shown.Add(a[..(at + 1)] + Mark);
                for (var j = i + 1; j <= last; j++) shown.Add(Mark);
                i = last;
            }
            else
            {
                if (Option(a)) after = a;
                shown.Add(Tokens(a, count));
            }
        }
        return shown;
    }

    /// <summary>
    /// Where in <paramref name="argument"/> a value begins that is given to a name which says it is a secret: the first
    /// "=" or ":" with such a name before it ("--token=abc", "/p:ApiKey=abc", "-p:Password=abc", "DB_PASSWORD=abc",
    /// "auth:abc"). Null when there is none. A path or a URL isn't a name.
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

    /// <summary>Text with URL sign-ins, values given to a secret's name in a URL's query, and anything in a token's shape replaced.</summary>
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
        text = UrlQuery().Replace(text, m =>
        {
            if (!SecretName().IsMatch(m.Groups["name"].Value) || m.Groups["value"].Value == Mark) return m.Value;
            if (count != null) { count.Tokens++; count.Saw(m.Groups["value"].Value); }
            return m.Groups["name"].Value + "=" + Mark;
        });
        return TokenShape().Replace(text, _ => { if (count != null) count.Tokens++; return Mark; });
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

    /// <summary>What a string of a record is, by the name it is kept under and the name of what holds it: which decides what may be done to it.</summary>
    private enum Part
    {
        /// <summary>One of a fixed set of values, or an id, a commit, a digest or a date: never searched for a secret's value.</summary>
        Fixed,
        /// <summary>Words a person or a session wrote: kept, with a value taken out of a command replaced where it is written again.</summary>
        Written,
        /// <summary>A command as one line.</summary>
        Command,
        /// <summary>A sentence LlamaTree wrote, which may quote a command or what one printed: written again from the command's parts, or left out.</summary>
        Told,
    }

    private static readonly HashSet<string> FixedKeys = new(StringComparer.Ordinal)
    {
        "madeBy", "madeAt", "observations", "run", "status", "label", "wasCalled", "commit", "tree", "coverage", "checksText", "reviewsText", "attempt", "state", "stateText", "reviewed",
        "required", "requiredText", "provider", "behaviour", "behaviourText", "startedFrom", "take", "takes", "outcome", "at", "output", "outputState", "brokenOutput", "outputDigest",
        "names", "namesInAnyOrder", "knownBy", "grade", "report", "verdict", "combinedVerdict", "combinedReview", "of", "mode", "since", "kind", "kindText", "result", "resultTree", "reviewedTree",
        "branchWasAt", "branchTree", "givenOutAt", "startedAt", "handedInAt", "endedAt", "handedIn", "wouldLand", "wouldLandTree", "lookedAt", "supersededAt", "keptAt", "targetTip", "movedTo",
        "id", "hash", "identity", "checksTriedThere", "comparedWith", "evidence", "candidate", "reviewAttempt", "for", "origin", "reviews", "checks", "task", "before", "after",
    };

    /// <summary>
    /// Those of <see cref="FixedKeys"/> whose value is one of a fixed set of words LlamaTree itself wrote (an outcome,
    /// a state, a label, a grade, a mode, and each of them said in words): left exactly as they are, never searched
    /// for this computer's account or name either. The rest of the fixed ones are ids, commits, digests, dates,
    /// folders and lines, which can't be mistaken for a word.
    /// </summary>
    private static readonly HashSet<string> VocabularyKeys = new(StringComparer.Ordinal)
    {
        "madeBy", "status", "label", "wasCalled", "coverage", "checksText", "reviewsText", "state", "stateText", "required", "requiredText", "provider", "behaviour", "behaviourText",
        "outcome", "outputState", "knownBy", "grade", "report", "verdict", "combinedVerdict", "combinedReview", "mode", "kind", "kindText", "origin", "reviews", "checks",
    };

    private static bool Vocabulary(string? holder, string key) => (holder, key) is ("decision", "text") || (Of(holder, key) == Part.Fixed && VocabularyKeys.Contains(key));

    private static readonly HashSet<string> WrittenKeys = new(StringComparer.Ordinal)
    {
        "goal", "reason", "constraints", "summary", "combinedSummary", "waivedBecause", "question", "title", "name", "expected", "role", "reviewer", "acceptance", "what", "from", "to",
    };

    private static readonly HashSet<string> CommandKeys = new(StringComparer.Ordinal) { "command", "asked", "startedAs" };

    private static Part Of(string? holder, string key) => (holder, key) switch
    {
        ("decision", "text") => Part.Fixed,
        // A set of checks by the name the person gave it, a task by its title, and a sentence about a go at the checks, under names that elsewhere hold an id.
        ("beforeTheWork", "checks") or ("attempts", "task") => Part.Written,
        ("missingEvidence", "what") => Part.Told,
        ("requests", "decision") => Part.Written,
        _ => CommandKeys.Contains(key) ? Part.Command : FixedKeys.Contains(key) ? Part.Fixed : WrittenKeys.Contains(key) ? Part.Written : Part.Told,
    };

    /// <summary>
    /// A copy of <paramref name="record"/> to give to someone else. Every command has its secret-looking arguments
    /// replaced in its parts, and is written again from those parts wherever it stands as a line; every text has its
    /// tokens and this computer's folders and names replaced; and the fingerprint of the computer the checks ran on
    /// is left out. It says that it is such a copy, how many places were changed, which texts were written again or
    /// left out, and what the rules can't find. The record it was made from isn't changed.
    /// </summary>
    /// <param name="windows">As for <see cref="Arguments"/>.</param>
    /// <param name="exists">As for <see cref="Arguments"/>.</param>
    public static JsonObject Shared(JsonObject record, MachineDetails? machine = null, bool? windows = null, Func<string, bool>? exists = null)
    {
        machine ??= MachineDetails.Here();
        static bool Strings(JsonNode? n) => n is JsonArray parts && parts.All(p => p is JsonValue v && v.TryGetValue<string>(out _));

        // First, every command the record holds in its parts: what its line was, and what it is with the secrets
        // out of its parts; and with that every value taken out, and each option it stood after.
        var found = new Count { Values = new(StringComparer.Ordinal), Options = [] };
        var lines = new Dictionary<string, string>(StringComparer.Ordinal);
        var commands = new List<(string Executable, List<string> Parts, List<string> Shown, string? Written)>();
        Learn(record);
        void Learn(JsonNode? node)
        {
            if (node is JsonArray a) { foreach (var item in a) Learn(item); return; }
            if (node is JsonValue v && v.TryGetValue<string>(out var text)) { Tokens(text, found); return; }
            if (node is not JsonObject o) return;
            if (Strings(o["arguments"]))
            {
                var parts = o["arguments"]!.AsArray().Select(p => p!.GetValue<string>()).ToList();
                var shown = Arguments(parts, found, windows, exists);
                // Its line is written once every value taken out anywhere is known: one of them may stand again in an argument of this command.
                if (o["executable"] is JsonValue e && e.TryGetValue<string>(out var executable))
                    commands.Add((executable, parts, shown, o["command"] is JsonValue c && c.TryGetValue<string>(out var written) && written.Length > 0 ? written : null));
            }
            foreach (var (_, child) in o) Learn(child);
        }
        // What a value is looked for as, where it is looked for: as written, without quotes around it, and as a URL or JSON writes it.
        var values = found.Values.SelectMany(Forms).Where(v => v.Length >= Shortest).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(v => v.Length).ThenBy(v => v, StringComparer.Ordinal).ToList();
        // Each command's line as the copy writes it: from its parts with the secrets out, and with a value taken out
        // elsewhere gone from the parts it stands in again. The line is written after that, never before.
        foreach (var (executable, parts, shown, written) in commands)
        {
            var line = Machine(EngineeringBoard.Line(executable, shown.Select(p => p == Mark ? p : Again(p, null))), machine);
            lines[EngineeringBoard.Line(executable, parts)] = line;
            // As the record wrote it beside the parts, where that is another way of writing the same line.
            if (written != null) lines[written] = line;
        }
        var known = lines.Where(l => l.Key.Length > 0).OrderByDescending(l => l.Key.Length).ThenBy(l => l.Key, StringComparer.Ordinal).ToList();
        var options = found.Options.Select(o => o.Option).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var pairs = found.Options.Select(o => new Regex(Regex.Escape(o.Option) + (o.Option[^1] is '=' or ':' ? @"\s*" : @"(?:\s+|\s*[=:]\s*)") + @"[""']?" + "(?<value>" + Regex.Escape(o.Value.Trim('\'', '"')) + ")",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToList();

        var copy = (JsonObject)record.DeepClone();
        // What the application tests came to is read by shape and written again before anything else looks at it: a member that is none of that
        // part's (a path, an address) is dropped, a word that is none of those there are is "unknown", and every text in it goes through the pass
        // (AppEvidenceRecord.Protected).
        if (copy[AppEvidenceRecord.Member] is { } evidence) copy[AppEvidenceRecord.Member] = AppEvidenceRecord.Protected(evidence, machine);
        var count = new Count();
        Walk(null, null, "", copy);
        JsonNode? Walk(string? holder, string? key, string path, JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    // A command in its parts: its line is written again from them, whatever the line was.
                    // Its arguments with the secrets out, and then with a value taken out elsewhere gone where it stands again: the line is written from these.
                    var parts = Strings(o["arguments"]) ? Arguments([.. o["arguments"]!.AsArray().Select(p => p!.GetValue<string>())], count, windows, exists).Select(p => p == Mark ? p : Again(p, count)).ToList() : null;
                    foreach (var name in o.Select(p => p.Key).ToList())
                    {
                        var at = path.Length == 0 ? name : path + "." + name;
                        if (name == "arguments" && parts != null) o[name] = new JsonArray([.. parts.Select(p => (JsonNode)(p == Mark ? p : Machine(p, machine, count)))]);
                        else if (name == "command" && parts != null && o["executable"] is JsonValue e && e.TryGetValue<string>(out var executable) && o[name] is JsonValue was && was.TryGetValue<string>(out var line))
                        {
                            var again = Machine(EngineeringBoard.Line(executable, parts), machine);
                            if (again != line) { o[name] = again; if (parts.Any(p => p.Contains(Mark, StringComparison.Ordinal))) count.Regenerated.Add(at); }
                        }
                        // The computer the checks ran on, as a fingerprint of its system and where its programs are.
                        else if (name == "machine" && o[name] is JsonValue) { o[name] = Mark; count.Machine++; }
                        else if (o[name] is { } child && Walk(key, name, at, child) is var shownChild && !ReferenceEquals(shownChild, child)) o[name] = shownChild;
                    }
                    return o;
                case JsonArray a:
                    // What is in a list is held by what holds the list, under the list's name.
                    for (var i = 0; i < a.Count; i++) if (a[i] is { } item && Walk(holder, key, $"{path}[{i}]", item) is var shownItem && !ReferenceEquals(shownItem, item)) a[i] = shownItem;
                    return a;
                case JsonValue v when v.TryGetValue<string>(out var text) && key != null:
                    var shown = Text(Of(holder, key), text, path, Vocabulary(holder, key));
                    return shown == text ? node : JsonValue.Create(shown);
                default:
                    return node;
            }
        }

        // A value taken out of a command, where it is written again and is long enough to be looked for.
        string Again(string text, Count? counted)
        {
            foreach (var value in values)
                for (var at = text.IndexOf(value, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(value, at, StringComparison.OrdinalIgnoreCase))
                {
                    text = string.Concat(text.AsSpan(0, at), Mark, text.AsSpan(at + value.Length));
                    at += Mark.Length;
                    if (counted != null) counted.Repeated++;
                }
            return text;
        }

        string Text(Part part, string text, string path, bool vocabulary)
        {
            // One of a fixed set of words is that word, whatever this computer or its account is called: an account
            // named "passed" doesn't make an outcome "<user>". An id, a path or a command's line kept under a fixed
            // name isn't such a word, and still has this computer's folders and names taken out.
            if (part == Part.Fixed) return vocabulary ? text : Machine(Tokens(text, count), machine, count);
            // Where a command the record holds in its parts is written out, it is written again from those parts;
            // what is between is what the rules below are asked of.
            var pieces = new List<(string Text, bool Command)> { (text, false) };
            foreach (var (line, again) in known)
                pieces = [.. pieces.SelectMany(p =>
                {
                    if (p.Command || !p.Text.Contains(line, StringComparison.Ordinal)) return [p];
                    var between = p.Text.Split(line);
                    return between.SelectMany((b, i) => i == 0 ? new[] { (b, false) } : [(again, true), (b, false)]);
                })];
            var written = new StringBuilder();
            var changed = false;
            foreach (var (piece, command) in pieces)
            {
                if (command) { written.Append(piece); changed = true; continue; }
                var rest = Tokens(piece, count);
                if (part == Part.Written)
                {
                    // A person's words stay: the value goes where it is written again, and where it stands right after its option.
                    rest = Again(rest, count);
                    foreach (var pair in pairs)
                        rest = pair.Replace(rest, m => { count.Repeated++; return string.Concat(m.Value.AsSpan(0, m.Groups["value"].Index - m.Index), Mark); });
                }
                else
                {
                    // A sentence LlamaTree wrote isn't mended word by word: it would say something else than what was seen.
                    var names = part == Part.Command ? SecretName().IsMatch(rest) : options.Any(o => rest.Contains(o, StringComparison.OrdinalIgnoreCase));
                    if (names) { count.LeftOut.Add(path); return LeftOutCommand; }
                    if (values.Any(v => rest.Contains(v, StringComparison.OrdinalIgnoreCase))) { count.LeftOut.Add(path); return LeftOutValue; }
                }
                written.Append(rest);
            }
            var shown = Machine(written.ToString(), machine, count);
            if (changed && pieces.Any(p => p.Command && p.Text.Contains(Mark, StringComparison.Ordinal))) count.Regenerated.Add(path);
            return shown;
        }

        copy["shared"] = true;
        copy["redacted"] = new JsonObject
        {
            ["arguments"] = count.Arguments, ["tokens"] = count.Tokens, ["repeated"] = count.Repeated, ["machine"] = count.Machine,
            // Which texts were written again from a command's redacted parts, and which were left out, each by where it is in this copy.
            ["regenerated"] = new JsonArray([.. count.Regenerated.Select(p => (JsonNode)p)]), ["leftOut"] = new JsonArray([.. count.LeftOut.Select(p => (JsonNode)p)]),
            ["text"] = $"This is a copy made to share. {Places(count.Arguments + count.Tokens + count.Repeated)} that looked like a secret and {Places(count.Machine)} naming this computer (its account, home and temporary folders, name and fingerprint) "
                + $"were replaced by {Mark}, ~, <temp>, <user> or <host>. That is done by rule. In a command: the value after an option that names a secret (--token, --password, /api-key, …) and the value given to such a name (--token=…, Password:…). "
                + "Everywhere: sign-ins in URLs and tokens in well-known shapes. "
                + $"A sentence of LlamaTree's that quotes such a command has the command written again from its redacted parts ({Texts(count.Regenerated.Count)}); one that couldn't be, or that repeats a value taken out, is left out whole and says so ({Texts(count.LeftOut.Count)}): \"regenerated\" and \"leftOut\" list them. "
                + $"In what people wrote (the goal, constraints, reasons, what a session said) such a value is replaced where it is written again and is {Shortest} characters or longer, or stands right after its option. "
                + "What has a fixed set of values (outcomes, states, ids, commits, digests, dates) is not searched. That is all that is done: a secret written any other way is not found, so read it before you send it. "
                + "A command with a redacted argument can't be replayed from this copy.",
        };
        return copy;
    }

    /// <summary>The ways a value may be written again: as it was, without quotes around it, as a URL writes it and as JSON does.</summary>
    private static IEnumerable<string> Forms(string value)
    {
        foreach (var v in new[] { value, value.Trim('\'', '"') }.Distinct())
        {
            yield return v;
            yield return Uri.EscapeDataString(v);
            yield return System.Net.WebUtility.UrlEncode(v);
            yield return System.Text.Json.JsonEncodedText.Encode(v).ToString();
            yield return v.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }

    private static string Places(int n) => n == 1 ? "1 place" : n + " places";

    private static string Texts(int n) => n == 1 ? "1 text" : n + " texts";
}
