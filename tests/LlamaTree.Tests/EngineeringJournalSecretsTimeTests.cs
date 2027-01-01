using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit.Abstractions;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

// A stopwatch on a worker also measures time spent descheduled while other collections run
// compilers and repositories. Give these wall-clock assertions an uncontended test collection.
[CollectionDefinition(nameof(EngineeringJournalSecretsTimeTests), DisableParallelization = true)]
public sealed class JournalSecretsTimingCollection;

/// <summary>
/// How long the look for a credential's shape takes (the eighth review): one word of forty letters kept it busy for
/// seconds and one of sixty for longer than anyone waited, and it is asked of every comment a host shows and of
/// everything the journal is given. Every look ends in a time that grows with the text's length and no faster,
/// whatever the text.
/// </summary>
[Collection(nameof(EngineeringJournalSecretsTimeTests))]
public class EngineeringJournalSecretsTimeTests(ITestOutputHelper output)
{
    private static readonly (string Name, Action<string> Look)[] Looks =
    [
        ("Kind", t => JournalSecrets.Kind(t)), ("Kind in words", t => JournalSecrets.Kind(t, words: true)), ("IsIssued", t => JournalSecrets.IsIssued(t)),
        ("InWords", t => JournalSecrets.InWords(t)), ("In", t => JournalSecrets.In(t)), ("Armoured", t => JournalSecrets.Armoured(t)), ("Personal", t => JournalSecrets.Personal(t, account: true)),
    ];

    /// <summary>
    /// How long <paramref name="look"/> takes for <paramref name="text"/>, or null when it has not ended within
    /// <paramref name="limit"/>: it is then left behind on a thread of its own, which ends with the process. (A
    /// look that never ends must fail a test, not hold it.)
    /// </summary>
    private static TimeSpan? Timed(Action<string> look, string text, TimeSpan limit)
    {
        TimeSpan? took = null;
        var thread = new Thread(() => { var watch = Stopwatch.StartNew(); look(text); took = watch.Elapsed; }, 16 << 20) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
        thread.Start();
        return thread.Join(limit) ? took : null;
    }

    /// <summary>The quickest of five goes, or null as soon as one does not end within <paramref name="limit"/>.</summary>
    private static TimeSpan? Best(Action<string> look, string text, TimeSpan limit)
    {
        TimeSpan? best = null;
        for (var i = 0; i < 5; i++)
        {
            if (Timed(look, text, limit) is not { } took) return null;
            if (best == null || took < best) best = took;
        }
        return best;
    }

    private static string Repeat(string piece, int length) => new StringBuilder(length + piece.Length).Insert(0, piece, length / piece.Length + 1).ToString(0, length);

    /// <summary>Every look at one short text, each within <paramref name="each"/>. Says which look and which text where one is not.</summary>
    private static void Quick(string text, TimeSpan each)
    {
        foreach (var (name, look) in Looks)
        {
            var took = Best(look, text, TimeSpan.FromSeconds(5));
            Assert.True(took != null, $"{name} did not end within five seconds for a text of {text.Length} characters: \"{(text.Length > 120 ? text[..120] + "…" : text).Replace("\n", "\\n")}\".");
            Assert.True(took < each, $"{name} took {took!.Value.TotalMilliseconds:0} ms for a text of {text.Length} characters: \"{(text.Length > 120 ? text[..120] + "…" : text).Replace("\n", "\\n")}\".");
        }
    }

    private static void WarmUp()
    {
        foreach (var (_, look) in Looks)
            foreach (var text in new[] { "a", "Paused while the branch is rebased.", "token=abc key-1 a://b:c@d -----BEGIN A KEY-----\nabc\n", new string('a', 30) + "_A1_b", "ABCdef123ghiJKL456mnoPQR789stuVWX012yzaBCD" })
                look(text);
    }

    // ---------------------------------------------------------------- one word

