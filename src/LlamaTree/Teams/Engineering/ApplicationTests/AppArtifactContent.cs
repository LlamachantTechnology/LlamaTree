using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// What bytes handed over as an artifact are, by looking at them: never by what they are called. Nothing here opens,
/// unpacks, decodes or runs anything: a picture is read as far as its chunks' lengths, names and check values, and
/// no further.
/// </summary>
/// <remarks>
/// What is refused whatever kind it is said to be (<see cref="Active"/>): an archive (zip and what is built on it,
/// gzip, bzip2, xz, 7z, rar, tar), a program (a Windows one, ELF, Mach-O, a Java class), a PDF, and what begins as a
/// script or as markup a browser would lay out or run (HTML, SVG, XML). They are known by how they begin, as a
/// system or a browser knows them; a text that only mentions a tag further on is a text.
/// <para>What a picture has to be (<see cref="NotPng"/>): a PNG from its first byte to its last. Its header comes
/// first and says a size within <see cref="MaxPngSide"/> each way and <see cref="MaxPngPixels"/> in all; every
/// chunk is one of the few a picture of a window needs (<see cref="PngChunks"/>), whole, with the check value its
/// bytes come to; the picture's data is there; and the end chunk is the last thing in the file. A chunk that holds
/// text (a title, a comment, a time, a profile, anything of the camera's) is refused: it can't be looked through
/// here, and a picture needs none. The picture's own data is not unpacked: that it is a picture a viewer can draw
/// is not promised, and what it shows can't be looked at here at all.</para>
/// </remarks>
internal static class AppArtifactSniff
{
    /// <summary>The most a picture may measure each way, and the most points it may have in all.</summary>
    public const int MaxPngSide = 16384;
    public const long MaxPngPixels = 64L * 1024 * 1024;

    /// <summary>The chunks a picture may have. Anything else (text, a time, a profile, an animation, a chunk nobody knows) is refused.</summary>
    public static readonly IReadOnlyList<string> PngChunks = ["IHDR", "PLTE", "IDAT", "IEND", "tRNS", "gAMA", "cHRM", "sRGB", "pHYs", "sBIT", "bKGD"];

    private static readonly byte[] PngHead = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>How markup and scripts begin, in small letters, once a mark of the encoding and blanks before them are passed over.</summary>
    private static readonly string[] Begins =
    [
        "<!doctype", "<html", "<head", "<body", "<script", "<svg", "<?xml", "<?php", "<%", "<!--", "<iframe", "<object", "<embed", "<img", "<a ", "<a\t", "<meta", "<link", "<style", "<form", "<math", "<div", "<span", "<p>", "<h1", "<table", "<title", "<base", "<frameset", "<applet", "<x:", "<xsl:", "#!",
    ];

