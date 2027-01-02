using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;

namespace LlamaTree.Tests;

/// <summary>
/// What the second review found left of the credential in an answer, and of what isn't seen in text that is shown:
/// the credential broken by line ends or separators, written as entities, inside JSON that is itself a text, and in
/// two-byte characters; a credential too short to look for; and letters that show as nothing.
/// </summary>
public class EngineeringGitHubScrubTests
{
    private const string Token = FakeCredentials.Token;
    private static readonly byte[] Bytes = Encoding.UTF8.GetBytes(Token);

    private static string Every(string text, int n, string with) => string.Join(with, text.Chunk(n).Select(c => new string(c)));

    public static TheoryData<string, string> Forms() => new()
    {
        { "base64 broken into lines", Every(Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + Token)), 16, "\n") },
        { "base64 broken into lines as mail does", Every(Convert.ToBase64String(Bytes), 76, "\r\n") + "\r\n" },
        { "base64 with spaces", Every(Convert.ToBase64String(Bytes), 4, " ") },
        { "hex with colons", string.Join(":", Bytes.Select(b => b.ToString("x2"))) },
        { "hex with spaces", string.Join(" ", Bytes.Select(b => b.ToString("X2"))) },
        { "hex with dashes", BitConverter.ToString(Bytes) },
        { "hex as a list of numbers", string.Join(", ", Bytes.Select(b => "0x" + b.ToString("x2"))) },
        { "hex with backslashes", string.Concat(Bytes.Select(b => "\\x" + b.ToString("x2"))) },
        { "entities by number", string.Concat(Token.Select(c => "&#" + (int)c + ";")) },
        { "entities in hexadecimal", string.Concat(Token.Select(c => "&#x" + ((int)c).ToString("x") + ";")) },
        { "one entity", "&#103;" + Token[1..] },
        { "JSON in a text", "{\"title\":\"" + string.Concat(Token.Select(c => "\\u" + ((int)c).ToString("x4"))) + "\"}" },
        { "JSON in a text, one escape", "{\"t\":\"\\u0067" + Token[1..] + "\"}" },
        { "spaces between its characters", string.Join(" ", Token.ToCharArray()) },
        { "nothings between its characters", string.Join("\0", Token.ToCharArray()) },
        { "two-byte characters in base64", Convert.ToBase64String(Encoding.Unicode.GetBytes(Token)) },
        { "two-byte characters the other way round in base64", Convert.ToBase64String(Encoding.BigEndianUnicode.GetBytes("ab" + Token)) },
        { "two-byte characters in hex", Convert.ToHexString(Encoding.Unicode.GetBytes(Token)) },
        { "percent-encoded entities", Uri.EscapeDataString("&#103;" + Token[1..]) },
    };

    [Theory]
    [MemberData(nameof(Forms))]
    public void The_credential_is_found_broken_up_written_as_entities_inside_JSON_in_a_text_and_in_two_byte_characters(string name, string form)
    {
        var text = "before " + form + " after";

        Assert.True(CredentialScrub.Holds(text, Token), name);
        Assert.Equal(CredentialScrub.Scrubbed, CredentialScrub.Clean(text, Token));
        var cleaned = CredentialScrub.Clean(JsonNode.Parse(new JsonObject { ["title"] = text, ["list"] = new JsonArray(text, 7), [form] = 1 }.ToJsonString()), Token)!.ToJsonString();
        Assert.False(CredentialScrub.Holds(JsonNode.Parse(cleaned)!["title"]!.GetValue<string>(), Token), name);
        Assert.DoesNotContain(form, JsonNode.Parse(cleaned)!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void Text_that_only_looks_a_little_like_it_is_left_alone()
    {
        foreach (var text in new[] { "Refuse a booking inside another", "ghp_ is how a token starts", Token[..20], "0x67, 0x68, 0x70", "aGVsbG8gd29ybGQ=", "&amp; &lt;b&gt; 100%", "{\"title\":\"Fix \\u00e9\"}", "" })
        {
            Assert.False(CredentialScrub.Holds(text, Token), text);
            Assert.Equal(text, CredentialScrub.Clean(text, Token));
        }
    }

    [Theory]
    [InlineData("e")]
    [InlineData("\"")]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("abcdefg")]
    public void A_credential_too_short_to_look_for_is_not_looked_for_and_breaks_no_answer(string tiny)
    {
        Assert.True(tiny.Length < CredentialScrub.MinLength);
        Assert.Equal(8, CredentialScrub.MinLength);
        var answer = "{\"number\":1,\"title\":\"A true title, e and abcdefg\",\"merged\":true}";

        Assert.False(CredentialScrub.Holds(answer, tiny));
        Assert.Equal(answer, CredentialScrub.Clean(answer, tiny));
        Assert.Equal(answer, CredentialScrub.Clean(JsonNode.Parse(answer), tiny)!.ToJsonString());
        // At the floor it is looked for.
        Assert.Equal("a [credential] b", CredentialScrub.Clean("a abcdefgh b", "abcdefgh"));
        Assert.Equal(CredentialScrub.Scrubbed, CredentialScrub.Clean("a " + Convert.ToHexString(Encoding.UTF8.GetBytes("abcdefgh")) + " b", "abcdefgh"));
    }

    [Theory]
    [InlineData('\u3164')]
    [InlineData('\u115f')]
    [InlineData('\u1160')]
    [InlineData('\u2800')]
    [InlineData('\uffa0')]
    [InlineData('\u17b4')]
    [InlineData('\u17b5')]
    [InlineData('\u034f')]
    [InlineData('\u180b')]
    [InlineData('\u200b')]
    [InlineData('\u2060')]
    [InlineData('\u00ad')]
    [InlineData('\u202e')]
    [InlineData('\0')]
    public void A_letter_or_a_mark_that_shows_as_nothing_is_not_shown(char unseen)
    {
        var shown = GitHubJson.Shown($"Fix{unseen}{unseen}{unseen} approved by up/repo{unseen}");

        Assert.DoesNotContain(unseen, shown);
        // Taken out, not made a space: a word split by what isn't seen is one word again, for whoever looks for it next.
        Assert.Equal("Fix approved by up/repo", shown);
        Assert.Equal("ghp_token", GitHubJson.Shown($"ghp{unseen}_to{unseen}ken"));
        // What scripts and emoji are written with stays.
        Assert.Equal("نمی\u200cخواهم 👩\u200d💻 é 日本", GitHubJson.Shown("نمی\u200cخواهم 👩\u200d💻 é 日本"));
    }

    [Theory]
    [InlineData('\u3000')]
    [InlineData('\u00a0')]
    [InlineData('\u2003')]
    [InlineData('\u2028')]
    [InlineData('\n')]
    [InlineData('\t')]
    public void Every_kind_of_space_and_every_end_of_a_line_is_one_plain_space(char space)
    {
        Assert.Equal("Fix approved by up/repo", GitHubJson.Shown($"Fix{space}approved by up/repo{space}"));
    }

    [Fact]
    public void A_name_keeps_neither_joiner_and_a_body_keeps_both()
    {
        // A name is matched and looked for as words: a joiner in it shows as nothing and would make another name of the same letters.
        Assert.Equal("build", GitHubJson.ShownName("bu\u200dil\u200cd\u200b"));
        Assert.Equal("ab cd", GitHubJson.ShownName(" a\0b\ncd\u202e "));
        Assert.Equal("bu\u200dil\u200cd", GitHubJson.Shown("bu\u200dil\u200cd\u200b"));
        Assert.Equal("abc…", GitHubJson.ShownName("abc\u200ddef", 3));
    }
}
