using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;
using static LlamaTree.Tests.AppKeeping;

namespace LlamaTree.Tests;

/// <summary>
/// The pass a kept text goes through, shape by shape: what it finds, in every way a text is kept (what was printed,
/// what was said of a crash, a trace, a title), what it leaves alone, and what it does not find, said as that. And
/// what a picture is held to, chunk by chunk and down to what its data unpacks to.
/// </summary>
public class EngineeringApplicationArtifactsPassTests
{
    private static readonly AppActor Person = AppSpecs.Owner;

    private static string Rep(string s, int n) => string.Concat(Enumerable.Repeat(s, n));

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Texts with something in them that is to be gone when they are kept: the text, and what of it must not be there afterwards.</summary>
    public static TheoryData<string, string, string[]> Found() => new()
    {
        { "an option and its value", "run --password SEEDEDcliopt --user bob", ["SEEDEDcliopt"] },
        { "an option and its value in quotes", "run --client-secret \"SEEDED cli phrase\" -v", ["SEEDED cli phrase"] },
        { "a password written onto -p", "mysql -u root -pSEEDEDmysqlp bookings", ["SEEDEDmysqlp"] },
        { "a user and password for curl", "curl -u admin:SEEDEDcurl https://x", ["SEEDEDcurl"] },
        { "a user and password for a proxy", "curl --proxy-user 'bob:SEEDEDproxy' https://x", ["SEEDEDproxy"] },
        { "net use", @"net use \\srv\share /user:ada SEEDEDnetuse", ["SEEDEDnetuse"] },
        { "a cloud secret in a sentence", "the other half is wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY ok", ["wJalrXUtnFEMI", "bPxRfiCYEXAMPLEKEY"] },
        { "a signed token alone", "jwt " + Signed, ["eyJzdWIiOiJzZWVkZWQifQ", "c2VlZGVkLXNpZ25hdHVyZQ"] },
        { "a short token after Bearer", "sent Bearer SEEDab7 to it", ["SEEDab7"] },
        { "a pair in JSON", "{\"user\":\"bob\",\"password\":\"SEEDEDjsonpw\"}", ["SEEDEDjsonpw"] },
        { "a pair in JSON that is inside a text", "body {\\\"password\\\":\\\"SEEDEDescaped\\\"} sent", ["SEEDEDescaped"] },
        { "JSON in JSON", "{\"body\":\"{\\\"password\\\":\\\"SEEDEDinner\\\"}\"}", ["SEEDEDinner"] },
        { "JSON in JSON in JSON", JsonSerializer.Serialize(new { a = JsonSerializer.Serialize(new { b = JsonSerializer.Serialize(new { password = "SEEDEDthree", user = "bob" }) }) }), ["SEEDEDthree"] },
        { "JSON in JSON with its quotes as they are", JsonSerializer.Serialize(new { a = JsonSerializer.Serialize(new { token = "SEEDEDrelaxed", n = 1 }, Relaxed) }, Relaxed) + " and \\\"secret\\\": \\\"SEEDED two words\\\" end", ["SEEDEDrelaxed", "SEEDED two words"] },
        { "a name with a letter written as its number", "{\"p\\u0061ssword\":\"SEEDEDuesc\"}", ["SEEDEDuesc"] },
        { "a name with a mark of no width in it", "pass\u200Bword=SEEDEDzw", ["SEEDEDzw"] },
        { "a value on the line after its name", "password:\n  SEEDEDnextline\nuser: bob", ["SEEDEDnextline"] },
        { "a block of text under its name", "db:\n  secret: |\n    SEEDEDblock1\n    SEEDEDblock2\n  user: bob", ["SEEDEDblock1", "SEEDEDblock2"] },
        { "a character written as an entity", "password&#61;SEEDEDent1 and pass&#119;ord=SEEDEDent2 and &quot;token&quot;:&quot;SEEDEDent3&quot;", ["SEEDEDent1", "SEEDEDent2", "SEEDEDent3"] },
        { "names that say a secret only with a value like one", "key=SEEDEDw9 sas=SEEDEDw13 code=SEEDEDw15 sig=SEEDEDw7x", ["SEEDEDw9", "SEEDEDw13", "SEEDEDw15", "SEEDEDw7x"] },
        { "a token over the place a long line is cut at", Rep("a.", 4088) + "." + "SEEDhalfAx1y2z3" + "SEEDhalfBx4y5z6" + " end", ["SEEDhalfAx1y2z3", "SEEDhalfBx4y5z6"] },
        { "a value over the place a long line is cut at", Rep("a.", 4086) + "password=" + "SEEDbefore" + "SEEDafterTheCut" + " end", ["SEEDbefore", "SEEDafterTheCut"] },
        { "a key between its first line and its last", "before\n-----BEGIN RSA PRIVATE KEY-----\nMIIEpAIBAAKCAQEA7SEEDEDk1/abc+def/ghi+jkl/mno\nqrs/SEEDEDk2+tuv/wxy+z01/234+567/89A/BCD\nshort\n-----END RSA PRIVATE KEY-----\nafter", ["SEEDEDk1", "SEEDEDk2", "short", "MIIE"] },
        { "a key whose last line never comes", "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQ\nSEEDEDk4\nplain", ["SEEDEDk4", "b3BlbnNzaC1rZXkt"] },
        { "a key in one JSON text", "{\"key\":\"-----BEGIN PRIVATE KEY-----\\nMIIEvSEEDEDk3/abc+def/ghi\\n-----END PRIVATE KEY-----\"}", ["SEEDEDk3"] },
        { "a folder of a name of two words", @"at C:\Users\Seeded Person\app\x.cs", ["Seeded Person", "Person"] },
        { "a folder of a name of three words", @"at C:/Users/Seeded Middle Person/app/x.cs and /Users/Seeded Person/Library/x", ["Seeded Middle Person", "Middle", "Person"] },
        { "a folder on a server", @"\\FILESRV\Users$\seeded.person2\x and \\filesrv\home\seeded.person7\y", ["seeded.person2", "seeded.person7"] },
        { "a folder by its short form", "reading ~seeded.person5/x and cd ~seeded.person8/", ["seeded.person5", "seeded.person8"] },
        { "the word in other languages", "パスワード=SEEDEDjp1 mot de passe: SEEDEDfr1 contraseña=SEEDEDes1 Passwort: SEEDEDde1 пароль=SEEDEDru1 密码=SEEDEDzh1", ["SEEDEDjp1", "SEEDEDfr1", "SEEDEDes1", "SEEDEDde1", "SEEDEDru1", "SEEDEDzh1"] },
    };

