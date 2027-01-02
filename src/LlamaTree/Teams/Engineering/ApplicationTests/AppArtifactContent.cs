using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// What bytes handed over as an artifact are, by looking at them: never by what they are called. Nothing here opens
/// or runs anything. A picture is read chunk by chunk, and its data is unpacked only to be counted: a few thousand
/// bytes at a time, never held whole, and never drawn.
/// </summary>
/// <remarks>
/// What is refused whatever kind it is said to be (<see cref="Active"/>): an archive (zip and what is built on it,
/// gzip, bzip2, xz, 7z, rar, tar), a program (a Windows one, ELF, Mach-O, a Java class), a PDF, and what begins as a
/// script or as markup a browser would lay out or run (HTML, SVG, XML). They are known by how they begin, as a
/// system or a browser knows them; a text that only mentions a tag further on is a text.
/// <para>What a picture has to be (<see cref="NotPng"/>): a PNG from its first byte to its last. Its header comes
/// first and says a size within <see cref="MaxPngSide"/> each way and <see cref="MaxPngPixels"/> in all; every
/// chunk is one of the few a picture of a window needs (<see cref="PngChunks"/>), whole, with the check value its
/// bytes come to, of the length the format gives that chunk (<see cref="NotPng"/> says each), once, and in the
/// place the format gives it; the picture's data is there, unpacks to exactly as many bytes as the header's size
/// and kind of picture come to, each row beginning with one of the five filters, with nothing after the end of
/// what was packed; and the end chunk is the last thing in the file. A picture written in passes (interlaced) is
/// not kept: a picture of a window is not written so. A chunk that holds text (a title, a comment, a time, a
/// profile, anything of the camera's) is refused: it can't be looked through here, and a picture needs none. So
/// no chunk of a kept picture holds a text, and none holds more bytes than its few numbers need. What the picture
/// shows (words on the screen among it) can't be looked at here at all, and the bytes of its points are whatever
/// the points are: that is what "taken with masking on" is asked for.</para>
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
        // (Any number of such marks, and every blank and control there is in one byte, the space that does not break, and the spaces, marks and separators of U+2000 to U+200F, U+2028 to U+202F and U+2060.)
        var at = 0;
        while (at < bytes.Length)
        {
            if (bytes[at] <= 0x20 || bytes[at] == 0x7F) at++;
            else if (bytes.Length - at >= 3 && bytes[at] == 0xEF && bytes[at + 1] == 0xBB && bytes[at + 2] == 0xBF) at += 3;
            else if (bytes.Length - at >= 2 && bytes[at] == 0xC2 && bytes[at + 1] is 0xA0 or 0x85) at += 2;
            else if (bytes.Length - at >= 3 && bytes[at] == 0xE2 && (bytes[at + 1] == 0x80 && bytes[at + 2] is >= 0x80 and <= 0x8F or >= 0xA8 and <= 0xAF || bytes[at + 1] == 0x81 && bytes[at + 2] == 0xA0)) at += 3;
            else break;
        }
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

    /// <summary>
    /// Why <paramref name="bytes"/> are no picture that is kept, in words; null when they are a PNG as the remarks of
    /// this class say one has to be. The lengths held to: the header 13; "gAMA" 4; "cHRM" 32; "sRGB" 1; "pHYs" 9;
    /// "sBIT" one byte for each channel of the kind of picture; "bKGD" 1 with a palette, 2 in grey, 6 in colour;
    /// "tRNS" 2 in grey, 6 in colour, with a palette no more than the palette has, and none where the picture has
    /// its own alpha; "PLTE" a multiple of 3, 768 at most and no more than the depth can name, and none in grey.
    /// Each at most once, the palette after what says how colours are meant and before what uses it, and all of
    /// them before the data, which is in one run of chunks.
    /// </summary>
    public static string? NotPng(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(PngHead)) return "It does not begin as a PNG does.";
        var (at, first, ended) = (PngHead.Length, true, false);
        var (width, height, depth, colour, palette) = (0u, 0u, (byte)0, (byte)0, -1);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        using var packed = new MemoryStream();
        while (at < bytes.Length)
        {
            if (ended) return "Something follows the picture's end: a PNG ends with its end chunk, and nothing is kept behind one.";
            if (bytes.Length - at < 12) return "It is cut short: a chunk of it is not whole.";
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes[at..]);
            if (length > (uint)(bytes.Length - at - 12)) return "It is cut short, or a chunk says a length it does not have.";
            var name = Encoding.ASCII.GetString(bytes.Slice(at + 4, 4));
            if (!PngChunks.Contains(name)) return "It holds a chunk a picture of a window does not need (text, a time, a profile, an animation, or one nobody knows): such a chunk can't be looked through, and is not kept.";
            var body = bytes.Slice(at + 8, (int)length);
            if (Check(bytes.Slice(at + 4, 4 + (int)length)) != BinaryPrimitives.ReadUInt32BigEndian(bytes[(at + 8 + (int)length)..])) return "A chunk of it does not come to its check value: it was changed, or is no PNG.";
            if (first != (name == "IHDR")) return "Its header is not the first thing in it, or it has two.";
            if (name != "IDAT" && !seen.Add(name)) return $"It holds the chunk {name} twice: a PNG has it once.";
            if (name is not ("IDAT" or "IEND") && packed.Length > 0) return $"The chunk {name} comes after the picture's data: in a PNG it comes before, and the data is in one run.";
            const string Size = "A chunk of it is not of the length the format gives it: what is more than its few numbers is not kept.";
            switch (name)
            {
                case "IHDR":
                    if (length != 13) return "Its header is not a PNG's.";
                    (width, height) = (BinaryPrimitives.ReadUInt32BigEndian(body), BinaryPrimitives.ReadUInt32BigEndian(body[4..]));
                    if (width == 0 || height == 0 || width > MaxPngSide || height > MaxPngSide || (long)width * height > MaxPngPixels)
                        return string.Create(CultureInfo.InvariantCulture, $"Its header says a size no picture of a window has: at most {MaxPngSide} each way and {MaxPngPixels} points in all are kept.");
                    (depth, colour) = (body[8], body[9]);
                    var known = colour switch { 0 => depth is 1 or 2 or 4 or 8 or 16, 3 => depth is 1 or 2 or 4 or 8, 2 or 4 or 6 => depth is 8 or 16, _ => false };
                    if (!known || body[10] != 0 || body[11] != 0 || body[12] > 1) return "Its header says a kind of picture a PNG has none of.";
                    if (body[12] != 0) return "It is written in passes (interlaced). A picture of a window is not written so, and one that is, is not kept.";
                    break;
                case "gAMA" or "cHRM" or "sRGB" or "sBIT":
                    if (length != name switch { "gAMA" => 4u, "cHRM" => 32u, "sRGB" => 1u, _ => colour switch { 0 => 1u, 4 => 2u, 6 => 4u, _ => 3u } }) return Size;
                    if (seen.Contains("PLTE")) return $"The chunk {name} comes after the palette: in a PNG it comes before.";
                    break;
                case "pHYs":
                    if (length != 9) return Size;
                    break;
                case "PLTE":
                    if (colour is 0 or 4) return "It has a palette, and is a picture in grey: a PNG in grey has none.";
                    if (length == 0 || length % 3 != 0 || length > 768 || colour == 3 && length / 3 > 1u << depth) return Size;
                    if (seen.Contains("tRNS") || seen.Contains("bKGD")) return "Its palette comes after what uses it: in a PNG it comes before.";
                    palette = (int)length / 3;
                    break;
                case "tRNS":
                    if (colour is 4 or 6) return "It says which colour is see-through, and has an alpha of its own: a PNG has one or the other.";
                    if (colour == 3 ? palette < 0 || length == 0 || length > palette : length != (colour == 0 ? 2u : 6u)) return Size;
                    break;
                case "bKGD":
                    if (colour == 3 && palette < 0 || length != colour switch { 3 => 1u, 0 or 4 => 2u, _ => 6u }) return Size;
                    break;
                case "IDAT":
                    if (colour == 3 && palette < 0) return "It is a picture by palette, and has none before its data.";
                    packed.Write(body);
                    break;
                default:
                    if (length != 0) return "Its end chunk holds something.";
                    ended = true;
                    break;
            }
            first = false;
            at += 12 + (int)length;
        }
        if (!ended) return "It has no end: it is cut short.";
        if (packed.Length == 0) return "It holds no picture.";
        var channels = colour switch { 0 or 3 => 1, 4 => 2, 2 => 3, _ => 4 };
        return NotUnpacked(packed.GetBuffer().AsMemory(0, (int)packed.Length), ((long)width * depth * channels + 7) / 8, height);
    }

    /// <summary>What is read of a picture's packed data at a time, and what unpacked data is read into: never more than this is held of what a picture unpacks to.</summary>
    private const int Unpacking = 64 * 1024;

    /// <summary>
    /// Why a picture's data is not what its header says, in words; null when it unpacks (zlib) to exactly
    /// <paramref name="rows"/> rows of one filter byte and <paramref name="row"/> bytes each, every filter one of the
    /// five there are, and nothing follows the end of what was packed. It is unpacked to be counted: a buffer at a
    /// time, which is then let go; it stops one byte past what the header says, so what unpacks without end is not
    /// unpacked without end.
    /// </summary>
    private static string? NotUnpacked(ReadOnlyMemory<byte> packed, long row, long rows)
    {
        const string Not = "Its data is not a picture's: it does not unpack, or not to the rows its header says.";
        try
        {
            // The packed bytes are handed over one at a time, so that where unpacking ends is known to the byte.
            using var from = new OneByOne(packed);
            using var unpack = new System.IO.Compression.ZLibStream(from, System.IO.Compression.CompressionMode.Decompress);
            var buffer = new byte[Unpacking];
            var (expected, total, next) = (rows * (row + 1), 0L, 0L);
            // The check value packed data ends in (Adler-32) is worked out as it is unpacked: data that stops short of its end unpacks all the same, and is told by this.
            var (a, b) = (1u, 0u);
            while (true)
            {
                var read = unpack.Read(buffer, 0, (int)Math.Min(buffer.Length, expected + 1 - total));
                if (read == 0) break;
                // Each row begins with the filter it was written with.
                for (; next < total + read; next += row + 1)
                    if (buffer[next - total] > 4) return Not;
                for (var at = 0; at < read;)
                {
                    // (As many bytes as can be added before either sum passes what 32 bits hold.)
                    for (var until = Math.Min(read, at + 5552); at < until; at++) b += a += buffer[at];
                    (a, b) = (a % 65521, b % 65521);
                }
                total += read;
                if (total > expected) return "Its data unpacks to more than the picture its header says: what is more is not kept.";
            }
            if (total != expected) return Not;
            if (packed.Length < 6 || BinaryPrimitives.ReadUInt32BigEndian(packed.Span[^4..]) != (b << 16 | a)) return "Its data is cut short, or does not come to its check value: it is no whole picture.";
            return from.Left > 0 ? "Something follows the end of its packed data, inside the data: a PNG has nothing there, and it is not kept." : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or InvalidOperationException) { return Not; }
    }

    /// <summary>Bytes read one at a time.</summary>
    private sealed class OneByOne(ReadOnlyMemory<byte> bytes) : Stream
    {
        private int at;

        public int Left => bytes.Length - at;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => bytes.Length;
        public override long Position { get => at; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (buffer.Length == 0 || at >= bytes.Length) return 0;
            buffer[0] = bytes.Span[at++];
            return 1;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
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
/// wherever they stand again, also inside a text that is written as JSON or as markup, at any depth (with
/// backslashes before their characters, and a character spelled by its number or its entity);</item>
/// <item>a line that is one JSON value, as the scenario store shows one (<see cref="AppSecrets.View"/>): every
/// text under a name that says a secret is masked, and the line is written again in the canonical form;</item>
/// <item>what follows "Authorization", "Proxy-Authorization", "Cookie" or "Set-Cookie" to the end of the line;
/// what follows "Bearer" or "Basic" where it is eight characters or more or has a digit in it; and a signed token
/// by its shape ("eyJ…" in two or three parts with a dot between);</item>
/// <item>the value given to a name that says a secret (<see cref="AppSecrets.Named"/>): "name=value",
/// "name: value", "\"name\": \"value\"", a parameter of an address, and the same inside a text that is itself
/// written as JSON, at any depth (the quotes with backslashes before them, or as their number "\u0022", and a
/// letter of the name written as "\u" and four digits); under the
/// word for a password in a few other languages; and under "key", "sas", "sig" or "code" with "=" where the value
/// is eight characters or more with a letter and a digit in it;</item>
/// <item>the word after an option named so ("--password VALUE"), what is written onto "-p" on a line that runs
/// mysql or mariadb, the password in "-u NAME:PASSWORD" and after "/user:NAME";</item>
/// <item>the sign-in part of an address;</item>
/// <item>this computer's folders and names (<see cref="RecordRedaction.Machine"/>), and the name of whose folder a
/// path is in on any computer ("C:\Users\NAME", also of up to three words where the path goes on after it,
/// "/home/NAME", "/Users/NAME", "\\SERVER\Users$\NAME", "~NAME/");</item>
/// <item>a run of exactly forty letters, digits, "/" and "+" in which capitals, small letters and digits change
/// places ten times or more; and a word of twenty characters or more that reads as a token and not as a name
/// (letters and digits change places three times or more, or it has eight digits or more), unless it is a digest
/// in hexadecimal;</item>
/// <item>and then the detectors are asked about what is left (<see cref="JournalSecrets.IsIssued"/>,
/// <see cref="JournalSecrets.Kind"/>, <see cref="AppSecrets.Known"/>): a line they still take for a credential,
/// and one they could not look through in their time or failed on, is left out whole and says so
/// (<see cref="LeftOut"/>). Detector trouble is never "clean".</item>
/// </list>
/// <para>Three things are done across lines and pieces. A block between "-----BEGIN" and "-----END" (a key, a
/// certificate) is left out whole, from its first line to its last, as one line that says so
/// (<see cref="LeftOutBlock"/>). Where a line ends in a name that says a secret and ":" or "=", what stands
/// on the next line, and on the lines indented under it, is taken out. And a line longer than a piece is cut
/// where a blank is, or else before the run of letters and digits the cut would fall in, so that no word is
/// looked at in two halves (a run longer than a piece is still cut).</para>
/// <para>A line with a character written as an HTML entity in it is also looked at with those read as the
/// characters they stand for, once; where something is found that way, the line is kept in that form.</para>
/// <para>What this does not see, said plainly, each with a test that says "not found": a secret under a name that
/// says nothing ("the code is 493817"), in a sentence, or of a shape nobody listed; a name for a secret in a
/// language or a wording that is not listed; a value under "key", "sas", "sig" or "code" that is short or of
/// letters alone; a value written as base64 where it is short, or in an escaping that is not JSON's; a
/// person's name that is not part of a path; a folder of an account in a place nobody listed (or under
/// a name of several words with nothing after it); and anything in a picture. It is a pass that lowers what a
/// kept text gives away, and no proof that a text is free of secrets: a text that went through it is still read
/// before it is given to someone else.</para>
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
    private static readonly Regex Scheme = new(@"\b(?<scheme>[Bb]earer|BEARER|[Bb]asic|BASIC)[ \t]+(?<value>[A-Za-z0-9._~+/=\-]+)", Linear);
    private static readonly Regex Jwt = new(@"eyJ[A-Za-z0-9_\-]{5,}\.[A-Za-z0-9_\-]{2,}(?:\.[A-Za-z0-9_\-]*)?", Linear);
    private static readonly Regex Option = new(@"(?<pre>(?:^|[\s;|&(""'])--?)(?<name>[A-Za-z][A-Za-z0-9_\-]*)(?<gap>[ \t]+)(?<value>""[^""]*""|'[^']*'|[^\s""']+)", Linear);
    private static readonly Regex MySql = new(@"(?i)\b(?:mysql|mysqldump|mysqladmin|mariadb|mariadb-dump)\b", Linear);
    private static readonly Regex MySqlPassword = new(@"(?<pre>\s-p)(?<value>[^\s]+)", Linear);
    private static readonly Regex UserPassword = new(@"(?<pre>(?:^|\s)(?:-u|--user|--proxy-user)[ \t]+[""']?[^\s:""']+:)(?<value>[^\s""']+)", Linear);
    private static readonly Regex NetUse = new(@"(?i)(?<pre>/user:[^\s]+[ \t]+)(?<value>[^\s/*][^\s]*)", Linear);
    private static readonly Regex HomeOfWords = new(@"(?<root>[A-Za-z]:[\\/]+(?:[Uu]sers|Documents and Settings)[\\/]+|/Users/)(?<name>[^\\/\s""'<>|:*?]+(?: [^\\/\s""'<>|:*?]+){1,2})(?<sep>[\\/])", Linear);
    private static readonly Regex Shared = new(@"(?<root>\\\\[^\\/\s]+\\(?:[Uu]sers|[Hh]ome|[Pp]rofiles)\$?\\)(?<name>[^\\/\s""'<>|:*?]+)", Linear);
    private static readonly Regex Tilde = new(@"(?<pre>(?:^|[\s""'=:(\[,;])~)(?<name>[A-Za-z_][A-Za-z0-9_.\-]{0,31})/", Linear);
    private static readonly Regex Slashed = new(@"[A-Za-z0-9/+]{40,}", Linear);
    private static readonly Regex SignIn = new(@"(?<scheme>[A-Za-z][A-Za-z0-9+.\-]*://)[^/\s@""'<>]+@", Linear);
    private static readonly Regex Home = new(@"(?<root>[A-Za-z]:[\\/]+(?:[Uu]sers|Documents and Settings)[\\/]+|/(?:home|Users)/)(?<name>[^\\/\s""'<>|:*?]+)", Linear);
    private static readonly Regex Word = new(@"[A-Za-z0-9_\-+=~]{20,}", Linear);
    /// <summary>A mask as the scenario store writes one (<see cref="AppSecrets.View.Mask"/>): it says how long a text was, and is no text of anyone's.</summary>
    private static readonly Regex AMask = new(@"\(not shown #[0-9]+, (?:empty|1 character|[0-9]+ characters)(?:, has blanks)?\)", Linear);
    private const string MaskBegins = "(not shown";

    /// <summary>What stands, as one line, where a block between "-----BEGIN" and "-----END" was.</summary>
    public const string LeftOutBlock = "(a block left out: a key or a certificate, from its first line to its last)";

    /// <summary>How many lines after "-----BEGIN" are left out where no "-----END" comes.</summary>
    public const int MaxBlockLines = 400;

    /// <summary>The word for a password in a few other languages, in small letters: a value given under one is taken out as under the English word.</summary>
    private static readonly HashSet<string> Foreign = new(StringComparer.Ordinal)
    {
        "パスワード", "暗証番号", "密码", "密碼", "비밀번호", "contraseña", "contrasena", "clave", "passwort", "kennwort", "senha", "пароль", "wachtwoord", "lösenord", "hasło", "heslo", "parola", "motdepasse",
    };

    /// <summary>Names that say a secret only sometimes: a value under one is taken out where it is given with "=", is eight characters or more, and has a letter and a digit in it.</summary>
    private static readonly HashSet<string> Weak = new(StringComparer.OrdinalIgnoreCase) { "key", "sas", "sig", "code" };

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
    /// A known value as it is looked for where it may stand inside a text that is written as JSON, at any depth and
    /// by any writer: any number of backslashes may stand before each of its characters, and a character a writer
    /// spells by its number ("\u0022" for a quote) may be spelled so. Null for a value of letters and digits alone,
    /// which stands the same wherever it stands.
    /// </summary>
    private static Regex? Forms(string secret)
    {
        static bool Plain(char c) => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '!' or '#' or '$' or '%' or '(' or ')' or '*' or ',' or ':' or ';' or '=' or '?' or '@' or '[' or ']' or '^' or '{' or '}' or '|' or '~';
        if (secret.All(Plain)) return null;
        if (SecretForms.TryGetValue(secret, out var made)) return made;
        var pattern = new StringBuilder(secret.Length * 12);
        foreach (var c in secret)
        {
            pattern.Append(@"\\*");
            if (c == '\\') pattern.Append(@"\\");
            else if (Plain(c)) pattern.Append(Regex.Escape(c.ToString()));
            else pattern.Append("(?:").Append(Regex.Escape(c.ToString())).Append("|[uU]").Append(string.Concat(((int)c).ToString("X4", CultureInfo.InvariantCulture).Select(d => char.IsAsciiLetter(d) ? $"[{d}{char.ToLowerInvariant(d)}]" : d.ToString())))
                .Append(c switch { '"' => "|quot;|#34;", '&' => "|amp;", '<' => "|lt;", '>' => "|gt;", '\'' => "|#39;|apos;", _ => "" }).Append(')');
        }
        try { made = new Regex(pattern.ToString(), Linear); }
        catch (ArgumentException) { made = null; }
        if (SecretForms.Count > 256) SecretForms.Clear();
        return SecretForms[secret] = made;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex?> SecretForms = new(StringComparer.Ordinal);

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
        var known = (secrets ?? []).Where(s => s is { Length: >= ShortestSecret }).Distinct(StringComparer.Ordinal).OrderByDescending(s => s.Length).ThenBy(s => s, StringComparer.Ordinal).Select(s => (s, Forms(s))).ToList();
        var (shown, places, left) = (new StringBuilder(text.Length), 0, 0);
        var lines = text.Split('\n');
        // How many lines of a block are still to be left out; and the indent of a line that names a secret and gives it on the lines below (-1: none), with whether the first of those is still to come.
        var (block, under, firstBelow, wrote) = (0, -1, false, false);
        void Line(string line)
        {
            if (wrote) shown.Append('\n');
            shown.Append(line);
            wrote = true;
        }
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].EndsWith('\r') ? lines[i][..^1] : lines[i];
            if (block > 0)
            {
                block = line.Contains("-----END ", StringComparison.Ordinal) ? 0 : block - 1;
                continue;
            }
            if (line.IndexOf("-----BEGIN ", StringComparison.Ordinal) is >= 0 and var begins)
            {
                Line(LeftOutBlock);
                (places, left, under) = (places + 1, left + 1, -1);
                if (line.IndexOf("-----END ", begins, StringComparison.Ordinal) < 0) block = MaxBlockLines;
                continue;
            }
            if (under >= 0 && line.AsSpan().Trim().Length > 0)
            {
                var indent = line.Length - line.AsSpan().TrimStart().Length;
                if (firstBelow || indent > under)
                {
                    if (!line.AsSpan().Trim().SequenceEqual(Mark)) places++;
                    Line(string.Concat(line.AsSpan(0, indent), Mark));
                    firstBelow = false;
                    continue;
                }
                under = -1;
            }
            var whole = new StringBuilder(line.Length);
            foreach (var piece in Pieces(line))
            {
                var (one, marked, out_) = One(piece, known, machine, entities: true);
                whole.Append(one);
                places += marked;
                if (out_) left++;
            }
            Line(whole.ToString());
            if (under < 0 && NamesBelow(line) is { } below) (under, firstBelow) = (below, true);
        }
        return new Passed(shown.ToString(), places, left);
    }

    /// <summary>The indent of <paramref name="line"/> where it ends in a name that says a secret and ":" or "=" (and the mark of a block of text, as YAML writes one): what it names stands on the lines below. Null for any other line.</summary>
    private static int? NamesBelow(string line)
    {
        var said = line.AsSpan().TrimEnd();
        if (said.Length is 0 or > 200) return null;
        said = said.TrimEnd("|>+-").TrimEnd();
        if (said.Length < 2 || said[^1] is not (':' or '=')) return null;
        // The last word of the line: "password:" alone, and as the end of a sentence ("Unhandled exception: password:").
        var name = said[..^1].TrimEnd();
        if (name.LastIndexOfAny(" \t") is >= 0 and var blank) name = name[(blank + 1)..];
        name = name.Trim("\"'");
        if (name.Length == 0 || name.ContainsAny(":=")) return null;
        return AppSecrets.Named(name.ToString()) || Foreign.Contains(name.ToString().ToLowerInvariant()) ? line.Length - line.AsSpan().TrimStart().Length : null;
    }

    private static bool Run(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '+' or '=' or '~' or '/';

    /// <summary>A line in pieces no longer than the detectors are asked about: cut at a blank where there is one in the last part of a piece, else before the run of letters and digits the cut would fall in, and never between the two halves of one character.</summary>
    private static IEnumerable<string> Pieces(string line)
    {
        for (var at = 0; at < line.Length;)
        {
            var end = Math.Min(line.Length, at + MaxPiece);
            if (end < line.Length)
            {
                var blank = line.LastIndexOf(' ', end - 1, Math.Min(end - at, 256));
                if (blank > at) end = blank + 1;
                else
                {
                    // No blank near: before the run of letters and digits the cut would fall in, so that a word is not looked at in two halves. (A run as long as a piece is cut all the same.)
                    var back = end;
                    while (back > at && Run(line[back - 1]) && Run(line[end])) back--;
                    if (back > at) end = back;
                    if (char.IsHighSurrogate(line[end - 1]) && end - 1 > at) end--;
                }
            }
            yield return line[at..end];
            at = end;
        }
        if (line.Length == 0) yield return "";
    }

    private static (string Text, int Places, bool LeftOut) One(string piece, List<(string Text, Regex? Forms)> known, MachineDetails machine, bool entities)
    {
        if (piece.Length == 0) return (piece, 0, false);
        // With what is written as an HTML entity read as the character it stands for, once: where something is found that way, the line is kept in that form.
        if (entities && piece.Contains('&') && piece.Contains(';'))
        {
            string? plain;
            try { plain = System.Net.WebUtility.HtmlDecode(piece); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { plain = null; }
            if (plain != null && plain != piece && One(plain.Replace('\n', ' ').Replace('\r', ' '), known, machine, entities: false) is { Places: > 0 } read) return read;
        }
        var places = 0;
        string Marked(string of, Regex pattern, MatchEvaluator with) => pattern.Replace(of, m => { var to = with(m); if (to != m.Value) places++; return to; });
        try
        {
            var text = piece;
            foreach (var (secret, forms) in known)
            {
                if (text.Contains(secret, StringComparison.Ordinal)) { text = text.Replace(secret, Mark, StringComparison.Ordinal); places++; }
                // And as it stands inside a text that is written as JSON, however deep.
                if (forms != null && forms.Replace(text, Mark) is var without && without != text) (text, places) = (without, places + 1);
            }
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
            text = Marked(text, Scheme, m => m.Groups["value"].Value is { } sent && (sent.Length >= 8 || sent.AsSpan().ContainsAnyInRange('0', '9')) ? m.Groups["scheme"].Value + " " + Mark : m.Value);
            text = Marked(text, Jwt, _ => Mark);
            text = Pairs(text, ref places);
            text = Marked(text, Option, m => m.Groups["value"].Value is { } given && given.Trim('"', '\'') is { Length: > 0 } bare && bare != Mark && bare[0] != '-' && AppSecrets.Named(m.Groups["name"].Value)
                ? string.Concat(m.Groups["pre"].Value, m.Groups["name"].Value, m.Groups["gap"].Value, given[0] is '"' or '\'' ? given[..1] + Mark + given[..1] : Mark) : m.Value);
            if (MySql.IsMatch(text)) text = Marked(text, MySqlPassword, m => m.Groups["value"].Value == Mark ? m.Value : m.Groups["pre"].Value + Mark);
            text = Marked(text, UserPassword, m => m.Groups["value"].Value == Mark ? m.Value : m.Groups["pre"].Value + Mark);
            text = Marked(text, NetUse, m => m.Groups["value"].Value == Mark ? m.Value : m.Groups["pre"].Value + Mark);
            text = Marked(text, SignIn, m => m.Groups["scheme"].Value + Mark + "@");
            var count = new RecordRedaction.Count();
            text = RecordRedaction.Machine(text, machine, count);
            places += count.Machine;
            text = Marked(text, HomeOfWords, m => m.Groups["root"].Value + "<user>" + m.Groups["sep"].Value);
            text = Marked(text, Home, m => m.Groups["root"].Value + "<user>");
            text = Marked(text, Shared, m => m.Groups["root"].Value + "<user>");
            text = Marked(text, Tilde, m => m.Groups["pre"].Value + "<user>/");
            text = Marked(text, Slashed, m => Mixed40(m.Value) ? Mark : m.Value);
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
        // (A backslash is taken with the name so that a letter written as "\u" and four digits is read as the letter.)
        // And a character of no width with it, so that one put into a name hides nothing.
        static bool Name(char c) => char.IsLetterOrDigit(c) || c is '_' or '.' or '-' or '\\' || char.GetUnicodeCategory(c) == UnicodeCategory.Format;
        StringBuilder? shown = null;
        var copied = 0;
        for (var i = 1; i < text.Length - 1; i++)
        {
            if (text[i] is not ('=' or ':') || i < copied) continue;
            var end = i;
            while (end > copied && text[end - 1] is ' ' or '\t') end--;
            // The quote the name ends in, as it is written at any depth of a text inside a JSON text: the quote itself, or its number, behind any backslashes.
            if (end > copied && text[end - 1] is '"' or '\'') end--;
            else if (end - 6 >= copied && text.AsSpan(end - 5, 5).SequenceEqual("u0022") && text[end - 6] == '\\') end -= 5;
            while (end > copied && text[end - 1] == '\\') end--;
            var begin = end;
            while (begin > copied && end - begin < 100 && Name(text[begin - 1])) begin--;
            if (begin == end) continue;
            var at = i + 1;
            while (at < text.Length && text[at] is ' ' or '\t') at++;
            if (at >= text.Length) break;
            int from, to, after;
            // A value in quotes, written the same way: it ends where the next quote of that kind is.
            var open = at;
            while (open < text.Length && text[open] == '\\') open++;
            var numbered = open > at && text.AsSpan(open).StartsWith("u0022");
            if (open < text.Length && (numbered || text[open] == '"' || open == at && text[open] == '\''))
            {
                from = open + (numbered ? 5 : 1);
                var close = numbered ? text.IndexOf("u0022", from, StringComparison.Ordinal) : text.IndexOf(text[open], from);
                (to, after) = close < 0 ? (text.Length, text.Length) : (close, close + (numbered ? 5 : 1));
                // (The backslashes before the closing quote are the quote's, as many as stand before the opening one.)
                for (var slashes = open - at; close >= 0 && slashes > 0 && to > from && text[to - 1] == '\\'; slashes--) to--;
            }
            else if (AMask.Match(text, at) is { Success: true } mask && mask.Index == at) continue;
            else
            {
                (from, to) = (at, at);
                while (to < text.Length && !(char.IsWhiteSpace(text[to]) || text[to] is '&' or ';' or ',' or '"' or '\'')) to++;
                // (A value that is not in quotes ends before a quote that is written with backslashes, too.)
                while (to > from && text[to - 1] == '\\') to--;
                after = to;
            }
            var value = text.AsSpan(from, to - from);
            if (value.Length == 0 || value.SequenceEqual(Mark) || AMask.Match(text, from, to - from) is { Success: true } whole && whole.Length == to - from) continue;
            var name = Unescaped(text[begin..end]);
            var says = AppSecrets.Named(name) || Foreign.Contains(name.ToLowerInvariant()) || name.Equals("passe", StringComparison.OrdinalIgnoreCase) && text.AsSpan(0, begin).EndsWith("mot de ", StringComparison.OrdinalIgnoreCase)
                || text[i] == '=' && Weak.Contains(name) && value.Length >= 8 && value.ContainsAnyInRange('0', '9') && value.IndexOfAnyInRange('A', 'Z') + value.IndexOfAnyInRange('a', 'z') > -2;
            if (!says) continue;
            (shown ??= new StringBuilder(text.Length)).Append(text, copied, from - copied).Append(Mark);
            (copied, i) = (to, after - 1);
            places++;
        }
        return shown == null ? text : shown.Append(text, copied, text.Length - copied).ToString();
    }

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A name with each letter that is written as "\u" and four digits read as the letter, and the backslashes before it dropped.</summary>
    private static string Unescaped(string name)
    {
        if (name.AsSpan().IndexOfAnyExceptInRange(' ', '~') >= 0) name = string.Concat(name.Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.Format));
        if (!name.Contains('\\')) return name;
        var read = new StringBuilder(name.Length);
        for (var i = 0; i < name.Length; i++)
        {
            if (name[i] == '\\' && i + 5 < name.Length + 0 && name[i + 1] == 'u' && ushort.TryParse(name.AsSpan(i + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var unit))
            {
                read.Append((char)unit);
                i += 5;
            }
            else read.Append(name[i]);
        }
        var said = string.Concat(read.ToString().Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.Format));
        return (said.LastIndexOf('\\') is >= 0 and var last ? said[(last + 1)..] : said).Trim('"', '\'');
    }

    /// <summary>Whether a run of letters, digits, "/" and "+" is exactly forty long and reads as a secret key and not as a path: capitals, small letters and digits change places ten times or more.</summary>
    private static bool Mixed40(string run)
    {
        if (run.Length != 40) return false;
        var (changes, was, kinds) = (0, -1, 0);
        foreach (var c in run)
        {
            var kind = char.IsAsciiDigit(c) ? 1 : char.IsAsciiLetterUpper(c) ? 2 : char.IsAsciiLetterLower(c) ? 4 : 0;
            if (kind == 0) continue;
            kinds |= kind;
            if (was >= 0 && was != kind) changes++;
            was = kind;
        }
        return kinds == 7 && changes >= 10;
    }

    /// <summary>
    /// A kept text with what would act where it is printed written out: every control character but the tab and the
    /// line feed (the escape that begins a terminal's commands among them), the delete, the controls of U+0080 to
    /// U+009F, the marks that turn the direction of reading, the characters of no width, and the separators of lines
    /// and paragraphs, each as "\u" and its four digits. So the bytes that are kept, and given out, do nothing in a
    /// terminal and hide nothing in a viewer. What was written so can't be told from a text that held those six
    /// characters itself: it is for reading, and is not turned back.
    /// </summary>
    public static string Neutral(string text)
    {
        static bool Acting(char c) => c < ' ' && c is not ('\t' or '\n') || c is >= '\u007F' and <= '\u009F' or '\u00AD' or '\u061C' or '\u180E' or >= '\u200B' and <= '\u200F' or >= '\u2028' and <= '\u202E'
            or >= '\u2060' and <= '\u206F' or '\uFEFF' or >= '\uFFF9' and <= '\uFFFB';
        StringBuilder? shown = null;
        for (var i = 0; i < text.Length; i++)
        {
            if (!Acting(text[i]))
            {
                shown?.Append(text[i]);
                continue;
            }
            shown ??= new StringBuilder(text.Length + 16).Append(text, 0, i);
            shown.Append("\\u").Append(((int)text[i]).ToString("X4", CultureInfo.InvariantCulture));
        }
        return shown?.ToString() ?? text;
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
        if (text.Length > MaxPiece)
        {
            // Not in the middle of a word: half a token is not looked at as a token.
            var end = MaxPiece;
            while (end > 0 && Run(text[end - 1]) && Run(text[end])) end--;
            if (end == 0) end = MaxPiece;
            text = text[..(char.IsHighSurrogate(text[end - 1]) ? end - 1 : end)];
        }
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