    /// <summary>
    /// What <paramref name="bytes"/> are that nothing kept here may be, in words ("a zip archive"); null when they
    /// begin as none of those. Asked of everything, whatever kind it is said to be.
    /// </summary>
    public static string? Active(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 4 && bytes[0] == 'P' && bytes[1] == 'K' && (bytes[2], bytes[3]) is (3, 4) or (5, 6) or (7, 8)) return "a zip archive, or something packed as one";
        if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B) return "a gzip archive";
        if (bytes.StartsWith("BZh"u8) || bytes.StartsWith("Rar!"u8) || bytes.StartsWith((ReadOnlySpan<byte>)[0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C]) || bytes.StartsWith((ReadOnlySpan<byte>)[0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00])) return "an archive";
        if (bytes.Length >= 262 && bytes.Slice(257, 5).SequenceEqual("ustar"u8)) return "a tar archive";
        if (bytes.StartsWith("%PDF-"u8)) return "a PDF";
        // A program of Windows begins "MZ" and goes on in bytes no text has; two letters alone are the beginning of a word.
        if (bytes.Length >= 2 && bytes[0] == 'M' && bytes[1] == 'Z' && bytes[..Math.Min(bytes.Length, 64)].ContainsAnyInRange((byte)0, (byte)8)) return "a program (Windows)";
        if (bytes.Length >= 4)
        {
            var magic = BinaryPrimitives.ReadUInt32BigEndian(bytes);
            if (magic == 0x7F454C46) return "a program (ELF)";
            if (magic is 0xFEEDFACE or 0xFEEDFACF or 0xCEFAEDFE or 0xCFFAEDFE or 0xCAFEBABE or 0xBEBAFECA) return "a program (Mach-O, or a Java class)";
        }
        // As a text begins: after a mark of its encoding, and blanks.
        var at = bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;
        while (at < bytes.Length && bytes[at] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') at++;
        var head = bytes.Slice(at, Math.Min(16, bytes.Length - at));
        Span<char> small = stackalloc char[head.Length];
        for (var i = 0; i < head.Length; i++) small[i] = head[i] < 0x80 ? char.ToLowerInvariant((char)head[i]) : '\uFFFD';
        foreach (var begin in Begins)
            if (small.StartsWith(begin, StringComparison.Ordinal)) return begin == "#!" ? "a script" : "markup a browser would lay out or run (HTML, SVG or XML)";
        return null;
    }

    private static readonly uint[] Crc = Table();

    private static uint[] Table()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Check(ReadOnlySpan<byte> bytes)
    {
        var c = 0xFFFFFFFF;
        foreach (var b in bytes) c = Crc[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }

    /// <summary>Why <paramref name="bytes"/> are no picture that is kept, in words; null when they are a PNG as the remarks of this class say one has to be.</summary>
    public static string? NotPng(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(PngHead)) return "It does not begin as a PNG does.";
        var (at, first, data, ended) = (PngHead.Length, true, false, false);
        while (at < bytes.Length)
        {
            if (ended) return "Something follows the picture's end: a PNG ends with its end chunk, and nothing is kept behind one.";
            if (bytes.Length - at < 12) return "It is cut short: a chunk of it is not whole.";
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes[at..]);
            if (length > (uint)(bytes.Length - at - 12)) return "It is cut short, or a chunk says a length it does not have.";
            var named = bytes.Slice(at + 4, 4);
            var name = Encoding.ASCII.GetString(named);
            if (!PngChunks.Contains(name)) return "It holds a chunk a picture of a window does not need (text, a time, a profile, an animation, or one nobody knows): such a chunk can't be looked through, and is not kept.";
            var body = bytes.Slice(at + 8, (int)length);
            if (Check(bytes.Slice(at + 4, 4 + (int)length)) != BinaryPrimitives.ReadUInt32BigEndian(bytes[(at + 8 + (int)length)..])) return "A chunk of it does not come to its check value: it was changed, or is no PNG.";
            if (first != (name == "IHDR")) return "Its header is not the first thing in it, or it has two.";
            if (name == "IHDR")
            {
                if (length != 13) return "Its header is not a PNG's.";
                var (width, height) = (BinaryPrimitives.ReadUInt32BigEndian(body), BinaryPrimitives.ReadUInt32BigEndian(body[4..]));
                if (width == 0 || height == 0 || width > MaxPngSide || height > MaxPngSide || (long)width * height > MaxPngPixels)
                    return string.Create(CultureInfo.InvariantCulture, $"Its header says a size no picture of a window has: at most {MaxPngSide} each way and {MaxPngPixels} points in all are kept.");
                var (depth, colour) = (body[8], body[9]);
                var known = colour switch { 0 => depth is 1 or 2 or 4 or 8 or 16, 3 => depth is 1 or 2 or 4 or 8, 2 or 4 or 6 => depth is 8 or 16, _ => false };
                if (!known || body[10] != 0 || body[11] != 0 || body[12] > 1) return "Its header says a kind of picture a PNG has none of.";
            }
            if (name == "IDAT") data = true;
            if (name == "IEND")
            {
                if (length != 0) return "Its end chunk holds something.";
                ended = true;
            }
            first = false;
            at += 12 + (int)length;
        }
        return !ended ? "It has no end: it is cut short." : !data ? "It holds no picture." : null;
    }

    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Why <paramref name="bytes"/> are no text that is kept, in words, with the text where they are one
    /// (<paramref name="text"/>): UTF-8 from the first byte to the last, with no NUL in it. A mark of the encoding
    /// before it is passed over, and is no part of the text.
    /// </summary>
    public static string? NotText(ReadOnlySpan<byte> bytes, out string text)
    {
        text = "";
        if (bytes.Contains((byte)0)) return "It holds a NUL: it is no text.";
        try { text = Strict.GetString(bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? bytes[3..] : bytes); }
        catch (ArgumentException) { return "It is not UTF-8 from its first byte to its last: it is no text, or it was cut inside a character."; }
        return null;
    }

    /// <summary>The one JSON object <paramref name="text"/> is; null when it is anything else (no JSON, a list, a value, two values, nested deeper than a record is).</summary>
    public static JsonObject? Object(string text)
    {
        try { return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = 64 }) as JsonObject; }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException) { return null; }
    }
}