    [Theory]
    [MemberData(nameof(Found))]
    public void What_the_pass_finds_is_gone_from_everything_that_is_kept(string what, string text, string[] gone)
    {
        void Clean(string where, string shown)
        {
            foreach (var needle in gone) Assert.False(shown.Contains(needle, StringComparison.Ordinal), $"{what}: \"{needle}\" stands in {where}: {(shown.Length < 600 ? shown : shown[..600])}");
        }
        var passed = AppArtifactText.Redact(text, machine: Machine);
        Clean("the text", passed.Text);
        Assert.True(passed.Places + passed.LinesLeftOut > 0, what + ": nothing is said to have been taken out.");
        // Through the pass again, it is the same.
        Assert.Equal(passed.Text, AppArtifactText.Redact(passed.Text, machine: Machine).Text);
        if (!text.Contains('\n')) Clean("a title", AppArtifactText.Label(text, AppArtifactText.MaxPiece, machine: Machine)!);

        using var place = new Place();
        var store = place.Store();
        Kept(store.Keep(Evidence()));
        var printed = Kept(store.Keep(Console(text)));
        Clean("what was printed", Text(Kept(store.Read(Ref(printed))).Bytes));
        Clean("what is given out", Text(Kept(store.Export(Person, Ref(printed))).Bytes));
        var crash = Kept(store.Keep(Crash("Unhandled exception: " + text)));
        Clean("what was said of a crash", Text(Kept(store.Read(Ref(crash))).Bytes));
        var trace = Kept(store.Keep(Trace(TraceOf(text))));
        Clean("the trace", JsonNode.Parse(Kept(store.Read(Ref(trace))).Bytes)!["why"]!.GetValue<string>());
        if (!text.Contains('\n') && text.Length < 300)
            Clean("a title of something kept", JsonSerializer.Serialize(Kept(store.Keep(Console("a line", "go-1") with { Labels = new AppArtifactLabels(text, text, text, text) })).Labels));
        // And nothing of it is on the disk, the list included.
        foreach (var file in Files(place.Root())) Clean(Path.GetFileName(file.Path), file.Text);
    }