    public static TheoryData<string> Words
    {
        get
        {
            var words = new TheoryData<string>();
            // The reviewer's: small letters, then what a word of letters and digits can't go on with, then a digit and a capital.
            foreach (var letters in new[] { 16, 24, 32, 36, 40, 44, 48, 52, 56, 60, 120, 196 })
                words.Add(new string('a', letters) + "_A1_" + Repeat("b_", Math.Max(0, 40 - letters)));
            // And names a person might write.
            words.Add("EngineeringGitHubWatchSeventhJournalTests_a_reading_that_is_cut_short_keeps_its_count_round7");
            words.Add("ApplicationsessionsstopwaitsforthedriverormarksitleftV2_and_more_words_here");
            words.Add("Internationalizationlocalizationcharacteristically_V2_tests");
            words.Add("Pneumonoultramicroscopicsilicovolcanoconiosis_Test1_of_the_long_word");
            words.Add("Supercalifragilisticexpialidociousantidisestablishmentarianism_Case1");
            words.Add("thequickbrownfoxjumpsoverthelazydogthequickbrownfoxjumps_Over1");
            words.Add("The test " + new string('a', 70) + "-B2 fails here, and so does " + new string('z', 90) + "/C3.");
            return words;
        }
    }

    [Theory]
    [MemberData(nameof(Words))]
    public void A_long_word_is_looked_at_in_no_time(string word)
    {
        WarmUp();
        Quick(word, TimeSpan.FromMilliseconds(200));
    }

    [Theory]
    [MemberData(nameof(Words))]
    public void The_journal_answers_at_once_whatever_word_it_is_given(string word)
    {
        using var temp = new TempFolder();
        var journal = Opened(temp);
        var link = FactFixtures.Link();
        WarmUp();
        // Wherever the journal takes words: a cursor's value and its name, why a watch is paused, a lease's holder, what a host answered.
        (string Name, Action<string> Ask)[] asks =
        [
            ("Cursor (value)", w => journal.Cursor("pages", 1, w, Any(journal))), ("Cursor (name)", w => journal.Cursor(w, 1, "first", Any(journal))),
            ("Watch (why)", w => journal.Watch(link, WatchState.Paused, PrPolicy.Observe, w)), ("Acquire (holder)", w => journal.Acquire("a-lease", w, TimeSpan.FromMinutes(1))),
            ("Settle (what the host answered)", w => journal.Settle("operation-1", DispatchStatus.Failed, hostAnswer: w)), ("a request's id", w => journal.Cursor("pages", 1, "first", Any(journal) with { RequestId = w })),
        ];
        Any(journal);
        foreach (var (name, ask) in asks)
        {
            ask("a word");   // once before the clock, for what is made ready at a first call
            // The quickest of five: the answer goes by the disk as well, and by what else the computer is doing.
            var took = Best(ask, word, TimeSpan.FromSeconds(5));
            Assert.True(took != null, $"{name} did not answer within five seconds for \"{word}\".");
            Assert.True(took < TimeSpan.FromMilliseconds(400), $"{name} took {took!.Value.TotalMilliseconds:0} ms for \"{word}\".");
        }
    }

