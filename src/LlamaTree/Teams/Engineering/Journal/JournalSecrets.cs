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
    /// <summary>
    /// How long one pattern may look, in milliseconds. Every look here is made to take a time that grows with the
    /// text's length and no faster, and none comes near this; it is the limit for a pattern that turns out not to.
    /// A look that runs out of it has found nothing and has not looked at everything: the text is then taken to
    /// have a credential's shape (<see cref="Kind"/>, <see cref="IsIssued"/>, <see cref="Armoured"/>,
    /// <see cref="Personal"/>), never to be clean. <see cref="IssuedShapes"/> is under it too, and throws
    /// (<see cref="RegexMatchTimeoutException"/>) to whoever asks the pattern itself.
    /// </summary>
    public const int MatchTimeout = 2000;

    // What a provider issued, by how it begins or is built. Case counts: these are made by programs.
    [GeneratedRegex("""(?<![A-Za-z0-9])(?:(?:gh[pousr]|github_pat)_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_\-]{10,}|A[KS]IA[0-9A-Z]{16}(?![A-Za-z0-9])|xox[abprs]-[A-Za-z0-9\-]{10,}|sk-(?=[A-Za-z0-9_\-]{0,200}[0-9])(?=[A-Za-z0-9_\-]{0,200}[A-Z])[A-Za-z0-9_\-]{20,}|[sr]k_(?:live|test)_[A-Za-z0-9]{10,}|ya29\.[A-Za-z0-9_\-.]{10,}|npm_[A-Za-z0-9]{30,}|AIza[0-9A-Za-z_\-]{30,}|eyJ[A-Za-z0-9_\-]{8,}\.eyJ[A-Za-z0-9_\-]{4,}|eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,})|https://hooks\.slack\.com/services/[A-Za-z0-9/]{20,}|-----BEGIN (?:[A-Z0-9]+ )*PRIVATE KEY(?: BLOCK)?-----""",
        RegexOptions.CultureInvariant, MatchTimeout)]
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
    /// none is taken out or narrowed without those callers. (The pattern has a key block's first line in it
    /// wherever it stands; <see cref="Kind"/> and <see cref="Armoured"/> tell a block from a mention of one, and
    /// <see cref="IsIssued"/> and this pattern do not.)
    /// </remarks>
    public static Regex IssuedShapes => Issued();

    // The shapes of Issued() but for a signed token of three parts and a key block's first line, which are looked for apart (Signed, Begin).
    [GeneratedRegex("""(?<![A-Za-z0-9])(?:(?:gh[pousr]|github_pat)_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_\-]{10,}|A[KS]IA[0-9A-Z]{16}(?![A-Za-z0-9])|xox[abprs]-[A-Za-z0-9\-]{10,}|sk-(?=[A-Za-z0-9_\-]{0,200}[0-9])(?=[A-Za-z0-9_\-]{0,200}[A-Z])[A-Za-z0-9_\-]{20,}|[sr]k_(?:live|test)_[A-Za-z0-9]{10,}|ya29\.[A-Za-z0-9_\-.]{10,}|npm_[A-Za-z0-9]{30,}|AIza[0-9A-Za-z_\-]{30,})|https://hooks\.slack\.com/services/[A-Za-z0-9/]{20,}""",
        RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex IssuedPlain();

    private static bool Token(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '-';

    /// <summary>
    /// Whether <paramref name="text"/> has a signed token in it, as <see cref="IssuedShapes"/> has them ("eyJ…" and
    /// a dot and "eyJ…", or three parts with dots between). Looked for by hand, in one pass: the pattern asks every
    /// "eyJ" in a long run of such letters for the whole rest of the run, which for a megabyte of them takes seconds.
    /// </summary>
    private static bool Signed(string text)
    {
        // A run of such letters is read once, for all the places in it a token could begin: where it ends, and whether what follows it there makes it a token.
        var (runEnd, tail) = (-1, false);
        for (var at = text.IndexOf("eyJ", StringComparison.Ordinal); at >= 0; at = text.IndexOf("eyJ", at + 1, StringComparison.Ordinal))
        {
            if (at > 0 && char.IsAsciiLetterOrDigit(text[at - 1])) continue;
            if (at + 3 > runEnd)
            {
                runEnd = at + 3;
                while (runEnd < text.Length && Token(text[runEnd])) runEnd++;
                tail = false;
                if (runEnd < text.Length && text[runEnd] == '.')
                {
                    var second = runEnd + 1;
                    while (second < text.Length && Token(text[second])) second++;
                    var length = second - runEnd - 1;
                    if (length >= 7 && text.AsSpan(runEnd + 1, 3).SequenceEqual("eyJ")) tail = true;
                    else if (length >= 8 && second < text.Length && text[second] == '.')
                    {
                        var third = second + 1;
                        while (third < text.Length && third - second - 1 < 8 && Token(text[third])) third++;
                        tail = third - second - 1 >= 8;
                    }
                }
            }
            if (tail && runEnd - at - 3 >= 8) return true;
        }
        return false;
    }

    /// <summary>Whether <paramref name="text"/> has one of <see cref="IssuedShapes"/> in it. (Asked in parts, each in one pass: see <see cref="Signed"/>.)</summary>
    public static bool IsIssued(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        try { return Issued(text) || Plainer(text) is { } plainer && Issued(plainer); }
        catch (RegexMatchTimeoutException) { return true; }   // not looked through in time: not known to be clean
        static bool Issued(string text) => IssuedPlain().IsMatch(text) || Begin().IsMatch(text) || Signed(text);
    }

    /// <summary>
    /// <paramref name="text"/> as it reads where it was written so as not to be found: letters of other alphabets
    /// that look like Latin ones as those ("ghр_…" with a Cyrillic "р"), a few named entities as their characters
    /// (<c>&amp;lowbar;</c>, <c>&amp;hyphen;</c>, <c>&amp;colon;</c>, <c>&amp;equals;</c>, <c>&amp;period;</c>, <c>&amp;sol;</c>,
    /// <c>&amp;plus;</c>, <c>&amp;commat;</c>), and what is percent-encoded decoded once ("%3A", so a text that was encoded
    /// twice and decoded once by whoever asks is read). Null where there is nothing of that in it. In one pass.
    /// </summary>
    /// <remarks>
    /// Stated limits: a token cut in two by a line break is two halves and is not put together (joining lines
    /// would make a token of any two words); a text encoded three times, an entity that is not in the list, and a
    /// look-alike that is not in the table pass. Whoever asks has normalised the text once before (NFKC, marks,
    /// "%XX", numeric entities): this is one step more, not all there could be.
    /// </remarks>
    internal static string? Plainer(string text)
    {
        var first = text.AsSpan().IndexOfAnyExcept(Unchanged);
        if (first < 0) return null;
        var plain = new System.Text.StringBuilder(text.Length).Append(text, 0, first);
        var changed = false;
        for (var i = first; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '%' && i + 2 < text.Length && char.IsAsciiHexDigit(text[i + 1]) && char.IsAsciiHexDigit(text[i + 2]) && Convert.ToInt32(text.Substring(i + 1, 2), 16) is >= 0x20 and < 0x7f and var code)
            {
                plain.Append((char)code);
                (i, changed) = (i + 2, true);
            }
            else if (c == '&' && Entity(text.AsSpan(i)) is var (length, of) && length > 0)
            {
                plain.Append(of);
                (i, changed) = (i + length - 1, true);
            }
            else if (c > 0x7f && LookAlikes.TryGetValue(c, out var latin))
            {
                plain.Append(latin);
                changed = true;
            }
            else plain.Append(c);
        }
        return changed ? plain.ToString() : null;

        static (int Length, char Of) Entity(ReadOnlySpan<char> at)
        {
            foreach (var (name, of) in Entities)
                if (at.StartsWith(name, StringComparison.Ordinal)) return (name.Length, of);
            return (0, ' ');
        }
    }

    private static readonly (string Name, char Of)[] Entities =
    [
        ("&lowbar;", '_'), ("&UnderBar;", '_'), ("&hyphen;", '-'), ("&dash;", '-'), ("&colon;", ':'), ("&equals;", '='), ("&period;", '.'), ("&sol;", '/'), ("&plus;", '+'), ("&commat;", '@'),
    ];

    // Letters of the Cyrillic and Greek alphabets that are drawn as a Latin letter is.
    private static readonly Dictionary<char, char> LookAlikes = new()
    {
        ['а'] = 'a', ['е'] = 'e', ['о'] = 'o', ['р'] = 'p', ['с'] = 'c', ['х'] = 'x', ['у'] = 'y', ['і'] = 'i', ['ѕ'] = 's', ['ј'] = 'j', ['һ'] = 'h', ['ԁ'] = 'd', ['ԛ'] = 'q', ['ԝ'] = 'w', ['к'] = 'k', ['ӏ'] = 'l',
        ['А'] = 'A', ['В'] = 'B', ['Е'] = 'E', ['К'] = 'K', ['М'] = 'M', ['Н'] = 'H', ['О'] = 'O', ['Р'] = 'P', ['С'] = 'C', ['Т'] = 'T', ['Х'] = 'X', ['І'] = 'I', ['Ѕ'] = 'S', ['Ј'] = 'J', ['У'] = 'Y',
        ['ο'] = 'o', ['ν'] = 'v', ['ι'] = 'i', ['κ'] = 'k', ['ρ'] = 'p', ['α'] = 'a',
        ['Α'] = 'A', ['Β'] = 'B', ['Ε'] = 'E', ['Ζ'] = 'Z', ['Η'] = 'H', ['Ι'] = 'I', ['Κ'] = 'K', ['Μ'] = 'M', ['Ν'] = 'N', ['Ο'] = 'O', ['Ρ'] = 'P', ['Τ'] = 'T', ['Υ'] = 'Y', ['Χ'] = 'X',
    };

    // What a text is made of when there is nothing to read otherwise: ASCII but "%" and "&".
    private static readonly System.Buffers.SearchValues<char> Unchanged =
        System.Buffers.SearchValues.Create(string.Concat(Enumerable.Range(0, 0x80).Select(i => (char)i).Where(c => c is not ('%' or '&'))));

    // A name that says what follows is a secret, and what follows. A part of a path is not such a name: nothing
    // before it may be a letter, a digit, "/" or (but for the name's own first words) "_" or "-".
    [GeneratedRegex("""(?<![A-Za-z0-9/_\-])(?:[A-Za-z0-9]+[_\-])*(?<name>password|passwd|passphrase|pwd|pw|pass|secret|token|api[_\-]?key|access[_\-]?key|private[_\-]?key|account[_\-]?key|shared[_\-]?access[_\-]?key|client[_\-]?secret|credentials?|signature|sig|auth)(?<sep>[^\S\r\n]*[=:][^\S\r\n]*|[^\S\r\n]+(?:is|was)[^\S\r\n]+|[^\S\r\n]+)(?<value>[^\s&;]+)(?<more>[^\S\r\n]+[^\s]+)?""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Named();

    // A header that carries a credential, and a sign-in inside an address (a name and a password, or one long word before the "@").
    // (The address is found from its "://", with a scheme before it: looked for from each letter, a megabyte of letters took seconds.)
    [GeneratedRegex("""\bauthorization[^\S\r\n]*[:=][^\S\r\n]*(?:(?<scheme>basic|bearer|token|digest|negotiate)[^\S\r\n]+)?(?<value>\S+)|\b(?<bearer>bearer)[^\S\r\n]+(?<value>[A-Za-z0-9._~+/=\-]{8,})|://(?<=[A-Za-z][A-Za-z0-9+.\-]*://)(?<signin>[^\s/@:]*:[^\s/@]+|[^\s/@:]{20,})@""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Carried();

    // In free words besides: a Basic header's value, a cookie, and what follows a password's name with no sign between.
    [GeneratedRegex("""(?i:\bbasic)\s+(?=[A-Za-z0-9+/]*(?:[0-9+/]|[a-z][A-Z]))[A-Za-z0-9+/]{12,}={0,2}(?![A-Za-z0-9])""", RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Worded();

    // A cookie that is given: after "cookie" or "set-cookie" and ":" or "=", on the same line, something of the form name=value whose
    // value is 8 characters or more with a digit and a letter among them, or 24 or more of anything. ("See the cookie: it is set
    // twice" and "Set-Cookie: theme=dark; Path=/" give none.) Each line is read once from its first such word.
    private static bool CookieIn(string text)
    {
        for (var at = 0; (at = text.IndexOf("cookie", at, StringComparison.OrdinalIgnoreCase)) >= 0;)
        {
            var after = at + 6;
            var line = text.AsSpan(after).IndexOfAny('\r', '\n');
            var end = line < 0 ? text.Length : after + line;
            if (at == 0 || !char.IsAsciiLetterOrDigit(text[at - 1]) && text[at - 1] != '_')
            {
                var from = after;
                while (from < end && char.IsWhiteSpace(text[from])) from++;
                if (from < end && text[from] is ':' or '=')
                {
                    var rest = text.AsSpan(from + 1, end - from - 1);
                    while (rest.Length > 0)
                    {
                        var cut = rest.IndexOfAny(';', ' ', '\t');
                        var part = cut < 0 ? rest : rest[..cut];
                        if (part.IndexOf('=') is >= 1 and var sign)
                        {
                            var value = part[(sign + 1)..].Trim("\"',");
                            if (value.Length >= 24 || value.Length >= 8 && value.ContainsAnyInRange('0', '9') && value.ContainsAny(Letters)) return true;
                        }
                        if (cut < 0) break;
                        rest = rest[(cut + 1)..];
                    }
                    at = end;   // the rest of the line was read
                    continue;
                }
            }
            at = after;
        }
        return false;
    }

    // A member of a JSON object (or of something written like one) whose name says it is a secret, with a text for its value:
    // "password":"…", "apiKey": "…", 'client_secret': '…'. The name may have words before the secret's own ("userPassword", "db_token").
    [GeneratedRegex("""["'][A-Za-z0-9_\-]{0,40}?(?<name>password|passwd|passphrase|pwd|pw|pass|secret|token|api[_\-]?key|access[_\-]?key|private[_\-]?key|account[_\-]?key|shared[_\-]?access[_\-]?key|client[_\-]?secret|credentials?|signature|sig|auth)["'][^\S\r\n]{0,8}:[^\S\r\n]{0,8}["'](?<value>[^"'\\\r\n]{4,200})["']""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Member();

    // A run of the letters a key is written in, from 40: judged by what it is made of (see Wordy).
    [GeneratedRegex("""(?<![A-Za-z0-9+/_\-])[A-Za-z0-9+/_\-]{32,}(?![A-Za-z0-9+/_\-])""", RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Long();

    // Hexadecimal from 24 with a secret's name shortly before it on the same line: directly before "=" or ":", or within three words
    // (none of which says it is a commit, a digest or an id). After the name also with "0x" or two letters before it (an account's id).
    // By hand, from each such run back over the few words before it: as a pattern, every name was a start from which the words that
    // follow were read to the end of the line, and a line of "key-key-key-…" took a time that grew with its length squared.
    // What it finds is what the pattern
    //   (?<![A-Za-z0-9])(?:pass(?:word|wd|phrase)?|pwd|pw|secret|token|key|api[_\-]?key|credentials?|auth[a-z]*|signature|sig|sid)(?![A-Za-z0-9])
    //   [^\S\r\n]*(?<between>[:=][^\S\r\n]*|(?:[^\s:=]+[^\S\r\n]+){0,3})(?:0x|[A-Z]{2})?[0-9a-fA-F]{24,}(?![A-Za-z0-9])        (letters of either case)
    // found, with the name that is furthest back taken for each run.
    private static bool NamedHexIn(string text)
    {
        static bool Alnum(char c) => char.IsAsciiLetterOrDigit(c);
        static bool Blank(char c) => c is not ('\r' or '\n') && (c is '\t' or '\v' or '\f' or '\u0085' || char.IsSeparator(c));
        static bool Space(char c) => c is '\r' or '\n' || Blank(c);
        static bool Name(ReadOnlySpan<char> w) =>
            w.Length is >= 2 and <= 64 && (w.Equals("pass", StringComparison.OrdinalIgnoreCase) || w.Equals("password", StringComparison.OrdinalIgnoreCase) || w.Equals("passwd", StringComparison.OrdinalIgnoreCase)
                || w.Equals("passphrase", StringComparison.OrdinalIgnoreCase) || w.Equals("pwd", StringComparison.OrdinalIgnoreCase) || w.Equals("pw", StringComparison.OrdinalIgnoreCase) || w.Equals("secret", StringComparison.OrdinalIgnoreCase)
                || w.Equals("token", StringComparison.OrdinalIgnoreCase) || w.Equals("key", StringComparison.OrdinalIgnoreCase) || w.Equals("apikey", StringComparison.OrdinalIgnoreCase) || w.Equals("credential", StringComparison.OrdinalIgnoreCase)
                || w.Equals("credentials", StringComparison.OrdinalIgnoreCase) || w.Equals("signature", StringComparison.OrdinalIgnoreCase) || w.Equals("sig", StringComparison.OrdinalIgnoreCase) || w.Equals("sid", StringComparison.OrdinalIgnoreCase)
                || w.StartsWith("auth", StringComparison.OrdinalIgnoreCase) && !w.ContainsAnyExcept(Letters))
            // (Longer than any name but "auth" and letters, which the pattern took at any length.)
            || w.Length > 64 && w.StartsWith("auth", StringComparison.OrdinalIgnoreCase) && !w.ContainsAnyExcept(Letters);

        static bool Seeded(ReadOnlySpan<char> w) => w.Equals("otp", StringComparison.OrdinalIgnoreCase) || w.Equals("totp", StringComparison.OrdinalIgnoreCase) || w.Equals("seed", StringComparison.OrdinalIgnoreCase)
            || w.Equals("secret", StringComparison.OrdinalIgnoreCase) || w.Equals("mfa", StringComparison.OrdinalIgnoreCase) || w.Equals("2fa", StringComparison.OrdinalIgnoreCase);

        for (var i = 1; i < text.Length; i++)
        {
            if (!Alnum(text[i])) continue;
            var start = i;
            while (i + 1 < text.Length && Alnum(text[i + 1])) i++;
            // A run that begins after a blank, ":" or "=", and is hexadecimal from 24, with "0x" or two letters before it or without.
            var before = text[start - 1];
            if (!Blank(before) && before is not (':' or '=')) continue;
            var run = text.AsSpan(start, i + 1 - start);
            var hex = run.Length >= 24 && !run.ContainsAnyExcept(HexDigits)
                || run.Length >= 26 && !run[2..].ContainsAnyExcept(HexDigits) && (char.IsAsciiLetter(run[0]) && char.IsAsciiLetter(run[1]) || run[0] == '0' && run[1] is 'x' or 'X')
                // From 16 where it has digits and letters both: "token deadbeefcafe1234". (A number of 16 digits, or a word of the letters a to f, is neither.)
                || run.Length >= 16 && !run.ContainsAnyExcept(HexDigits) && run.ContainsAnyInRange('0', '9') && run.ContainsAnyExceptInRange('0', '9');
            // A seed for one-time passwords: 16 or more of base32's capitals and digits, after a name that says so. (One that stands alone is not told from a word in capitals, and passes.)
            var seed = !hex && run.Length >= 16 && !run.ContainsAnyExcept(Base32Capitals);
            if (!hex && !seed) continue;

            // Directly after a name and ":" or "=".
            var at = start;
            while (at > 0 && Blank(text[at - 1])) at--;
            if (at > 0 && text[at - 1] is ':' or '=')
            {
                var end = at - 1;
                while (end > 0 && Blank(text[end - 1])) end--;
                var from = end;
                while (from > 0 && Alnum(text[from - 1])) from--;
                if (seed ? Seeded(text.AsSpan(from, end - from)) : Name(text.AsSpan(from, end - from))) return true;   // (what stands between is ":" or "=": nothing that says it is an id)
                continue;
            }
            if (at == start) continue;   // after ":" or "=" that follows no name

            // Within three words: the words before the run, from the nearest back, and the name that is furthest back among them.
            // A word has no ":" and no "="; the name may be the end of a word (the words after it then count, at most three), or
            // stand inside one (what is left of that word then counts as one).
            int? name = null, after = null;
            var (edge, words) = (at, 0);   // the end of the word looked at, and how many whole words lie between it and the run
            while (edge > 0 && words <= 3)
            {
                var first = edge;
                while (first > 0 && !Space(text[first - 1])) first--;
                if (first == edge) break;   // the line's beginning
                var word = text.AsSpan(first, edge - first);
                var open = word.LastIndexOfAny(':', '=') + 1;   // nothing before the last ":" or "=" of the word can be gone over
                for (var k = open; k < word.Length; k++)
                {
                    if (!Alnum(word[k])) continue;
                    var n = k;
                    while (n + 1 < word.Length && Alnum(word[n + 1])) n++;
                    // The end of the word with at most three words after it, or inside the word with at most two.
                    if ((n + 1 == word.Length ? words <= 3 : words <= 2) && (seed ? Seeded(word[k..(n + 1)]) : Name(word[k..(n + 1)])))
                    {
                        (name, after) = (first + k, first + n + 1);
                        break;
                    }
                    k = n;
                }
                if (open > 0) break;
                edge = first;
                while (edge > 0 && Blank(text[edge - 1])) edge--;
                if (edge == first) break;   // a line break before the word
                words++;
            }
            if (name == null) continue;
            var between = after!.Value;
            while (between < start && Blank(text[between])) between++;
            if (!SaysId().IsMatch(text.AsSpan(between, start - between))) return true;
        }
        return false;
    }

    private static readonly System.Buffers.SearchValues<char> HexDigits = System.Buffers.SearchValues.Create("0123456789abcdefABCDEF");
    private static readonly System.Buffers.SearchValues<char> Base32Capitals = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567");
    private static readonly System.Buffers.SearchValues<char> SmallHex = System.Buffers.SearchValues.Create("0123456789abcdef");
    private static readonly System.Buffers.SearchValues<char> Letters = System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ");

    // The body of a key block with its first line gone: three lines or more of base64, the first of them full (64).
    [GeneratedRegex("""(?:^|\n)[A-Za-z0-9+/]{64}\r?\n(?:[A-Za-z0-9+/]{64}\r?\n)+[A-Za-z0-9+/]{1,64}={0,2}(?:\r?\n|$)""", RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Body();

    // One line out of a key block's body: how a key written in DER begins in base64.
    [GeneratedRegex("""(?<![A-Za-z0-9+/])(?:MII[A-Za-z0-9+/]{28,}|b3BlbnNzaC1rZXktdjE[A-Za-z0-9+/]{12,})""", RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Der();

    // Says that the run after it is an id of something, not a secret.
    [GeneratedRegex("""\b(?:commit|sha\d*|digest|hash|checksum|revision|rev|tree|blob|object|id|etag|md5)\b""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex SaysId();

    // A name in a program: a word, or words joined by dots, with or without "()" at its end.
    [GeneratedRegex("""^[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)+(?:\(\))?$|^[A-Za-z_][A-Za-z0-9_]*\(\)$""", RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Expression();

    // Words in small letters joined by "-" or "_", the last with a digit or two at most ("github-app", "oauth2", "good1").
    [GeneratedRegex("""^[a-z]+(?:[_\-][a-z]+)*[0-9]{0,2}$""", RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Plainly();

    [GeneratedRegex("""^[A-Za-z]+[0-9]+$""", RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Numbered();

    /// <summary>
    /// A name in a program written as words run together, each beginning with a capital
    /// ("BookingIntervalOverlapValidator2Tests"): words of a capital and small letters, or of two small letters or more, two to
    /// four capitals that no small letter follows, and digits. Read in one pass (as a pattern,
    /// <c>^(?:[A-Z]?[a-z]{2,}|[A-Z]{2,4}(?![a-z])|[0-9]{1,3})+$</c>, it tried every way to cut a long word up).
    /// </summary>
    private static bool Camel(ReadOnlySpan<char> run)
    {
        if (run.Length == 0) return false;
        for (var at = 0; at < run.Length;)
        {
            int Count(ReadOnlySpan<char> of, int from, Func<char, bool> such)
            {
                var n = 0;
                while (from + n < of.Length && such(of[from + n])) n++;
                return n;
            }
            if (char.IsAsciiDigit(run[at])) { at += Count(run, at, char.IsAsciiDigit); continue; }
            var capitals = Count(run, at, char.IsAsciiLetterUpper);
            var small = Count(run, at + capitals, char.IsAsciiLetterLower);
            if (capitals == 0 && small == 0) return false;
            // Before small letters the last capital is their word's, and the capitals before it are words of two to four: so not one alone.
            // (A capital and one small letter is a word too: "Of", "To", "Is". Two small letters at least where no capital begins them.)
            if (small > 0 ? capitals == 0 && small < 2 || capitals == 2 : capitals < 2) return false;
            at += capitals + small;
        }
        return true;
    }

    [GeneratedRegex("""^[0-9]{1,4}:[A-Za-z]+[0-9]*$""", RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex HostsId();

    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase) { "none", "null", "nil", "true", "false", "undefined", "empty", "default", "optional", "required", "missing", "unset",
        // What is said of a password, and what stands in a place where one will be: after a password's name and a colon these are no password.
        "changeme", "example", "placeholder", "password", "secret", "redacted", "hidden", "masked", "removed", "rotated", "revoked", "unknown", "expired", "invalid", "incorrect", "mismatch", "rejected", "accepted", "disabled",
        "enabled", "protected", "encrypted", "forbidden", "changed", "unchanged", "mandatory", "forgotten", "confirmed", "verified", "generated", "randomised", "randomized", "different", "identical", "sensitive",
    };

    private static readonly string[] Passwords = ["password", "passwd", "passphrase", "pwd", "pw", "pass"];

    /// <summary>
    /// A value after a secret's name that is not one: a word of a programming language that says "nothing" or
    /// "yes", a name in a program (words joined by dots), or, after a name that is not a password's own, plain
    /// small words. ("secret=None", "token = request.token", "auth: github-app", "sig: good1".)
    /// </summary>
    private static bool Harmless(string name, string value)
    {
        var v = value.TrimEnd('.', ',', ';', ')', '!', '?', '"', '\'');
        if (v.Length == 0 || Keywords.Contains(v) || Expression().IsMatch(v) || Expression().IsMatch(value)) return true;
        return !Passwords.Contains(name, StringComparer.OrdinalIgnoreCase) && Plainly().IsMatch(v);
    }

    /// <summary>
    /// Whether a long run is one of a host's own ids written in base64: an older node id ("011:PullRequest123") or a
    /// page's cursor ("cursor:…"). Stated limit: anyone can write a secret after the word "cursor:" and encode it, and
    /// it then passes as one; what is kept that way is what its writer chose to hide, which no shape can tell.
    /// </summary>
    private static bool HostsOwn(string run)
    {
        if (run.Length > 600) return false;
        // A node id of the newer make: what it is of in capitals ("PR", "PRRT", "IC"), "_", and numbers packed and written in base64,
        // which begin "kwDO", "kgDO", "kwHO" or "kgHO". (The same stated limit: a secret written after such a beginning passes as one.)
        if (run.Length <= 80 && run.IndexOf('_') is >= 1 and <= 6 and var bar && run.AsSpan(0, bar).IndexOfAnyExceptInRange('A', 'Z') < 0
            && run.AsSpan(bar + 1) is { Length: >= 8 } packed && packed[0] == 'k' && packed[1] is 'w' or 'g' && packed[2] is 'D' or 'H' && packed[3] == 'O') return true;
        var text = run.Replace('-', '+').Replace('_', '/');
        Span<byte> bytes = stackalloc byte[512];
        if (!Convert.TryFromBase64String(text.PadRight((text.Length + 3) / 4 * 4, '='), bytes, out var n) || n == 0) return false;
        // A page's cursor says so in its first word, and what follows may be bytes that are no text; an older id is text throughout.
        if (bytes[..n].StartsWith("cursor:"u8)) return true;
        foreach (var b in bytes[..n]) if (b is < 0x20 or > 0x7e) return false;
        return HostsId().IsMatch(System.Text.Encoding.ASCII.GetString(bytes[..n]));
    }

    /// <summary>Whether a long run is a secret written in base32: small letters and the digits 2 to 7 only, with letters past "f" (so not hexadecimal) and digits among them (so not a word).</summary>
    private static bool Base32(string run) =>
        run.Length >= 32 && run.All(c => c is >= 'a' and <= 'z' or >= '2' and <= '7') && run.Any(c => c > 'f') && run.Count(char.IsAsciiDigit) >= 4;

    // The first line of a private key's block, of any make ("RSA PRIVATE KEY", "OPENSSH PRIVATE KEY", "ENCRYPTED PRIVATE KEY",
    // "PGP PRIVATE KEY BLOCK"). A public key, a certificate, a request for one and a signed message begin so too and are no
    // secrets: they are not looked for (since the eighth review; the scenario store and the quoting go by this one rule).
    [GeneratedRegex("""-----BEGIN (?<label>(?:[A-Z0-9]+ )*PRIVATE KEY(?: BLOCK)?)-----""", RegexOptions.CultureInvariant, MatchTimeout)]
    private static partial Regex Begin();

    // A line of a key block's body: base64, or one of the headers an older block has ("Proc-Type: 4,ENCRYPTED").
    // (Read in one pass: as a pattern, ^[^\S\r\n]*(?:[A-Za-z0-9+/=]+|[A-Za-z\-]+: [A-Za-z0-9,\- ]+)[^\S\r\n]*$, a long line of blanks after a header's name was gone over once for each of them.)
    private static bool BodyLine(ReadOnlySpan<char> line)
    {
        static bool Blank(char c) => char.IsWhiteSpace(c) && c is not ('\r' or '\n');
        while (line.Length > 0 && Blank(line[0])) line = line[1..];
        var (at, last) = (0, line.Length);
        while (last > 0 && Blank(line[last - 1])) last--;
        if (last == 0) return false;
        while (at < last && (char.IsAsciiLetterOrDigit(line[at]) || line[at] is '+' or '/' or '=')) at++;
        if (at == last) return true;
        at = 0;
        while (at < line.Length && (char.IsAsciiLetter(line[at]) || line[at] == '-')) at++;
        if (at == 0 || at + 2 >= line.Length || line[at] != ':' || line[at + 1] != ' ') return false;
        var value = at + 2;
        // What a header says: letters, digits, ",", "-" and spaces, and then only blanks to the end of the line.
        at = value;
        while (at < line.Length && (char.IsAsciiLetterOrDigit(line[at]) || line[at] is ',' or '-' or ' ')) at++;
        if (at == value) return false;
        while (at < line.Length && Blank(line[at])) at++;
        return at == line.Length;
    }

    /// <summary>
    /// Where the key blocks in <paramref name="text"/> are. All of each span is the credential, also the lines
    /// between, which by themselves have no shape that is looked for: whoever takes a text apart line by line or
    /// word by word asks this first.
    /// </summary>
    /// <remarks>
    /// A block is a BEGIN line that stands alone on its line, through the END line of the same name that stands
    /// alone on its; or, where a block was written on one line, from BEGIN through the END of the same name with
    /// nothing but key material between. A BEGIN line alone on its line with no END of its own is a block that was
    /// cut off: the span is that line and the lines of key material that follow it (base64 and a block's headers),
    /// and stops at the first line that is not, so it never takes the rest of the text. A BEGIN line inside a
    /// sentence ("the file starts with -----BEGIN CERTIFICATE----- and …") is a mention of one: no span, and no
    /// credential (<see cref="Kind"/>).
    /// </remarks>
    public static IReadOnlyList<(int Start, int Length)> Armoured(string? text)
    {
        try { return ArmouredIn(text); }
        catch (RegexMatchTimeoutException) { return [(0, text!.Length)]; }   // not looked through in time: all of it is taken for one
    }

    private static List<(int Start, int Length)> ArmouredIn(string? text)
    {
        var spans = new List<(int, int)>();
        if (string.IsNullOrEmpty(text)) return spans;
        var from = 0;
        // Each line is read once, however many BEGIN lines stand on it: where it starts, where its first letter is, and where it ends.
        var (lineStart, first, newline, looked) = (0, -1, -2, 0);
        for (var begin = Begin().Match(text); begin.Success; begin = Begin().Match(text, Math.Max(from, begin.Index + begin.Length)))
        {
            if (begin.Index < from) continue;
            var end = "-----END " + begin.Groups["label"].Value + "-----";
            var after = begin.Index + begin.Length;
            if (text.LastIndexOf('\n', begin.Index - 1 < 0 ? 0 : begin.Index - 1, begin.Index - looked) is >= 0 and var before && before < begin.Index) (lineStart, first) = (before + 1, -1);
            looked = begin.Index;
            if (first < lineStart)
            {
                first = lineStart;
                while (first < begin.Index && char.IsWhiteSpace(text[first])) first++;
            }
            if (newline < after && newline != text.Length) newline = text.IndexOf('\n', after) is >= 0 and var found ? found : text.Length;
            var lineEnd = newline < text.Length && newline > after && text[newline - 1] == '\r' ? newline - 1 : newline;
            var rest = after;
            while (rest < lineEnd && char.IsWhiteSpace(text[rest])) rest++;
            var alone = first >= begin.Index && rest == lineEnd;
            if (!alone)
            {
                // On one line with its END, and nothing but key material between: a block someone joined up.
                var (close, material) = (after, 0);
                while (close < lineEnd)
                {
                    var c = text[close];
                    if (c == '\\')
                    {
                        // A line end written out ("\n", "\r") is none of the key. (As when each is taken out in turn, first every "\n": so "\" and "\n" and "r" is one too.)
                        var next = close + 1;
                        while (next + 1 < lineEnd && text[next] == '\\' && text[next + 1] == 'n') next += 2;
                        if (next >= lineEnd || !(next == close + 1 ? text[next] is 'n' or 'r' : text[next] == 'r')) break;
                        close = next + 1;
                        continue;
                    }
                    if (!(char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=' or ' ')) break;
                    (close, material) = (close + 1, material + 1);
                }
                if (material < 16 || string.CompareOrdinal(text, close, end, 0, end.Length) != 0 || close + end.Length > lineEnd) continue;
                spans.Add((begin.Index, close + end.Length - begin.Index));
                from = close + end.Length;
                continue;
            }
            // Line by line: through the END line of the same name, or to the first line that is not key material.
            var to = lineEnd;
            for (var at = Next(text, lineEnd); at < text.Length;)
            {
                var stop = LineEnd(text, at);
                var line = text.AsSpan(at, stop - at);
                if (line.Trim().SequenceEqual(end)) { to = stop; break; }
                if (!BodyLine(line)) break;
                to = stop;
                at = Next(text, stop);
            }
            spans.Add((begin.Index, to - begin.Index));
            from = to;
        }
        return spans;

        static int LineEnd(string text, int at)
        {
            var n = text.IndexOf('\n', at);
            return n < 0 ? text.Length : n > 0 && text[n - 1] == '\r' && n - 1 >= at ? n - 1 : n;
        }
        static int Next(string text, int lineEnd) => lineEnd >= text.Length ? text.Length : text[lineEnd] == '\r' ? Math.Min(text.Length, lineEnd + 2) : lineEnd + 1;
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
    private static bool FewDigits(ReadOnlySpan<char> part)
    {
        var digits = 0;
        foreach (var c in part) if (char.IsAsciiDigit(c)) digits++;
        return digits <= 3;
    }

    private static bool KeyLike(string run)
    {
        if (Base32(run)) return true;
        if (!run.Any(char.IsAsciiDigit) || !run.Any(char.IsAsciiLetterUpper) || !run.Any(char.IsAsciiLetterLower)) return false;
        // A name in a program, however long, and one of a host's own ids in base64, are not keys.
        if (run.Count(char.IsAsciiDigit) <= 3 && Camel(run) || HostsOwn(run)) return false;
        var span = run.AsSpan();
        while (true)
        {
            var cut = span.IndexOfAny("-_/+");
            var part = cut < 0 ? span : span[..cut];
            // (Between "/": a commit's id or a digest in small hexadecimal, as an address of a file at a commit has it, is no key. Alone it is no such run.)
            var id = part.Length is >= 7 and <= 64 && !part.ContainsAnyExcept(SmallHex) && run.Contains('/');
            // (And a file's or a folder's name written as words run together, "PullRequestFeedbackReader", is a name there as it is alone.)
            var named = run.Contains('/') && part.Length <= 80 && FewDigits(part) && Camel(part);
            if (!id && !named && !Wordy(part)) return true;
            if (cut < 0) return false;
            span = span[(cut + 1)..];
        }
    }

    /// <summary>
    /// Whether a long run is something that is published and says so: a digest with its make before it ("sha512-…",
    /// as a page says what a script must be), or a public key of SSH (after "ssh-ed25519", "ssh-rsa", "ssh-dss",
    /// "ecdsa-sha2-nistp256" and their like, a run that begins "AAAA"). A long run of base64 that stands by itself is
    /// still taken for a key.
    /// </summary>
    private static bool Published(string text, int at, int length)
    {
        var run = text.AsSpan(at, length);
        if (run.StartsWith("sha512-") || run.StartsWith("sha384-") || run.StartsWith("sha256-") || run.StartsWith("sha1-")) return true;
        if (!run.StartsWith("AAAA")) return false;
        var end = at;
        while (end > 0 && text[end - 1] is ' ' or '\t') end--;
        if (end == at) return false;
        var start = end;
        while (start > 0 && end - start < 40 && (char.IsAsciiLetterOrDigit(text[start - 1]) || text[start - 1] is '-' or '@' or '.')) start--;
        var make = text.AsSpan(start, end - start);
        return make is "ssh-ed25519" or "ssh-rsa" or "ssh-dss" or "sk-ssh-ed25519@openssh.com" or "sk-ecdsa-sha2-nistp256@openssh.com" || make.StartsWith("ecdsa-sha2-nistp") && make.Length <= 22;
    }

    private static bool KeyedIn(string text, bool words)
    {
        foreach (Match m in Named().Matches(text))
        {
            var (name, sep, value) = (m.Groups["name"].Value, m.Groups["sep"].Value, m.Groups["value"].Value);
            if (sep.Contains('='))
            {
                if (value.Length >= 4 && !Harmless(name, value)) return true;
            }
            else if (sep.Contains(':'))
            {
                if (value.Length >= 4 && !Ordinary(value) && !Harmless(name, value)) return true;
                // "password: correcthorsebatterystaple": after a password's own name and a colon, letters alone are one where they are 8 or
                // more, the line ends with them, and they are not a word that is said of passwords (Keywords). Where the sentence goes
                // on, after "pass" ("CI pass: everything"), and after any other name ("token: expired"), letters alone are a word.
                var letters = value.TrimEnd('.', ',', ';', ')', '!', '?', '"', '\'');
                if (letters.Length >= 8 && !letters.AsSpan().ContainsAnyExcept(Letters) && !m.Groups["more"].Success && !name.Equals("pass", StringComparison.OrdinalIgnoreCase) && Passwords.Contains(name, StringComparer.OrdinalIgnoreCase) && !Keywords.Contains(letters)) return true;
            }
            // "the password is hunter2", "pass hunter2": in free words, after a password's own name, a word of letters and digits.
            // With no "is" between, the word begins with a letter ("pass 12of12 checks" is a count); and after the whole word
            // "password" or "passphrase", where the sentence goes on, it is not a plain word with a number at its end
            // ("the password reset2024 flow failed" names a flow).
            else if (words && name.StartsWith('p') | name.StartsWith('P') && value.Length >= 6 && value.Any(char.IsAsciiDigit) && value.Any(char.IsAsciiLetter)
                && (sep.Trim().Length > 0 || char.IsAsciiLetter(value[0]) && (name.Length < 8 || !m.Groups["more"].Success || !Numbered().IsMatch(value)))) return true;
        }
        foreach (Match m in Member().Matches(text))
            if (!Harmless(m.Groups["name"].Value, m.Groups["value"].Value)) return true;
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
        if (Worded().IsMatch(text) || CookieIn(text) || Body().IsMatch(text) || Der().IsMatch(text)) return true;
        if (NamedHexIn(text)) return true;
        // (From 32 characters a run is looked at for base32 alone, and from 40 for everything a key is told by.)
        foreach (Match m in Long().Matches(text))
        {
            if (Published(text, m.Index, m.Length)) continue;
            if (m.Length >= 40 ? KeyLike(m.Value) : Base32(m.Value)) return true;
        }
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
        try { return KindIn(text, words) ?? (Plainer(text) is { } plainer ? KindIn(plainer, words) : null); }
        catch (RegexMatchTimeoutException) { return SecretKind.Run; }   // not looked through in time: not known to be clean
    }

    private static SecretKind? KindIn(string text, bool words)
    {
        // A key block's first line counts where it is one (see Armoured), not where a sentence mentions it.
        // (Each part is asked once: the blocks were looked for again for every BEGIN line there was.)
        if (IssuedPlain().IsMatch(text) || Signed(text) || text.Contains("-----BEGIN ", StringComparison.Ordinal) && Armoured(text).Count > 0) return SecretKind.Issued;
        if (KeyedIn(text, words)) return SecretKind.Keyed;
        return words && RunIn(text) ? SecretKind.Run : null;
    }

    /// <summary>
    /// As <see cref="In(string?)"/>, for free words: see <see cref="Kind"/>. What the journal itself keeps is held
    /// to this, which is stricter than <see cref="Kind"/> in one thing: a key block's first line counts wherever it
    /// stands, also inside a sentence. The journal's words are a few of LlamaTree's own on one line, where nothing
    /// has a reason to mention one; whoever quotes what people wrote asks <see cref="Kind"/> and <see cref="Armoured"/>.
    /// </summary>
    public static bool InWords(string? text) => IsIssued(text) || Kind(text, words: true) != null;

    public static bool In(string? text) => IsIssued(text) || Kind(text) != null;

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
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout)]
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
        // (A literal between two looks at one character: linear. Were it ever not done in time, nothing of the text is given back.)
        try { return Regex.Replace(text, "(?<![A-Za-z0-9])" + Regex.Escape(account) + "(?![A-Za-z0-9])", AccountMark, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(MatchTimeout)); }
        catch (RegexMatchTimeoutException) { return AccountMark; }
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
        try { if (Paths().IsMatch(text)) return true; }
        catch (RegexMatchTimeoutException) { return true; }   // not looked through in time: not known to be free of one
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
