using System.Globalization;
using System.Net;
using System.Text;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// How a short piece of someone else's text (the name of a check, a workflow or a rule, chosen by whoever has it
/// on GitHub) is put into a sentence of LlamaTree's, and what is asked of a whole text someone else wrote before
/// any of it is carried. One place, used by everything that shows such text beside <see cref="PrQuoted"/>.
/// </summary>
internal static class PrShown
{
    /// <summary>The most of a name that is shown.</summary>
    public const int MaxName = 80;
    /// <summary>The most of one text that is looked through for a credential's shape. What is longer is taken to be cut there: what is beyond was not looked at, and that is said.</summary>
    public const int MaxLooked = 8192;

    /// <summary>For tests alone: what is asked in place of the journal's detector whether a text has a credential's shape, in the flow of control that set it. It may throw.</summary>
    internal static readonly AsyncLocal<Func<string, bool>?> DetectorInTests = new();

    /// <summary>A sentence of LlamaTree's cut to <paramref name="max"/> characters. The one cut for every sentence that may have a name in it.</summary>
    public static string Cut(string? text, int max) => text == null ? "" : text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 2]) ? max - 2 : max - 1)] + "…";

    private static bool Unseen(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        // Letters and marks that draw nothing: the fillers, the joiner of graphemes, the selectors of a variant.
        || rune.Value is 0x034F or 0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0xFFFD or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF);

    /// <summary>
    /// <paramref name="text"/> with what isn't seen folded away: every control character but the end of a line, the
    /// joiners and non-joiners, the marks of direction, a byte order mark, the fillers and the selectors are left
    /// out, and every other kind of blank is a space. What is left is what a person would see, so that what is
    /// looked for in it (a credential's shape, a run of backticks) can't be hidden by a character nobody sees.
    /// </summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var folded = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\n') folded.Append('\n');
            else if (Unseen(rune)) continue;
            else if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.SpaceSeparator || rune.Value == '\t') folded.Append(' ');
            else folded.Append(rune.ToString());
        }
        return folded.ToString();
    }

    private static string Short(string? name)
    {
        // The reader's own way for a name first (neither joiner kept), then everything else that isn't seen.
        var text = Fold(GitHubJson.ShownName(name, int.MaxValue / 2)).Replace('\n', ' ').Trim();
        if (text.Length > MaxName) text = text[..(char.IsHighSurrogate(text[MaxName - 2]) ? MaxName - 2 : MaxName - 1)] + "…";
        return text;
    }

    /// <summary>
    /// A name of GitHub's as it stands in a sentence that may be shown as Markdown: one line, with nothing unseen,
    /// cut to <see cref="MaxName"/>, inside a code span whose run of backticks is longer than any in the name, so
    /// that nothing in it is an image, a link, a mention, emphasis or HTML to whatever renders the sentence, and
    /// nothing in it can end the span. A name is a name: it is never part of what LlamaTree says, and nothing is
    /// taken from one. For a page that takes HTML, the whole sentence goes through <see cref="Html"/>.
    /// </summary>
    public static string Name(string? name)
    {
        var text = Short(name);
        if (text.Length == 0) return "(no name)";
        var (longest, run) = (0, 0);
        foreach (var c in text) longest = Math.Max(longest, run = c == '`' ? run + 1 : 0);
        var fence = new string('`', longest + 1);
        // A span's content that begins or ends with a backtick is set off by a blank, which a renderer takes away again.
        var pad = text[0] == '`' || text[^1] == '`' ? " " : "";
        return fence + pad + text + pad + fence;
    }

    /// <summary>A sentence of LlamaTree's (with whatever names are in it) for a page that takes HTML: every character that means something to HTML written as its entity.</summary>
    public static string Html(string? text) => WebUtility.HtmlEncode(text ?? "");

    /// <summary>
    /// Whether the whole of <paramref name="text"/>, as far as it was read, has the shape of a credential anywhere in
    /// it: asked of all of it, whatever part is carried or shown, a line at a time with what isn't seen folded away,
    /// and of every key in its armour. Null where <paramref name="cut"/> says the text is less than the whole and
    /// nothing was found in what there is: then it is not known.
    /// </summary>
    public static bool? Credential(string? text, bool cut)
    {
        var folded = Fold(text?.ReplaceLineEndings("\n"));
        if (JournalSecrets.Armoured(folded).Count > 0 || folded.Split('\n').Any(line => JournalSecrets.Kind(line, words: true) != null)) return true;
        return cut ? null : false;
    }
}