    [Fact]
    public void Runs_made_to_be_slow_are_looked_at_in_no_time_each()
    {
        WarmUp();
        var (count, each) = (0, TimeSpan.FromMilliseconds(200));
        // What a run is made of where the looks give up late: letters of one kind, what joins words, and one thing a word can't have.
        string[] bodies = ["a", "A", "ab", "Ab", "aB", "AB", "a1", "A1", "abc", "Abc", "aaA", "AAa", "aA1", "0", "a0"];
        string[] ends = ["_A1_", "-A1", "_", "A1_", "1A_", "/A1", "+a1A", "_a1A_b", ".A1", "A1!", "é1A", "__A1__"];
        foreach (var body in bodies)
            foreach (var end in ends)
                foreach (var length in new[] { 40, 64, 120, 400 })
                {
                    Quick(Repeat(body, length) + end, each);
                    Quick(end + Repeat(body, length), each);
                    Quick("x " + Repeat(body, length / 2) + end + Repeat(body, length / 2) + " y", each);
                    count += 3;
                }
        // And texts put together at random from the beginnings of everything that is looked for.
        string[] pieces =
        [
            "a", "aaaaaaaaaaaaaaaa", "A", "AAAA", "Ab", "1", "0123456789abcdef", "_", "-", ".", "/", "+", "=", " ", "\n", "\\n", ":", "://", "@", "b:c", "key", "key-", "token", "token=", "password is ", "pw ", "secret: ",
            "authorization:", "bearer ", "basic ", "eyJ", "-eyJ", ".eyJ", "ghp_", "sk-", "AKIA", "glpat-", "-----BEGIN ", "-----BEGIN A KEY-----", "-----END ", "-----", "Proc-Type: ", "QUJDREVGR0g=", new string('A', 64) + "\n", "MII", "C:\\", "/home/", "~/",
        ];
        var random = new Random(8);
        for (var i = 0; i < 400; i++)
        {
            var text = new StringBuilder();
            var (few, target) = (random.Next(2, 6), random.Next(3) switch { 0 => 80, 1 => 400, _ => 4000 });
            var chosen = Enumerable.Range(0, few).Select(_ => pieces[random.Next(pieces.Length)]).ToArray();
            // Mostly a few pieces over and over, which is what makes a look go back over the same ground.
            while (text.Length < target) text.Append(random.Next(8) == 0 ? pieces[random.Next(pieces.Length)] : chosen[random.Next(few)]);
            Quick(text.ToString(), each);
            count++;
        }
        output.WriteLine($"{count} texts, each looked at in every way within {each.TotalMilliseconds:0} ms.");
    }

    // ---------------------------------------------------------------- a megabyte

    public static TheoryData<string> Large => new()
    {
        "one letter", "base64", "hex", "a and a space", "near matches", "begin lines", "named", "lines of 64", "begin mentions", "begin on one line", "signed starts", "addresses", "camel", "headers",
        // The reviewer's.
        "a=", "key=", "newlines", "dashes", "begin beginnings", "token= and 15 hex", "token and 23 hex", "issued tokens", "issued tokens cut short", "key ids cut short", "eyJabc.eyJ.", "eyJabcdefgh.eyJabc", "begin X on one line",
        "sk- and small letters", "password is", "basic", "https://a:", "-eyJ", "_eyJ", "key-", "key.", "a.", "a+", "letters ://b: letters", "x and begin X lines", "begin X alone on lines", "begin X and a body line",
        "lines of 64 and a 65th", "pw", "a-", "a_ then token", "basic and letters", "authorization:",
        // What the rest of the eighth round added looks for.
        "members", "member names", "cookies", "cookie values", "public keys", "digests with their make", "percent signs", "entities", "look-alikes", "addresses of files",
    };