/// <summary>
/// The pass a text goes through before it is kept, shown or put in a record: what has the shape of a credential,
/// what stands under a name that says a secret, what a request is authorized by, a cookie, and where an account's
/// own folder is, are taken out, each place marked (<see cref="Mark"/>).
/// </summary>
/// <remarks>
/// <para>It works by rule, a line at a time, and no line longer than the detector is asked about
/// (<see cref="MaxPiece"/>; a longer one is taken in pieces). In order:</para>
/// <list type="number">
/// <item>the values the scenario itself sends or expects under a name that says a secret (<see cref="Secrets"/>),
/// wherever they stand again;</item>
/// <item>a line that is one JSON value, as the scenario store shows one (<see cref="AppSecrets.View"/>): every
/// text under a name that says a secret is masked, and the line is written again in the canonical form;</item>
/// <item>what follows "Authorization", "Proxy-Authorization", "Cookie" or "Set-Cookie" to the end of the line, and
/// what follows "Bearer" or "Basic";</item>
/// <item>the value given to a name that says a secret (<see cref="AppSecrets.Named"/>): "name=value",
/// "name: value", "\"name\": \"value\"", and a parameter of an address;</item>
/// <item>the sign-in part of an address;</item>
/// <item>this computer's folders and names (<see cref="RecordRedaction.Machine"/>), and the name of whose folder a
/// path is in on any computer ("C:\Users\NAME", "/home/NAME", "/Users/NAME");</item>
/// <item>a word of twenty characters or more that reads as a token and not as a name (letters and digits change
/// places three times or more, or it has eight digits or more), unless it is a digest in hexadecimal;</item>
/// <item>and then the detectors are asked about what is left (<see cref="JournalSecrets.IsIssued"/>,
/// <see cref="JournalSecrets.Kind"/>, <see cref="AppSecrets.Known"/>): a line they still take for a credential,
/// and one they could not look through in their time or failed on, is left out whole and says so
/// (<see cref="LeftOut"/>). Detector trouble is never "clean".</item>
/// </list>
/// <para>What this does not see, said plainly: a secret under a name that says nothing, in a sentence, or of a
/// shape nobody listed; a person's name that is not part of a path; and anything in a picture. It is a pass that
/// lowers what a kept text gives away, and no proof that a text is free of secrets: a text that went through it is
/// still read before it is given to someone else.</para>
/// <para>A text that went through it comes out the same when it goes through again.</para>
/// </remarks>
internal static partial class AppArtifactText
{
    /// <summary>What stands where something was taken out.</summary>
    public const string Mark = RecordRedaction.Mark;

    /// <summary>What stands where a line was that the detectors still took for a credential, or could not look through.</summary>
    public const string LeftOut = "(a line left out: it has the shape of a credential, or could not be looked through)";

    /// <summary>The most of one line the detectors are asked about at once: what they are bounded to everywhere (<see cref="PullRequests.PrShown.MaxLooked"/>).</summary>
    public const int MaxPiece = PullRequests.PrShown.MaxLooked;

    /// <summary>The longest a title, an address, a file's name or a sample's name is kept with an artifact.</summary>
    public const int MaxLabel = 200;

    /// <summary>The shortest value of the scenario's own that is looked for again: shorter ones stand inside ordinary words.</summary>
    public const int ShortestSecret = 4;

    /// <summary>In tests only: what is asked in place of the detectors, so that one that fails can be arranged.</summary>
    internal static readonly AsyncLocal<Func<string, bool>?> DetectorInTests = new();

    private const RegexOptions Linear = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static readonly Regex Header = new(@"(?i)(?:proxy-authorization|authorization|set-cookie|cookie)""?\s*[:=]\s*", Linear);
    private static readonly Regex Scheme = new(@"\b(?:[Bb]earer|BEARER|[Bb]asic|BASIC)\s+[A-Za-z0-9._~+/=\-]{8,}", Linear);
    private static readonly Regex SignIn = new(@"(?<scheme>[A-Za-z][A-Za-z0-9+.\-]*://)[^/\s@""'<>]+@", Linear);
    private static readonly Regex Home = new(@"(?<root>[A-Za-z]:[\\/]+(?:[Uu]sers|Documents and Settings)[\\/]+|/(?:home|Users)/)(?<name>[^\\/\s""'<>|:*?]+)", Linear);
    private static readonly Regex Word = new(@"[A-Za-z0-9_\-+=~]{20,}", Linear);
    /// <summary>A mask as the scenario store writes one (<see cref="AppSecrets.View.Mask"/>): it says how long a text was, and is no text of anyone's.</summary>
    private static readonly Regex AMask = new(@"\(not shown #[0-9]+, (?:empty|1 character|[0-9]+ characters)(?:, has blanks)?\)", Linear);
    private const string MaskBegins = "(not shown";

