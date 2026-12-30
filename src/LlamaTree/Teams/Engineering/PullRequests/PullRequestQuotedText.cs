using System.Globalization;
using System.Net;
using System.Text;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// How a short piece of someone else's text (the name of a check, a workflow or a rule, a path, a login: chosen by
/// whoever has it on GitHub) is put into a sentence of LlamaTree's, how such a sentence is cut, and what is asked of
/// a whole text someone else wrote before any of it is carried. One place, used by everything that shows such text
/// beside <see cref="PrQuoted"/>.
/// <para>
/// Every question to the journal's detector is asked here. A text is bounded before it is asked
/// (<see cref="MaxLooked"/> characters, to the last whole word before that: what is beyond was not looked at, and
/// that is said, never taken for clean); it is asked as it is seen and as it reads once what can hide a shape is
/// undone (<see cref="Normal"/>); and a detector that fails is an answer that is not known, never "no credential".
/// </para>
/// </summary>
internal static class PrShown
{
    /// <summary>The most of a name that is shown.</summary>
    public const int MaxName = 80;
    /// <summary>The most of one text that is looked through for a credential's shape. What is longer is taken to be cut there: what is beyond was not looked at, and that is said.</summary>
    public const int MaxLooked = 8192;
    /// <summary>What stands for a name that has the shape of a credential in it: the name itself is not shown.</summary>
    public const string LeftOut = "(a name left out: it has the shape of a credential)";

    /// <summary>For tests alone: what is asked in place of the journal's detector whether a text has a credential's shape, in the flow of control that set it. It may throw.</summary>
    internal static readonly AsyncLocal<Func<string, bool>?> DetectorInTests = new();