    private static string Megabyte(string of)
    {
        const int size = 1 << 20;
        var random = new Random(8);
        switch (of)
        {
            case "one letter": return new string('a', size);
            case "base64": return Convert.ToBase64String(Enumerable.Range(0, size * 3 / 4).Select(_ => (byte)random.Next(256)).ToArray());
            case "hex": return Convert.ToHexStringLower(Enumerable.Range(0, size / 2).Select(_ => (byte)random.Next(256)).ToArray());
            case "a and a space": return Repeat("a ", size);
            // One line of 100,000 characters that all but matches, over and over: a name, what joins it to a value, and no value.
            case "near matches": return string.Concat(Enumerable.Repeat(Repeat("token is the key of pass-word secret= sk- ghp_ Bearer ", 100_000) + "\n", size / 100_000));
            case "begin lines": return Repeat("-----BEGIN A KEY-----\nabc\n", size);
            case "named": return Repeat("my-very-long-name-of-a-thing_and-more_and-more-", size);
            case "begin mentions": return Repeat("see -----BEGIN A KEY----- in it\n", size);
            case "begin on one line": return Repeat("-----BEGIN A KEY----- abc\\ ", size);
            case "signed starts": return Repeat("-eyJaaaaaaaa", size);
            case "addresses": return Repeat("a1.b+c-", size) + "://";
            case "camel": return Repeat(new string('a', 200) + "A1 " + new string('A', 200) + "_a1 ", size);
            case "headers": return "-----BEGIN A KEY-----\n" + Repeat("Proc-Type: " + new string(' ', 20_000) + "!\n", size);
            case "a=": return Repeat("a=", size);
            case "key=": return Repeat("key=", size);
            case "newlines": return new string('\n', size);
            case "dashes": return new string('-', size);
            case "begin beginnings": return Repeat("-----BEGIN ", size);
            case "token= and 15 hex": return Repeat("token=0123456789abcde ", size);
            case "token and 23 hex": return Repeat("token 0123456789abcdef0123456 ", size);
            case "issued tokens": return Repeat("ghp_abcdefghijklmnopqrstuvwxyzABCDEFGHI ", size);
            case "issued tokens cut short": return Repeat("ghp_abcdefghijklmno ", size);
            case "key ids cut short": return Repeat("AKIAIOSFODNN7EXAMPL ", size);
            case "eyJabc.eyJ.": return Repeat("eyJabc.eyJ.", size);
            case "eyJabcdefgh.eyJabc": return Repeat("eyJabcdefgh.eyJabc ", size);
            case "begin X on one line": return Repeat("-----BEGIN X----- ", size);
            case "sk- and small letters": return Repeat("sk-abcdefghijklmnopqrs ", size);
            case "password is": return Repeat("password is ", size);
            case "basic": return Repeat("basic ", size);
            case "https://a:": return Repeat("https://a:", size);
            case "-eyJ": return Repeat("-eyJ", size);
            case "_eyJ": return Repeat("_eyJ", size);
            case "key-": return Repeat("key-", size);
            case "key.": return Repeat("key.", size);
            case "a.": return Repeat("a.", size);
            case "a+": return Repeat("a+", size);
            case "letters ://b: letters": return new string('a', size / 2) + "://b:" + new string('c', size / 2 - 5);
            case "x and begin X lines": return Repeat("x -----BEGIN X-----\n", size);
            case "begin X alone on lines": return Repeat("-----BEGIN X-----\n", size);
            case "begin X and a body line": return Repeat("-----BEGIN X-----\nQUJDREVGR0g=\n", size);
            case "lines of 64 and a 65th": return Repeat(new string('A', 64) + "\n", size - 66) + new string('A', 65) + "!";
            case "pw": return Repeat("pw ", size);
            case "a-": return Repeat("a-", size);
            case "a_ then token": return Repeat("a_", size - 6) + " token";
            case "basic and letters": return "basic " + new string('a', size - 6);
            case "authorization:": return Repeat("authorization:", size);
            case "members": return Repeat("\"password\":\"none\",", size);
            case "member names": return Repeat("\"a_b-c_d-e_f-g_h-i_j-k_l-m_n-o_p-q_r-s_t-u_v-w_x-y_z-pass", size);
            case "cookies": return Repeat("cookie: ", size);
            case "cookie values": return Repeat("cookie=a=b;", size);
            case "public keys": return Repeat("ssh-rsa AAAAB3NzaC1yc2EAAAADAQABAAABgQC7vbqajDhA1x2yAbCdEfGhIjKlMnOpQrStUvWx12Zz dev\n", size);
            case "digests with their make": return Repeat("sha512-z3PuS8y0a1b2C3d4E5f6G7h8I9j0KlMnOpQrStUvWxYzAbCdEfGhIjKlMnOpQrStUvWxYz ", size);
            case "percent signs": return Repeat("%25%2", size);
            case "entities": return Repeat("&lowbar&;", size);
            case "look-alikes": return Repeat("рассказ о ключе ", size);
            case "addresses of files": return Repeat("https://github.com/acme/widgets/blob/3f786850e387550fdab836ed7e6dc881de23001b/src/Some/Folder/File.cs ", size);
            default: return Repeat(new string('Q', 64) + "\n", size);
        }
    }