    /// <summary>Texts with nothing secret in them, which the pass is to leave exactly as they are.</summary>
    public static TheoryData<string> Ordinary() =>
    [
        "the code=200 and key=value and sas=no and code=E1234 were logged",
        "listening on -p 8080 for --user bob with --password-file /etc/booking/pw and --verbose",
        "git commit -m fix; tar -xpf a.tar; ls -p; grep -u x",
        "mysql --host db -u root -p bookings",
        "commit 4629ec853eeaf77a203bce6b9ce84a571c5d2966 on engineering/p56-integration",
        "reading src/LlamaTree/Teams/Engineering/ApplicationTests/AppArtifactContent.cs line 40",
        @"loaded C:\Program Files\Booking Api\bin\Booking.Api.dll and C:\Windows\System32\kernel32.dll",
        "cd ~/projects && ls ~ && echo a~b and approx ~5 ms",
        "Tom &amp; Jerry &lt;b&gt; said 5 &gt; 3",
        "user: bob\nrole: admin\nnote:\n  nothing secret here",
        "Bearer of news; Basic rules apply",
        "the header -----BEGINS here and ends",
        "price: 40 EUR; ratio 3:2; time 12:30:05; a:b",
        "net use Z: \\\\srv\\share /user:ada /persistent:no",
    ];

    [Theory]
    [MemberData(nameof(Ordinary))]
    public void What_is_no_secret_is_left_exactly_as_it_is(string text)
    {
        var passed = AppArtifactText.Redact(text, machine: Machine);
        Assert.Equal((text, 0, 0), (passed.Text, passed.Places, passed.LinesLeftOut));
    }

    /// <summary>What the pass does not find, said as that in the class and shown here: when one of these is found one day, the class says less than it does.</summary>
    public static TheoryData<string, string, string> NotFound() => new()
    {
        { "a secret under a name that says nothing, in a sentence", "the code is SEEDED493817 and the answer is SEEDEDplain", "SEEDEDplain" },
        { "a name that says a secret only sometimes, with a value of letters alone", "key=SEEDEDletters", "SEEDEDletters" },
        { "a name for a secret in a language that is not listed", "salasana=SEEDEDfi1", "SEEDEDfi1" },
        { "a value in an escaping that is not JSON's", "body=password%2522%253A%2522SEEDEDpct", "SEEDEDpct" },
        { "a short pair written as base64", "payload " + Convert.ToBase64String(Encoding.UTF8.GetBytes("pw=SEEDED1")), Convert.ToBase64String(Encoding.UTF8.GetBytes("pw=SEEDED1")) },
        { "a person's name that is not part of a path", "signed in as Seeded Person today", "Seeded Person" },
        { "a folder of two words with nothing after it", @"home is C:\Users\Seeded Person", "Person" },
    };

    [Theory]
    [MemberData(nameof(NotFound))]
    public void What_the_pass_is_said_not_to_find_is_not_found(string what, string text, string stays)
    {
        Assert.True(AppArtifactText.Redact(text, machine: Machine).Text.Contains(stays, StringComparison.Ordinal), $"The pass now finds {what}: say so in the class, and move this to what is found.");
    }

    [Fact]
    public void A_block_between_its_first_line_and_its_last_is_one_line_that_says_so_and_what_is_around_it_stays()
    {
        var key = "-----BEGIN RSA PRIVATE KEY-----\n" + string.Join("\n", Enumerable.Range(0, 25).Select(i => Convert.ToBase64String(Enumerable.Range(i, 48).Select(n => (byte)(n * 37)).ToArray()))) + "\n-----END RSA PRIVATE KEY-----";
        var passed = AppArtifactText.Redact("before\n" + key + "\nafter\n" + key.Replace("RSA PRIVATE KEY", "CERTIFICATE") + "\nlast", machine: Machine);
        Assert.Equal($"before\n{AppArtifactText.LeftOutBlock}\nafter\n{AppArtifactText.LeftOutBlock}\nlast", passed.Text);
        Assert.Equal(2, passed.LinesLeftOut);
        // One with no end takes no more with it than a block may have lines.
        var open = AppArtifactText.Redact("-----BEGIN X-----\n" + Rep("line\n", AppArtifactText.MaxBlockLines) + "kept again", machine: Machine);
        Assert.Equal(AppArtifactText.LeftOutBlock + "\nkept again", open.Text);
    }