    /// <summary>What stands, as one line, where a block between "-----BEGIN" and "-----END" was. (A shape: nothing writes it yet.)</summary>
    public const string LeftOutBlock = "(a block left out: a key or a certificate, from its first line to its last)";

    /// <summary>How many lines after "-----BEGIN" are left out where no "-----END" comes. (A shape.)</summary>
    public const int MaxBlockLines = 400;

    /// <summary>A kept text with what would act where it is printed written out. (A shape: the text as it is.)</summary>
    public static string Neutral(string text) => text;

    /// <summary>A text as it is after the pass, with how many places were marked in it and how many lines were left out whole.</summary>
    internal sealed record Passed(string Text, int Places, int LinesLeftOut);

    /// <summary>
    /// The values the scenario itself sends or expects under a name that says a secret, <see cref="ShortestSecret"/>
    /// characters or longer: what the pass looks for again wherever it stands. Longest first.
    /// </summary>
    public static IReadOnlyList<string> Secrets(AppSpec? spec)
    {
        if (spec == null) return [];
        try
        {
            return [.. AppActions.Texts(spec).Where(t => t.Name != null && t.Text.Length >= ShortestSecret && AppSecrets.Named(t.Name)).Select(t => t.Text).Distinct(StringComparer.Ordinal)
                .OrderByDescending(t => t.Length).ThenBy(t => t, StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException or JsonException) { return []; }
    }

    /// <summary>
    /// <paramref name="text"/> after the pass (see the class). Lines stay lines: each ends with a line feed as it
    /// did, and a carriage return before one is dropped.
    /// </summary>
    /// <param name="secrets">The scenario's own secret values (<see cref="Secrets"/>), where a scenario is at hand.</param>
    /// <param name="machine">What of this computer is taken out; null for this computer's, as the process sees them.</param>
    public static Passed Redact(string? text, IReadOnlyCollection<string>? secrets = null, MachineDetails? machine = null)
    {
        if (string.IsNullOrEmpty(text)) return new Passed("", 0, 0);
        machine ??= MachineDetails.Here();
        var known = (secrets ?? []).Where(s => s is { Length: >= ShortestSecret }).Distinct(StringComparer.Ordinal).OrderByDescending(s => s.Length).ThenBy(s => s, StringComparer.Ordinal).ToList();
        var (shown, places, left) = (new StringBuilder(text.Length), 0, 0);
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) shown.Append('\n');
            var line = lines[i].EndsWith('\r') ? lines[i][..^1] : lines[i];
            foreach (var piece in Pieces(line))
            {
                var (one, marked, out_) = One(piece, known, machine);
                shown.Append(one);
                places += marked;
                if (out_) left++;
            }
        }
        return new Passed(shown.ToString(), places, left);
    }

    /// <summary>A line in pieces no longer than the detectors are asked about: cut at a blank where there is one in the last part of a piece, and never between the two halves of one character.</summary>
    private static IEnumerable<string> Pieces(string line)
    {
        for (var at = 0; at < line.Length;)
        {
            var end = Math.Min(line.Length, at + MaxPiece);
            if (end < line.Length)
            {
                var blank = line.LastIndexOf(' ', end - 1, Math.Min(end - at, 256));
                if (blank > at) end = blank + 1;
                else if (char.IsHighSurrogate(line[end - 1])) end--;
            }
            yield return line[at..end];
            at = end;
        }
        if (line.Length == 0) yield return "";
    }