    /// <summary>
    /// The quickest of five goes at a quarter of a text and at the whole of it, taken in turn (a quarter, the whole, a
    /// quarter, …) so that whatever else the computer is doing falls on both alike. Null for one that did not end
    /// within <paramref name="limit"/>.
    /// </summary>
    private static (TimeSpan? Small, TimeSpan? Large) Both(Action<string> look, string quarter, string whole, TimeSpan limit)
    {
        (TimeSpan? small, TimeSpan? large) = (null, null);
        for (var i = 0; i < 5; i++)
        {
            if (Timed(look, quarter, limit) is not { } a) return (null, large);
            if (Timed(look, whole, limit) is not { } b) return (small ?? a, null);
            if (small == null || a < small) small = a;
            if (large == null || b < large) large = b;
        }
        return (small, large);
    }

    /// <summary>What four times the text may take at most where the time grows with the length: three times what the length explains, and a little that is no look's at all.</summary>
    private static TimeSpan Explained(TimeSpan small) => small * 4 * 3 + TimeSpan.FromMilliseconds(30);

    [Theory]
    [MemberData(nameof(Large))]
    public void A_megabyte_is_looked_through_for_secrets_in_a_time_that_grows_with_its_length_and_no_faster(string of)
    {
        var whole = Megabyte(of);
        var quarter = whole[..(whole.Length / 4)];
        WarmUp();
        // What is asked is how the time grows, and that is asked of the same computer in the same minute: a quarter and the whole in
        // turn, the quickest of five each. How fast the computer is, and what else it is doing, is not asked: a run beside other heavy
        // runs took four times as long and failed a limit in milliseconds that was here before. One limit stays, and it is wide: no
        // look takes ten seconds for a megabyte (the looks this replaced took minutes, or did not end).
        var limit = TimeSpan.FromSeconds(10);
        foreach (var (name, look) in Looks)
        {
            Assert.True(Timed(look, quarter[..1000], limit) != null, $"{name} did not end within ten seconds for a thousand characters of {of}.");
            (TimeSpan? Small, TimeSpan? Large) took = (null, null);
            // A look that grows faster than its text does so every time. Something else taking the processor for a moment does not: asked again, up to three times.
            for (var attempt = 0; attempt < 3; attempt++)
            {
                took = Both(look, quarter, whole, limit);
                Assert.True(took.Small != null, $"{name} did not end within ten seconds for a quarter of a megabyte of {of}.");
                Assert.True(took.Large != null, $"{name} did not end within ten seconds for a megabyte of {of} (a quarter: {took.Small!.Value.TotalMilliseconds:0.0} ms).");
                output.WriteLine($"{of}: {name}: {took.Small!.Value.TotalMilliseconds:0.0} ms for a quarter, {took.Large!.Value.TotalMilliseconds:0.0} ms for a megabyte{(attempt > 0 ? " (asked again)" : "")}");
                if (took.Large <= Explained(took.Small.Value)) break;
            }
            Assert.True(took.Large <= Explained(took.Small!.Value),
                $"{name} took {took.Small.Value.TotalMilliseconds:0.0} ms for a quarter of a megabyte of {of} and {took.Large!.Value.TotalMilliseconds:0.0} ms for the whole, three times over: more than its length explains.");
        }
    }

    // ---------------------------------------------------------------- what a look by hand took the place of