    [Fact]
    public void What_would_act_in_a_terminal_or_hide_in_a_viewer_is_written_out_when_a_text_is_kept()
    {
        using var place = new Place();
        var store = place.Store();
        var text = "plain\ttab\r\nred \u001B[31mtext\u001B[0m bell\a back\b null-free del\u007F csi\u009B31m\n" +
                   "turned \u202Eevil\u202C and \u2066isolated\u2069 hidden\u200B\u200C\u200D\u2060\uFEFF soft\u00AD mark\u061C\nline\u2028para\u2029next\u0085nel\rcarriage\nvt\vff\f end é 😀";
        var kept = Kept(store.Keep(Console(text)));
        Assert.Equal(AppRedaction.Redacted, kept.Redaction);
        foreach (var given in new[] { Kept(store.Read(Ref(kept))).Bytes, Kept(store.Export(Person, Ref(kept))).Bytes, Kept(store.Read(Ref(Kept(store.Keep(Crash(text)))))).Bytes })
        {
            var shown = Text(given);
            // Nothing is left but what is printed as itself, the tab and the line feed.
            Assert.DoesNotContain(shown, c => c < ' ' && c is not ('\t' or '\n') || c is >= '\u007F' and <= '\u009F' || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator);
            Assert.Contains("plain\ttab\nred \\u001B[31mtext\\u001B[0m bell\\u0007 back\\u0008 null-free del\\u007F csi\\u009B31m\n", shown);
            Assert.Contains("turned \\u202Eevil\\u202C and \\u2066isolated\\u2069 hidden\\u200B\\u200C\\u200D\\u2060\\uFEFF soft\\u00AD mark\\u061C\n", shown);
            Assert.Contains("line\\u2028para\\u2029next\\u0085nel\\u000Dcarriage\nvt\\u000Bff\\u000C end é 😀", shown);
        }
        Assert.Equal("nothing to write out: é 😀\t\n", AppArtifactText.Neutral("nothing to write out: é 😀\t\n"));
        // The list holds none of it either.
        Assert.DoesNotContain(File.ReadAllText(place.Index()), c => c < ' ' || c == '\u001B');
    }

    // ---------------------------------------------------------------- pictures

    private static readonly byte[] Phys = Chunk("pHYs", [0, 0, 0x0E, 0xC4, 0, 0, 0x0E, 0xC4, 1]);

    private static byte[] Idat(long row, long rows, byte filter = 0, int more = 0) => Chunk("IDAT", Packed(row, rows, filter: filter, more: more));

    /// <summary>Pictures that are as a PNG is, of each kind there is.</summary>
    public static TheoryData<string, byte[]> Pictures() => new()
    {
        { "colour", Png() },
        { "colour with how large a point is", Png(more: Phys) },
        { "colour with all its few numbers", Png(more: [Chunk("gAMA", [0, 0, 0xB1, 0x8F]), Chunk("cHRM", new byte[32]), Chunk("sRGB", [0]), Chunk("sBIT", [8, 8, 8]), Phys, Chunk("bKGD", new byte[6]), Chunk("tRNS", new byte[6])]) },
        { "colour with alpha", PngOf(Header(5, 4, 8, 6), Chunk("sBIT", [8, 8, 8, 8]), Chunk("bKGD", new byte[6]), Idat(20, 4)) },
        { "colour of sixteen bits", PngOf(Header(3, 2, 16, 2), Idat(18, 2)) },
        { "grey of one bit", PngOf(Header(9, 3, 1, 0), Chunk("sBIT", [1]), Chunk("tRNS", [0, 1]), Chunk("bKGD", [0, 0]), Idat(2, 3)) },
        { "grey with alpha", PngOf(Header(4, 2, 8, 4), Chunk("sBIT", [8, 8]), Idat(8, 2)) },
        { "by palette", PngOf(Header(4, 3, 8, 3), Chunk("PLTE", [1, 2, 3, 4, 5, 6]), Chunk("tRNS", [0, 255]), Chunk("bKGD", [1]), Idat(4, 3)) },
        { "by a palette of two bits", PngOf(Header(5, 2, 2, 3), Chunk("PLTE", new byte[12]), Idat(2, 2)) },
        { "every filter there is", PngOf(Header(4, 5), [.. Enumerable.Range(0, 1).Select(_ => Chunk("IDAT", Rows(12, [0, 1, 2, 3, 4])))]) },
        { "its data in three chunks", Split(Packed(12, 3)) },
    };