    private static (string Text, int Places, bool LeftOut) One(string piece, List<string> known, MachineDetails machine)
    {
        if (piece.Length == 0) return (piece, 0, false);
        var places = 0;
        string Marked(string of, Regex pattern, MatchEvaluator with) => pattern.Replace(of, m => { var to = with(m); if (to != m.Value) places++; return to; });
        try
        {
            var text = piece;
            foreach (var secret in known)
                if (text.Contains(secret, StringComparison.Ordinal)) { text = text.Replace(secret, Mark, StringComparison.Ordinal); places++; }
            // A line that is one JSON value is shown as the scenario store shows one: by the names in it.
            // (One that holds a mask already has been shown so, here or by a judgment: it is not masked a second time, and the rules below look at it as a text.)
            if (!text.Contains(MaskBegins, StringComparison.Ordinal) && text.AsSpan().TrimStart() is { Length: > 1 } trimmed && trimmed[0] is '{' or '[' && Json(text) is { } json && json != text) { text = json; places++; }
            // What a request is authorized by, and a cookie: to the end of the line, since that is how far a header's value goes.
            if (Header.Match(text) is { Success: true } header && text.AsSpan(header.Index + header.Length).Trim().ToString() is { Length: > 0 } value && value.Trim('"', ',', '}') != Mark)
            {
                // Inside a JSON text the value ends where its quotes do; anywhere else it goes to the end of the line.
                var from = header.Index + header.Length;
                var close = text[from] == '"' ? text.IndexOf('"', from + 1) : -1;
                text = close > from ? string.Concat(text.AsSpan(0, from), "\"", Mark, text.AsSpan(close)) : string.Concat(text.AsSpan(0, from), Mark);
                places++;
            }
            text = Marked(text, Scheme, m => string.Concat(m.Value.AsSpan(0, m.Value.IndexOfAny([' ', '\t'])), " ", Mark));
            text = Pairs(text, ref places);
            text = Marked(text, SignIn, m => m.Groups["scheme"].Value + Mark + "@");
            var count = new RecordRedaction.Count();
            text = RecordRedaction.Machine(text, machine, count);
            places += count.Machine;
            text = Marked(text, Home, m => m.Groups["root"].Value + "<user>");
            text = Marked(text, Word, m => Token(m.Value) ? Mark : m.Value);
            // What is left is asked of the detectors, with each mark read as the plain word it stands for: a mark is no credential.
            return Sensitive(AMask.Replace(text.Replace(Mark, "x", StringComparison.Ordinal), "x")) ? (LeftOut, places + 1, true) : (text, places, false);
        }
        // Anything that went wrong on the way: nothing of the line is kept.
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException)) { return (LeftOut, places + 1, true); }
    }

    /// <summary>
    /// <paramref name="text"/> with the value given to each name that says a secret replaced: at every "=" and ":" the name
    /// that stands right before it (in quotes or not) and the value right after it (in quotes to where they close, or
    /// as far as the next blank, "&amp;", ";", "," or quote) are looked at for themselves, so that a name inside an
    /// address is found whatever stands before it. A value that is a mark or a mask already stays as it is.
    /// </summary>
    private static string Pairs(string text, ref int places)
    {
        static bool Name(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-';
        StringBuilder? shown = null;
        var copied = 0;
        for (var i = 1; i < text.Length - 1; i++)
        {
            if (text[i] is not ('=' or ':') || i < copied) continue;
            var end = i;
            while (end > copied && text[end - 1] is ' ' or '\t') end--;
            if (end > copied && text[end - 1] is '"' or '\'') end--;
            var begin = end;
            while (begin > copied && end - begin < 100 && Name(text[begin - 1])) begin--;
            if (begin == end) continue;
            var at = i + 1;
            while (at < text.Length && text[at] is ' ' or '\t') at++;
            if (at >= text.Length) break;
            int from, to, after;
            if (text[at] is '"' or '\'')
            {
                var close = text.IndexOf(text[at], at + 1);
                (from, to, after) = (at + 1, close < 0 ? text.Length : close, close < 0 ? text.Length : close + 1);
            }
            else if (AMask.Match(text, at) is { Success: true } mask && mask.Index == at) continue;
            else
            {
                (from, to) = (at, at);
                while (to < text.Length && !(char.IsWhiteSpace(text[to]) || text[to] is '&' or ';' or ',' or '"' or '\'')) to++;
                after = to;
            }
            var value = text.AsSpan(from, to - from);
            if (value.Length == 0 || value.SequenceEqual(Mark) || AMask.Match(text, from, to - from) is { Success: true } whole && whole.Length == to - from) continue;
            if (!AppSecrets.Named(text[begin..end])) continue;
            (shown ??= new StringBuilder(text.Length)).Append(text, copied, from - copied).Append(Mark);
            (copied, i) = (to, after - 1);
            places++;
        }
        return shown == null ? text : shown.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>A line that is one JSON value, as the scenario store shows it; null when it is none.</summary>
    private static string? Json(string line)
    {
        try { if (JsonNode.Parse(line) is not (JsonObject or JsonArray)) return null; }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException) { return null; }
        return new AppSecrets.View().Shown(line);
    }

    /// <summary>Whether a long word reads as a token: not a digest in hexadecimal, and letters and digits change places three times or more, or it has eight digits or more.</summary>
    private static bool Token(string word)
    {
        // (Also one written in groups with "-" between, as an id is.)
        if (word.AsSpan().IndexOfAnyExcept("0123456789abcdef-") < 0 || word.AsSpan().IndexOfAnyExcept("0123456789ABCDEF-") < 0) return false;
        var (digits, letters, changes, was) = (0, 0, 0, (bool?)null);
        foreach (var c in word)
        {
            if (!char.IsAsciiLetterOrDigit(c)) continue;
            var digit = char.IsAsciiDigit(c);
            if (digit) digits++; else letters++;
            if (was is { } before && before != digit) changes++;
            was = digit;
        }
        return digits > 0 && letters > 0 && (changes >= 3 || digits >= 8);
    }

    /// <summary>Whether what is left of a line still has the shape of a credential. A detector that fails, or does not end in its time, says yes.</summary>
    private static bool Sensitive(string text)
    {
        try
        {
            if (DetectorInTests.Value is { } arranged) return arranged(text);
            return JournalSecrets.IsIssued(text) || JournalSecrets.Kind(text) != null || AppSecrets.Known(text) != null;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException)) { return true; }
    }

    /// <summary>
    /// A title, an address, a file's name or a sample's name that travels with an artifact or stands in a record, as
    /// it is kept and shown: on one line, through the pass, with nothing in it left to act (a control character, one
    /// that is not seen or turns the direction of reading is written out as its number: <see cref="AppText.Shown"/>),
    /// and <paramref name="max"/> characters at most. Null stays null. It is display text and nothing else: nothing is
    /// opened, fetched or found by it.
    /// </summary>
    public static string? Label(string? text, int max = MaxLabel, IReadOnlyCollection<string>? secrets = null, MachineDetails? machine = null)
    {
        if (text == null) return null;
        // No more is looked through than the detectors are asked about; what is beyond is not kept.
        if (text.Length > MaxPiece) text = text[..(char.IsHighSurrogate(text[MaxPiece - 1]) ? MaxPiece - 1 : MaxPiece)];
        var shown = Redact(text.Replace('\n', ' ').Replace('\r', ' '), secrets, machine).Text;
        // Only where something in it would act: a text with nothing of the kind is shown as it is, so that showing it twice shows the same.
        if (Acts(shown)) shown = AppText.Shown(shown, int.MaxValue);
        if (shown.Length <= max) return shown;
        var cut = Math.Max(0, max - 1);
        if (cut > 0 && char.IsHighSurrogate(shown[cut - 1])) cut--;
        return shown[..cut] + "…";
    }

    /// <summary>Whether <paramref name="text"/> holds a character that is not shown as itself: a control character, one that is not seen or is blank where a letter stands, or half of a pair standing alone.</summary>
    private static bool Acts(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsSurrogatePair(text, i))
            {
                if (AppText.Unseen(char.ConvertToUtf32(c, text[i + 1]))) return true;
                i++;
            }
            else if (c < ' ' || c == 0x7f || char.IsSurrogate(c) || AppText.Unseen(c) || AppText.Blank(c)) return true;
        }
        return false;
    }

    /// <summary><paramref name="node"/> with every text in it, the names of its members among them, through the pass: what a record kept as JSON is before it is kept.</summary>
    public static JsonNode? Redact(JsonNode? node, IReadOnlyCollection<string>? secrets, MachineDetails? machine, ref int places)
    {
        switch (node)
        {
            case JsonObject o:
                var shown = new JsonObject();
                foreach (var (name, value) in o)
                {
                    var named = Redact(name, secrets, machine);
                    places += named.Places;
                    var key = named.Text;
                    for (var n = 2; shown.ContainsKey(key); n++) key = named.Text + "#" + n.ToString(CultureInfo.InvariantCulture);
                    shown[key] = Redact(value, secrets, machine, ref places);
                }
                return shown;
            case JsonArray a:
                var items = new JsonArray();
                foreach (var item in a) items.Add(Redact(item, secrets, machine, ref places));
                return items;
            case JsonValue v when v.GetValueKind() == JsonValueKind.String:
                var passed = Redact(v.GetValue<string>(), secrets, machine);
                places += passed.Places;
                return JsonValue.Create(passed.Text);
            default:
                return node?.DeepClone();
        }
    }
}