    [Fact]
    public void A_secrets_name_before_hexadecimal_is_found_wherever_the_pattern_that_was_there_found_it()
    {
        // The pattern as it was (it took a time that grew with the square of a line's length), and what told an id from a secret.
        var was = new Regex("""(?<![A-Za-z0-9])(?:pass(?:word|wd|phrase)?|pwd|pw|secret|token|key|api[_\-]?key|credentials?|auth[a-z]*|signature|sig|sid)(?![A-Za-z0-9])[^\S\r\n]*(?<between>[:=][^\S\r\n]*|(?:[^\s:=]+[^\S\r\n]+){0,3})(?:0x|[A-Z]{2})?[0-9a-fA-F]{24,}(?![A-Za-z0-9])""",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var id = new Regex("""\b(?:commit|sha\d*|digest|hash|checksum|revision|rev|tree|blob|object|id|etag|md5)\b""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        string[] pieces =
        [
            "key", "token", "pw", "Secret", "PASSWORD", "auth", "authz", "apikey", "api_key", "api-key", "sid", "sig", " ", " ", " ", "  ", "\t", "\n", "\r\n", ":", "=", "-", "_", ".", "a", "word", "commit", "id", "sha256", "x", "0x", "AC", "(", ")",
            "0123456789abcdef01234567", "0123456789abcdef0123456", "DEADBEEFdeadbeef00112233445566", "g", "the", "was", "in",
        ];
        var random = new Random(11);
        var (found, more) = (0, 0);
        for (var i = 0; i < 60_000; i++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(2, i % 3 == 0 ? 30 : 12)).Select(_ => pieces[random.Next(pieces.Length)]));
            var before = was.Matches(text).Any(m => !id.IsMatch(m.Groups["between"].Value));
            var now = JournalSecrets.Kind(text, words: true) != null;
            if (before) found++;
            else if (now) more++;
            Assert.True(now || !before, $"The pattern found a secret's name before hexadecimal, and the look by hand finds none: \"{text.Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t")}\".");
        }
        output.WriteLine($"{found} texts in which the pattern found one, all found; {more} more found now (by this look or another).");
        Assert.InRange(found, 500, 60_000);
        // What it is for, as before.
        Assert.NotNull(JournalSecrets.Kind("token deadbeefcafe1234deadbeefcafe1234", words: true));
        Assert.NotNull(JournalSecrets.Kind("the key was rotated to 0xdeadbeefcafe1234deadbeefcafe1234", words: true));
        Assert.NotNull(JournalSecrets.Kind("sid: ACdeadbeefcafe1234deadbeefcafe1234", words: true));
        Assert.NotNull(JournalSecrets.Kind("my-api-key=deadbeefcafe1234deadbeefcafe1234", words: true));
        Assert.Null(JournalSecrets.Kind("key commit deadbeefcafe1234deadbeefcafe1234", words: true));
        Assert.Null(JournalSecrets.Kind("the token of the day is not deadbeefcafe1234deadbeefcafe1234", words: true));   // four words between
        Assert.Null(JournalSecrets.Kind("token\ndeadbeefcafe1234deadbeefcafe1234", words: true));                        // on another line
        Assert.Null(JournalSecrets.Kind("tokens deadbeefcafe1234deadbeefcafe1234", words: true));                        // no secret's name
    }

    // ---------------------------------------------------------------- what is too long, and what is not done in time

    [Fact]
    public void The_journal_refuses_what_is_longer_than_anything_it_keeps_without_looking_through_it()
    {
        using var temp = new TempFolder();
        var journal = Opened(temp);
        var link = FactFixtures.Link();
        Any(journal);
        // Ordinary words, a megabyte of them: nothing in them has a credential's shape.
        var words = Repeat("the watch is paused while the branch is rebased ", 1 << 20);
        Assert.False(JournalSecrets.InWords(words[..EngineeringJournal.MaxLooked]));
        var longest = words[..(EngineeringJournal.MaxLooked + 1)];
        (string Name, Func<string, JournalAnswer> Ask)[] asks =
        [
            ("Cursor (value)", w => journal.Cursor("pages", 1, w, Any(journal))), ("Cursor (name)", w => journal.Cursor(w, 1, "first", Any(journal))),
            ("Watch (why)", w => journal.Watch(link, WatchState.Paused, PrPolicy.Observe, w)), ("Acquire (holder)", w => journal.Acquire("a-lease", w, TimeSpan.FromMinutes(1))),
            ("Settle (what the host answered)", w => journal.Settle("operation-1", DispatchStatus.Failed, hostAnswer: w)), ("a request's id", w => journal.Cursor("pages", 1, "first", Any(journal) with { RequestId = w })),
            ("a link's text", w => journal.Watch(link with { HeadRef = w }, WatchState.Watching, PrPolicy.Observe)),
            ("EndWatch (why)", w => journal.EndWatch(link.Fingerprint, w, Acting(JournalActs.EndWatch, JournalActs.Ending(link.Fingerprint, forget: false)))),
        ];
        var before = journal.Read().State.Revision;
        foreach (var (name, ask) in asks)
        {
            // Refused as what keeps and quotes nothing of it, whatever is in it; and what is kept at the journal's own lengths is not.
            foreach (var text in new[] { longest, words })
            {
                var answer = ask(text);
                Assert.True(answer is { Ok: false, Code: JournalCode.Sensitive }, $"{name}: {answer.Code} for {text.Length} characters.");
                Assert.Contains(EngineeringJournal.MaxLooked.ToString(), answer.Message);
                Assert.DoesNotContain("rebased", answer.Message);
            }
            Assert.NotEqual(JournalCode.Sensitive, ask(words[..EngineeringJournal.MaxLooked]).Code);
        }
        Assert.Equal(before, journal.Read().State.Revision);
        Ok(journal.Cursor("pages", 1, words[..JournalState.MaxCursor].TrimEnd(), Any(journal)));
    }

    [Fact]
    public void A_look_that_is_not_done_in_time_does_not_find_the_text_clean()
    {
        // Every pattern of the detector is under one limit of time.
        Assert.InRange(JournalSecrets.MatchTimeout, 100, 10_000);
        Assert.Equal(TimeSpan.FromMilliseconds(JournalSecrets.MatchTimeout), JournalSecrets.IssuedShapes.MatchTimeout);
        var patterns = typeof(JournalSecrets).GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .Where(m => m.ReturnType == typeof(Regex) && m.GetParameters().Length == 0).ToList();
        Assert.InRange(patterns.Count, 10, 100);
        foreach (var pattern in patterns)
        {
            var regex = (Regex)pattern.Invoke(null, null)!;
            Assert.True(regex.MatchTimeout == TimeSpan.FromMilliseconds(JournalSecrets.MatchTimeout), $"The pattern {pattern.Name} has no limit of time.");
        }

        WarmUp();
        // The one pattern that is given out for others to ask, on a text it is slow for: it gives up, by an exception. It never says "no match".
        var slow = Repeat("-eyJ", 4 << 20);
        var watch = Stopwatch.StartNew();
        Assert.Throws<RegexMatchTimeoutException>(() => JournalSecrets.IssuedShapes.IsMatch(slow));
        Assert.InRange(watch.Elapsed, TimeSpan.FromMilliseconds(JournalSecrets.MatchTimeout / 2), TimeSpan.FromSeconds(30));
        // The detector's own looks do not ask it that way, and are done with the same text at once.
        void Check(string name, Action<string> look)
        {
            var elapsed = Timed(look, slow, TimeSpan.FromSeconds(10));
            Assert.True(elapsed.HasValue, $"{name} did not finish in ten seconds.");
            output.WriteLine($"{name} on {slow.Length} characters took {elapsed.Value.TotalMilliseconds:0.0} ms.");
            Assert.True(elapsed.Value < TimeSpan.FromSeconds(3), $"{name} took {elapsed.Value.TotalMilliseconds:0.0} ms.");
        }
        Check("IsIssued", t => JournalSecrets.IsIssued(t));
        Check("Kind in words", t => JournalSecrets.Kind(t, words: true));
    }
}