    private static bool Unseen(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        // Letters, symbols and marks that draw nothing, every one the reader has in its own list (GitHubJson.Shown) and two it shows: the fillers, the blank Braille pattern,
        // the Khmer inherent vowels, the joiner of graphemes, the Mongolian selectors and vowel separator, the selectors of a variant (the two that choose an emoji's form
        // among them), and the character that stands for what could not be read.
        || rune.Value is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180F) or 0x2800 or 0x3164 or 0xFFA0 or 0xFFFD or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF);

    /// <summary>
    /// <paramref name="text"/> with what isn't seen folded away, by the one rule the reader has for a blank
    /// (<see cref="GitHubJson.Shown"/>): the end of a line stays, every other blank of any kind (a tab, a carriage
    /// return, a separator of lines or paragraphs, a space of any width) is one space, and every other control
    /// character, the joiners and non-joiners, the marks of direction, a byte order mark, the fillers and the
    /// selectors are left out. What is left is what a person would see, so that what is looked for in it (a
    /// credential's shape, a run of backticks) can't be hidden by a character nobody sees, and two words a blank
    /// stood between are never taken together.
    /// </summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var folded = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\n') folded.Append('\n');
            else if (Rune.IsWhiteSpace(rune)) folded.Append(' ');
            else if (Unseen(rune)) continue;
            else folded.Append(rune.ToString());
        }
        return folded.ToString();
    }

    /// <summary>
    /// What of <paramref name="text"/> is looked through, folded (<see cref="Fold"/>, lines ended by "\n"): all of
    /// it up to <see cref="MaxLooked"/> characters; of a longer one what ends with the last whole word before that,
    /// so that no word is looked at half (nothing at all where it is one word), and that it was cut.
    /// </summary>
    internal static (string Text, bool Cut) Bounded(string? text)
    {
        text ??= "";
        var cut = text.Length > MaxLooked;
        if (cut) text = text[..MaxLooked];
        var folded = Fold(text.ReplaceLineEndings("\n"));
        if (!cut) return (folded, false);
        var blank = folded.LastIndexOfAny([' ', '\n']);
        return (blank < 0 ? "" : folded[..blank], true);
    }

    /// <summary>
    /// <paramref name="text"/> as it reads once what can hide a shape from a detector that goes by characters is
    /// undone, once each: letters of another width or form as the plain ones (Unicode's compatibility form), marks
    /// that sit on a letter and characters of format left out, backticks left out (in Markdown they show as
    /// nothing), "%XX" and "&amp;#NN;" as the characters they stand for. Only ever asked about; never shown.
    /// A letter of another alphabet that looks like a Latin one is not told apart here.
    /// </summary>
    internal static string Normal(string text)
    {
        string plain;
        try { plain = text.Normalize(NormalizationForm.FormKC); }
        catch (ArgumentException) { plain = text; }
        var kept = new StringBuilder(plain.Length);
        foreach (var rune in plain.EnumerateRunes())
        {
            if (rune.Value == '`' || Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format) continue;
            kept.Append(rune.ToString());
        }
        plain = kept.ToString();
        if (plain.Contains('%')) plain = Uri.UnescapeDataString(plain);
        return plain.Contains('&') ? WebUtility.HtmlDecode(plain) : plain;
    }

    private static bool Asked(string text) => DetectorInTests.Value is { } instead ? instead(text) : JournalSecrets.Kind(text, words: true) != null;

    /// <summary>
    /// Whether <paramref name="text"/> (one line, a word, a name: already folded) has the shape of a credential: the
    /// journal's question for words that came from outside (<see cref="JournalSecrets.Kind"/>), asked of the text as
    /// it is and as it reads with what can hide a shape undone (<see cref="Normal"/>). The one question for what is
    /// taken out of a quotation and for whether a whole text is said to have a credential's shape, so the two agree.
    /// Null where it is not known: the text is longer than is looked through, or the detector failed.
    /// </summary>
    internal static bool? Shape(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (text.Length > MaxLooked) return null;
        try
        {
            if (Asked(text)) return true;
            var normal = Normal(text);
            return normal != text && Asked(normal);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    /// <summary>Where the keys in their armour are in <paramref name="text"/> (<see cref="JournalSecrets.Armoured"/>); null where the detector failed.</summary>
    internal static IReadOnlyList<(int Start, int Length)>? Keys(string text)
    {
        try
        {
            DetectorInTests.Value?.Invoke(text);
            return JournalSecrets.Armoured(text);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    /// <summary>
    /// A name of GitHub's as it stands in a sentence that may be shown as Markdown: one line, with nothing unseen,
    /// cut to <see cref="MaxName"/>, inside a code span whose run of backticks is longer than any in the name, so
    /// that nothing in it is an image, a link, a mention, emphasis or HTML to whatever renders the sentence, and
    /// nothing in it can end the span. A name is a name: it is never part of what LlamaTree says, and nothing is
    /// taken from one. One with the shape of a credential in it, or that could not be asked about, is not shown at
    /// all (<see cref="LeftOut"/>). For a page that takes HTML, the whole sentence goes through <see cref="Html"/>.
    /// </summary>
    public static string Name(string? name)
    {
        // The reader's own way for a name first (neither joiner kept), then everything else that isn't seen.
        var text = Fold(GitHubJson.ShownName(name, int.MaxValue / 2)).Replace('\n', ' ').Trim();
        if (text.Length == 0) return "(no name)";
        if (Shape(text.Length > MaxLooked ? text[..MaxLooked] : text) != false) return LeftOut;
        if (text.Length > MaxName) text = text[..(char.IsHighSurrogate(text[MaxName - 2]) ? MaxName - 2 : MaxName - 1)] + "…";
        var (longest, run) = (0, 0);
        foreach (var c in text) longest = Math.Max(longest, run = c == '`' ? run + 1 : 0);
        var fence = new string('`', longest + 1);
        // A span's content that begins or ends with a backtick is set off by a blank, which a renderer takes away again.
        var pad = text[0] == '`' || text[^1] == '`' ? " " : "";
        return fence + pad + text + pad + fence;
    }

    /// <summary>
    /// Names of GitHub's as one list in a sentence: each through <see cref="Name"/>, in one order, at most
    /// <paramref name="most"/> of them and no more than fit whole in <paramref name="room"/> characters; the others
    /// are counted ("and 3 more"). No name is ever half there.
    /// </summary>
    public static string Names(IEnumerable<string?> names, int most, int room)
    {
        var all = names.Select(n => n ?? "").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        string More(int n) => n.ToString(CultureInfo.InvariantCulture) + " more";
        var shown = new List<string>();
        var length = 0;
        foreach (var name in all.Take(most).Select(Name))
        {
            // Room for this one, for what joins it to the last, and for saying how many are left out after it.
            var left = all.Count - shown.Count - 1;
            if (length + name.Length + (shown.Count > 0 ? 2 : 0) + (left > 0 ? 5 + More(left).Length : 0) > room) break;
            shown.Add(name);
            length += name.Length + (shown.Count > 1 ? 2 : 0);
        }
        var rest = all.Count - shown.Count;
        return shown.Count == 0 ? More(rest).Replace(" more", all.Count == 1 ? " name" : " names", StringComparison.Ordinal) : rest > 0 ? $"{string.Join(", ", shown)} and {More(rest)}" : string.Join(", ", shown);
    }

    /// <summary>
    /// A sentence of LlamaTree's cut to <paramref name="max"/> characters, the mark that it was cut among them. The
    /// one cut for every sentence that may have a name in it: it never falls inside a name's code span (a span that
    /// does not fit whole is left out whole, so nothing of a name is ever outside a span), nor inside a character.
    /// </summary>
    public static string Cut(string? text, int max)
    {
        if (text == null) return "";
        if (text.Length <= max) return text;
        if (max <= 1) return max == 1 ? "…" : "";
        var end = max - 1;
        for (var i = 0; i < end;)
        {
            if (text[i] != '`')
            {
                i++;
                continue;
            }
            var n = 1;
            while (i + n < text.Length && text[i + n] == '`') n++;
            // The span ends at the next run of the very same length, as whatever renders it finds it.
            var (j, close) = (i + n, -1);
            while (j < text.Length && close < 0)
            {
                if (text[j] != '`')
                {
                    j++;
                    continue;
                }
                var m = 1;
                while (j + m < text.Length && text[j + m] == '`') m++;
                if (m == n) close = j;
                else j += m;
            }
            if (close < 0 || close + n > end)
            {
                end = i;
                break;
            }
            i = close + n;
        }
        if (end > 0 && char.IsHighSurrogate(text[end - 1])) end--;
        return text[..end].TrimEnd(' ', ',') + "…";
    }

    /// <summary>A sentence of LlamaTree's (with whatever names are in it) for a page that takes HTML: every character that means something to HTML written as its entity.</summary>
    public static string Html(string? text) => WebUtility.HtmlEncode(text ?? "");

    /// <summary>
    /// Whether the whole of <paramref name="text"/>, as far as it is looked through (<see cref="Bounded"/>), has the
    /// shape of a credential anywhere in it: asked of all of that, whatever part is carried or shown, a line at a
    /// time (<see cref="Shape"/>), and of every key in its armour. Null where it is not known and nothing was found:
    /// <paramref name="cut"/> says the text is less than the whole, it is longer than is looked through, or the
    /// detector failed.
    /// </summary>
    public static bool? Credential(string? text, bool cut)
    {
        var (folded, less) = Bounded(text);
        var keys = Keys(folded);
        if (keys is { Count: > 0 }) return true;
        var unknown = keys == null || cut || less;
        foreach (var line in folded.Split('\n'))
        {
            var shape = Shape(line);
            if (shape == true) return true;
            unknown |= shape == null;
        }
        return unknown ? null : false;
    }
}