    /// <summary>Rows of <paramref name="row"/> bytes, each under the filter given for it, packed.</summary>
    private static byte[] Rows(int row, byte[] filters)
    {
        using var packed = new MemoryStream();
        using (var pack = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            foreach (var filter in filters) pack.Write([filter, .. new byte[row]]);
        return packed.ToArray();
    }

    private static byte[] Split(byte[] packed) =>
        PngOf(Header(4, 3), Chunk("IDAT", packed[..2]), Chunk("IDAT", packed[2..^3]), Chunk("IDAT", packed[^3..]));

    [Theory]
    [MemberData(nameof(Pictures))]
    public void A_picture_of_each_kind_a_PNG_has_is_kept(string what, byte[] png)
    {
        Assert.True(AppArtifactSniff.NotPng(png) == null, $"A picture, {what}, is refused: {AppArtifactSniff.NotPng(png)}");
        using var place = new Place();
        var store = place.Store();
        Kept(store.AllowCapture(Person));
        Assert.Equal(png, Kept(store.Read(Ref(Kept(store.Keep(Shot(png)))))).Bytes);
    }

    private static readonly byte[] Html = Utf8("<html><script>alert(1)</script></html>"), Program = [(byte)'M', (byte)'Z', 0x90, 0, 3, 0, 0, 0, 4, 0, 0, 0, 0xFF, 0xFF, .. new byte[100]],
        Zip = [(byte)'P', (byte)'K', 3, 4, 20, 0, 0, 0, 8, 0, .. new byte[40]];

    /// <summary>Pictures in which something is that a PNG has no place for: each is refused whole.</summary>
    public static TheoryData<string, byte[]> NoPictures() => new()
    {
        { "a background of two hundred thousand bytes", Png(more: Chunk("bKGD", new byte[200_000])) },
        { "an archive where the gamma is", Png(more: Chunk("gAMA", Zip)) },
        { "a program where the size of a point is", Png(more: Chunk("pHYs", Program)) },
        { "markup where the significant bits are", Png(more: Chunk("sBIT", Html)) },
        { "markup where the colours of white are", Png(more: Chunk("cHRM", Html)) },
        { "a palette of nine hundred thousand bytes", Png(more: Chunk("PLTE", new byte[900_000])) },
        { "a palette of 769 bytes", Png(more: Chunk("PLTE", new byte[769])) },
        { "a palette of 771 bytes", Png(more: Chunk("PLTE", new byte[771])) },
        { "a palette of no colours", Png(more: Chunk("PLTE", [])) },
        { "a palette of more colours than its points can name", PngOf(Header(5, 2, 2, 3), Chunk("PLTE", new byte[15]), Idat(2, 2)) },
        { "a palette in a picture in grey", PngOf(Header(4, 2, 8, 0), Chunk("PLTE", new byte[6]), Idat(4, 2)) },
        { "no palette in a picture by palette", PngOf(Header(4, 3, 8, 3), Idat(4, 3)) },
        { "see-through entries for more colours than the palette has", PngOf(Header(4, 3, 8, 3), Chunk("PLTE", new byte[6]), Chunk("tRNS", new byte[3]), Idat(4, 3)) },
        { "a see-through colour of the wrong length", Png(more: Chunk("tRNS", Html)) },
        { "a see-through colour in a picture with alpha", PngOf(Header(5, 4, 8, 6), Chunk("tRNS", new byte[6]), Idat(20, 4)) },
        { "three see-through chunks", Png(more: [Chunk("tRNS", new byte[6]), Chunk("tRNS", new byte[6]), Chunk("tRNS", new byte[6])]) },
        { "the gamma twice", Png(more: [Chunk("gAMA", new byte[4]), Chunk("gAMA", new byte[4])]) },
        { "the palette after the data", PngOf(Header(4, 3), Idat(12, 3), Chunk("PLTE", new byte[6])) },
        { "the size of a point after the data", PngOf(Header(4, 3), Idat(12, 3), Phys) },
        { "its data in two runs", PngOf(Header(4, 3), Chunk("IDAT", Packed(12, 3)[..5]), Phys, Chunk("IDAT", Packed(12, 3)[5..])) },
        { "the gamma after the palette", PngOf(Header(4, 3, 8, 3), Chunk("PLTE", new byte[6]), Chunk("gAMA", new byte[4]), Idat(4, 3)) },
        { "the palette after the background", PngOf(Header(4, 3, 8, 3), Chunk("bKGD", [0]), Chunk("PLTE", new byte[6]), Idat(4, 3)) },
        { "data that is markup", PngOf(Header(4, 3), Chunk("IDAT", Html)) },
        { "data that is a program", PngOf(Header(4, 3), Chunk("IDAT", Program)) },
        { "data of no bytes", PngOf(Header(4, 3), Chunk("IDAT", [])) },
        { "data that begins as packed data does and is none", PngOf(Header(4, 3), Chunk("IDAT", [0x78, 0x9C, 1, 2, 3, 4, 5, 6, 7, 8, 9])) },
        { "a header of a large picture over five bytes of data", PngOf(Header(16384, 4096), Chunk("IDAT", [0x78, 0x9C, 1, 2, 3])) },
        { "a row more than its header says", PngOf(Header(4, 3), Idat(12, 4)) },
        { "a row fewer than its header says", PngOf(Header(4, 3), Idat(12, 2)) },
        { "bytes more than its rows", PngOf(Header(4, 3), Idat(12, 3, more: 1)) },
        { "a text unpacked after its rows", PngOf(Header(4, 3), Idat(12, 3, more: 5000)) },
        { "data that unpacks without end", PngOf(Header(4, 3), Idat(12, 3, more: 50_000_000)) },
        { "rows of another width", PngOf(Header(4, 3), Idat(13, 3)) },
        { "a filter there is none of", PngOf(Header(4, 3), Idat(12, 3, filter: 5)) },
        { "markup after the end of its packed data, inside the data", PngOf(Header(4, 3), Chunk("IDAT", [.. Packed(12, 3), .. Html])) },
        { "one byte after the end of its packed data", PngOf(Header(4, 3), Chunk("IDAT", [.. Packed(12, 3), 0])) },
        { "markup in a chunk of data of its own after the picture's", PngOf(Header(4, 3), Idat(12, 3), Chunk("IDAT", Html)) },
        { "packed data cut short", PngOf(Header(4, 3), Chunk("IDAT", Packed(12, 3)[..^5])) },
        { "passes", [.. PngHead, .. Chunk("IHDR", [0, 0, 0, 4, 0, 0, 0, 3, 8, 2, 0, 0, 1]), .. Idat(12, 3), .. Chunk("IEND", [])] },
        { "a depth its kind has none of", PngOf(Header(4, 3, 4, 2), Idat(6, 3)) },
        { "something in its end", [.. PngHead, .. Header(4, 3), .. Idat(12, 3), .. Chunk("IEND", Html)] },
    };

    [Theory]
    [MemberData(nameof(NoPictures))]
    public void A_picture_with_anything_in_it_that_a_PNG_has_no_place_for_is_not_kept(string what, byte[] png)
    {
        Assert.True(AppArtifactSniff.NotPng(png) != null, $"A picture with {what} is taken for a PNG.");
        using var place = new Place();
        var store = place.Store();
        Kept(store.AllowCapture(Person));
        var refused = No(store.Keep(Shot(png)));
        Assert.True(refused is AppArtifactRefused.NotAsDeclared or AppArtifactRefused.ActiveContent, $"A picture with {what} was answered {refused}.");
        Assert.Empty(Kept(store.List(Run)));
    }

    [Fact]
    public void A_large_picture_is_unpacked_a_buffer_at_a_time_and_only_to_be_counted()
    {
        // 16384 by 4096 points of colour: two hundred megabytes unpacked, a few hundred thousand bytes packed.
        var png = Png(width: 16384, height: 4096, more: Phys);
        Assert.InRange(png.Length, 1, 2 * 1024 * 1024);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Null(AppArtifactSniff.NotPng(png));
        // What it took is nowhere near what the picture unpacks to (201 MB): the bound is generous, and is no measure of speed.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 32L * 1024 * 1024);
    }
}
