using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>What a text was taken for a credential by (<see cref="JournalSecrets.Kind"/>).</summary>
internal enum SecretKind
{
    /// <summary>The shape of something a provider issued, known by how it begins or is built (a token, a key's first line, a webhook's address): a credential wherever it stands.</summary>
    Issued,
    /// <summary>A value given to a name that says it is a secret ("password=…", "token: …", a sign-in in an address, an Authorization header).</summary>
    Keyed,
    /// <summary>A run long and mixed enough to be a key (base64 from 40, the body of a key block, hexadecimal from 32 right after a secret's name). Looked for in free words only.</summary>
    Run,
}

/// <summary>
/// Whether a text has the shape of a credential: what keeps one out of the journal and out of what a run keeps of a
/// command. Three kinds are told apart (<see cref="SecretKind"/>): what a provider issued, by its shape, anywhere; a
/// value under a name that says it is a secret; and, in free words only, a run long enough to be a key.
/// A record is looked at value by value, as the texts are and not as JSON writes them.
/// </summary>
/// <remarks>
/// <para>What is not taken for one, because it is a run by nature and meant to be kept: a commit's id, a digest
/// ("sha256:…", "sha1:…"), a number written "0x…", and any other run of hexadecimal, unless a secret's name comes
/// shortly before it on the same line (within three words, or directly before "=" or ":"). A ref is judged as a ref:
/// a part of a path is never a name that something is given to ("fix/token=refresh-flow" is a branch), and a long
/// branch name made of words and numbers is not a key. A name followed by a colon and an ordinary word or a count
/// ("The token: expired", "CI pass: 12/12", "Authorization: lost") says nothing secret.</para>
/// <para>This is a guard against mistakes, not a guarantee. It knows shapes, and a credential need not have one: a
/// password that is an ordinary word, a token of a make it has not heard of, a key split over two fields all pass.
/// What keeps credentials out of the journal is that nothing which holds one is ever given to it: its callers pass
/// ids, digests, states and a few words of their own, and never what a host or a program answered.</para>
/// </remarks>
internal static partial class JournalSecrets
{
    // What a provider issued, by how it begins or is built. Case counts: these are made by programs.
    [GeneratedRegex("""(?<![A-Za-z0-9])(?:(?:gh[pousr]|github_pat)_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_\-]{10,}|AKIA[0-9A-Z]{16}(?![A-Za-z0-9])|xox[abprs]-[A-Za-z0-9\-]{10,}|sk-(?=[A-Za-z0-9_\-]{0,200}[0-9])(?=[A-Za-z0-9_\-]{0,200}[A-Z])[A-Za-z0-9_\-]{20,}|[sr]k_(?:live|test)_[A-Za-z0-9]{10,}|ya29\.[A-Za-z0-9_\-.]{10,}|npm_[A-Za-z0-9]{30,}|AIza[0-9A-Za-z_\-]{30,}|eyJ[A-Za-z0-9_\-]{8,}\.eyJ[A-Za-z0-9_\-]{4,}|eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,})|https://hooks\.slack\.com/services/[A-Za-z0-9/]{20,}|-----BEGIN [A-Z0-9 ]+-----""",
        RegexOptions.CultureInvariant)]
    private static partial Regex Issued();

    /// <summary>
    /// The shapes of credentials a provider issued, as one pattern: GitHub's and GitLab's tokens, a cloud account's
    /// key id, chat, payment, package and API tokens by their beginnings, a signed token of three parts, a chat
    /// webhook's address, and the first line of a key block. For whoever keeps a list of its own (the scenario
    /// store, the quoting of what a host said) to ask instead.
    /// </summary>
    /// <remarks>
    /// This, <see cref="Kind"/> and <see cref="Armoured"/> are asked by other components (the scenario store and the
    /// quoting): their names, parameters and what they return stay as they are. Shapes are added to the pattern;
    /// none is taken out or narrowed without those callers.
    /// </remarks>
    public static Regex IssuedShapes => Issued();

    /// <summary>Whether <paramref name="text"/> has one of <see cref="IssuedShapes"/> in it.</summary>
    public static bool IsIssued(string? text) => !string.IsNullOrEmpty(text) && Issued().IsMatch(text);

    // A name that says what follows is a secret, and what follows. A part of a path is not such a name: nothing
    // before it may be a letter, a digit, "/" or (but for the name's own first words) "_" or "-".
    [GeneratedRegex("""(?<![A-Za-z0-9/_\-])(?:[A-Za-z0-9]+[_\-])*(?<name>password|passwd|passphrase|pwd|pw|pass|secret|token|api[_\-]?key|access[_\-]?key|private[_\-]?key|account[_\-]?key|shared[_\-]?access[_\-]?key|client[_\-]?secret|credentials?|signature|sig|auth)(?<sep>[^\S\r\n]*[=:][^\S\r\n]*|[^\S\r\n]+(?:is|was)[^\S\r\n]+|[^\S\r\n]+)(?<value>[^\s&;]+)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Named();

    // A header that carries a credential, and a sign-in inside an address (a name and a password, or one long word before the "@").
    [GeneratedRegex("""\bauthorization[^\S\r\n]*[:=][^\S\r\n]*(?:(?<scheme>basic|bearer|token|digest|negotiate)[^\S\r\n]+)?(?<value>\S+)|\b(?<bearer>bearer)[^\S\r\n]+(?<value>[A-Za-z0-9._~+/=\-]{8,})|[A-Za-z][A-Za-z0-9+.\-]*://(?<signin>[^\s/@:]*:[^\s/@]+|[^\s/@:]{20,})@""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Carried();

    // In free words besides: a Basic header's value, a cookie, and what follows a password's name with no sign between.
    [GeneratedRegex("""(?i:\bbasic)\s+(?=[A-Za-z0-9+/]*(?:[0-9+/]|[a-z][A-Z]))[A-Za-z0-9+/]{8,}={0,2}(?![A-Za-z0-9])|(?i:\b(?:set-)?cookie)\s*[:=]""", RegexOptions.CultureInvariant)]
    private static partial Regex Worded();

    // A run of the letters a key is written in, from 40: judged by what it is made of (see Wordy).
    [GeneratedRegex("""(?<![A-Za-z0-9+/_\-])[A-Za-z0-9+/_\-]{40,}(?![A-Za-z0-9+/_\-])""", RegexOptions.CultureInvariant)]
    private static partial Regex Long();

    // Hexadecimal from 32 with a secret's name shortly before it on the same line: directly before "=" or ":", or within three words.
    [GeneratedRegex("""(?<![A-Za-z0-9])(?:pass(?:word|wd|phrase)?|pwd|pw|secret|token|key|api[_\-]?key|credentials?|auth[a-z]*|signature|sig)(?![A-Za-z0-9])[^\S\r\n]*(?:[:=][^\S\r\n]*|(?:[^\s:=]+[^\S\r\n]+){0,3})(?:0x)?[0-9a-fA-F]{32,}(?![A-Za-z0-9])""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamedHex();

    // The body of a key block with its first line gone: three lines or more of base64, the first of them full (64).
    [GeneratedRegex("""(?:^|\n)[A-Za-z0-9+/]{64}\r?\n(?:[A-Za-z0-9+/]{64}\r?\n)+[A-Za-z0-9+/]{1,64}={0,2}(?:\r?\n|$)""", RegexOptions.CultureInvariant)]
    private static partial Regex Body();

    [GeneratedRegex("""-----BEGIN [A-Z0-9 ]+-----""", RegexOptions.CultureInvariant)]
    private static partial Regex Begin();

    [GeneratedRegex("""-----END [A-Z0-9 ]+-----""", RegexOptions.CultureInvariant)]
    private static partial Regex End();

    /// <summary>
    /// Where the key blocks in <paramref name="text"/> are: each from the start of its BEGIN line through its END
    /// line, or to the end of the text where no END follows. All of each span is the credential, also the lines
    /// between, which by themselves have no shape that is looked for: whoever takes a text apart line by line or
    /// word by word asks this first.
    /// </summary>
    public static IReadOnlyList<(int Start, int Length)> Armoured(string? text)
    {
        var spans = new List<(int, int)>();
        if (string.IsNullOrEmpty(text)) return spans;
        for (var begin = Begin().Match(text); begin.Success;)
        {
            var end = End().Match(text, begin.Index + begin.Length);
            var to = end.Success ? end.Index + end.Length : text.Length;
            spans.Add((begin.Index, to - begin.Index));
            if (to >= text.Length) break;
            begin = Begin().Match(text, to);
        }
        return spans;
    }

    /// <summary>A value that is an ordinary word, or a count, a ratio, a time: what stands after a colon in a sentence.</summary>
    private static bool Ordinary(string value)
    {
        var v = value.TrimEnd('.', ',', ';', ')', '!', '?', '"', '\'');
        if (v.Length == 0) return true;
        if (v.All(char.IsAsciiLetter)) return true;
        return char.IsAsciiDigit(v[0]) && v.All(c => char.IsAsciiDigit(c) || c is '/' or '.' or ',' or ':' or '%' or '-');
    }

    /// <summary>Whether a part of a long run reads as a word or a number: letters with at most two capitals inside them, digits, or letters and then a few digits ("P56", "v2").</summary>
    private static bool Wordy(ReadOnlySpan<char> part)
    {
        var at = 0;
        var capitals = 0;
        while (at < part.Length && char.IsAsciiLetter(part[at]))
        {
            if (at > 0 && char.IsAsciiLetterUpper(part[at]) && char.IsAsciiLetterLower(part[at - 1])) capitals++;
            at++;
        }
        var letters = at;
        while (at < part.Length && char.IsAsciiDigit(part[at])) at++;
        return at == part.Length && capitals <= 2 && letters <= 24 && (letters == 0 || part.Length - letters <= 6);
    }

    /// <summary>Whether a long run is a key and not a name: it has digits and both cases, and some part of it between "-", "_", "/" and "+" does not read as a word or a number.</summary>
    private static bool KeyLike(string run)
    {
        if (!run.Any(char.IsAsciiDigit) || !run.Any(char.IsAsciiLetterUpper) || !run.Any(char.IsAsciiLetterLower)) return false;
        var span = run.AsSpan();
        while (true)
        {
            var cut = span.IndexOfAny("-_/+");
            if (!Wordy(cut < 0 ? span : span[..cut])) return true;
            if (cut < 0) return false;
            span = span[(cut + 1)..];
        }
    }

    private static bool KeyedIn(string text, bool words)
    {
        foreach (Match m in Named().Matches(text))
        {
            var (name, sep, value) = (m.Groups["name"].Value, m.Groups["sep"].Value, m.Groups["value"].Value);
            if (sep.Contains('='))
            {
                if (value.Length >= 4) return true;
            }
            else if (sep.Contains(':'))
            {
                if (value.Length >= 4 && !Ordinary(value)) return true;
            }
            // "the password is hunter2", "pass hunter2": in free words, after a password's own name, a word of letters and digits.
            else if (words && name.StartsWith('p') | name.StartsWith('P') && value.Length >= 6 && value.Any(char.IsAsciiDigit) && value.Any(char.IsAsciiLetter)) return true;
        }
        foreach (Match m in Carried().Matches(text))
        {
            if (m.Groups["signin"].Success) return true;
            var value = m.Groups["value"].Value;
            if (m.Groups["scheme"].Success ? value.Length >= 8 : m.Groups["bearer"].Success ? !Ordinary(value) : value.Length >= 4 && !Ordinary(value)) return true;
        }
        return false;
    }

    private static bool RunIn(string text)
    {
        if (Worded().IsMatch(text) || NamedHex().IsMatch(text) || Body().IsMatch(text)) return true;
        foreach (Match m in Long().Matches(text))
            if (KeyLike(m.Value)) return true;
        return false;
    }

    /// <summary>
    /// What kind of credential <paramref name="text"/> has the shape of, or null when it has none. With
    /// <paramref name="words"/>, for words a caller made up or that came from outside (why something is paused,
    /// what a host answered, a cursor's value): long runs and a password named in a sentence are looked for too.
    /// Without, for an id, a digest or a record's own texts, which are runs and are meant to be.
    /// </summary>
    public static SecretKind? Kind(string? text, bool words = false)
    {
        if (string.IsNullOrEmpty(text)) return null;
        if (Issued().IsMatch(text)) return SecretKind.Issued;
        if (KeyedIn(text, words)) return SecretKind.Keyed;
        return words && RunIn(text) ? SecretKind.Run : null;
    }

    /// <summary>As <see cref="In(string?)"/>, for free words: see <see cref="Kind"/>.</summary>
    public static bool InWords(string? text) => Kind(text, words: true) != null;

    public static bool In(string? text) => Kind(text) != null;

    /// <summary>Whether any text anywhere in <paramref name="node"/> has such a shape.</summary>
    public static bool In(JsonNode? node) => node switch
    {
        JsonObject o => o.Any(p => In(p.Value)),
        JsonArray a => a.Any(In),
        JsonValue v => v.TryGetValue<string>(out var text) && In(text),
        _ => false,
    };

    // A path: a drive, a share, a folder of the system's or of an account's under the root, the account's own, or a name the system puts the account's folder in place of.
    [GeneratedRegex("""(?<![A-Za-z0-9])[A-Za-z]:[\\/]|\\\\[^\s\\/]+[\\/]|(?<![A-Za-z0-9.:/_\-])/(?:home|Users|root|var|etc|tmp|usr|opt|mnt|media|private|Volumes|srv)/[A-Za-z0-9._\-]+|(?<![A-Za-z0-9])~[\\/]|%(?:USERPROFILE|APPDATA|LOCALAPPDATA|HOMEPATH|TEMP|TMP)%|\$\{?HOME\b""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Paths();

    /// <summary>Names an account is given that say nothing of whose it is, and that any sentence or name may have in it.</summary>
    private static readonly HashSet<string> CommonNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "administrator", "default", "developer", "docker", "github", "jenkins", "runner", "runneradmin", "service", "system", "tester", "ubuntu", "vagrant", "vscode", "window", "worker", "builder", "public", "account", "person",
    };

    /// <summary>
    /// The account's name where it tells whose the account is: six characters or more, and not one of the names
    /// accounts are given by the dozen ("runner", "administrator", "ubuntu"). A shorter one ("owner", "test", "dev")
    /// is a word any name may have in it, and is left alone. Null when the account's name is not such a one.
    /// </summary>
    public static string? AccountName(string? name = null)
    {
        name ??= Environment.UserName;
        return name.Length >= 6 && !CommonNames.Contains(name) ? name : null;
    }

    /// <summary>What stands in a name where the account's own name was.</summary>
    public const string AccountMark = "(account)";

    /// <summary>
    /// <paramref name="text"/> with the account's name (<see cref="AccountName"/>), where it stands as a word of its
    /// own, replaced by <see cref="AccountMark"/>: the same text every time for the same name, so a holder's name
    /// that had the account in it is still one name, and still its holder's.
    /// </summary>
    public static string Unnamed(string text, string? name = null)
    {
        if (AccountName(name) is not { } account || text.Length == 0) return text;
        return Regex.Replace(text, "(?<![A-Za-z0-9])" + Regex.Escape(account) + "(?![A-Za-z0-9])", AccountMark, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>
    /// Whether <paramref name="text"/> looks like a path (a drive, a share, a folder of an account's or of the
    /// system's under the root, the account's own), which is how a person's name and where their things are get
    /// into a text: a holder's name and a reason are words of LlamaTree's own, and never one. With
    /// <paramref name="account"/>, also whether it has the account's name in it as a word, where that name tells
    /// whose the account is (<see cref="AccountName"/>). Nothing is refused for that alone: a holder's name is kept
    /// with the name taken out (<see cref="Unnamed"/>).
    /// </summary>
    public static bool Personal(string? text, bool account = false, string? name = null)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (Paths().IsMatch(text)) return true;
        return account && Unnamed(text, name) != text;
    }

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
