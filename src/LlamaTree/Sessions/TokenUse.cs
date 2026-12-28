using System.Text;
using System.Text.Json;

namespace LlamaTree.Sessions;

/// <summary>
/// What a conversation has used so far, added up over all its replies, as its agent's own transcript tells it.
/// </summary>
/// <param name="Sent">Tokens sent to the model, those read from its cache included.</param>
/// <param name="Cached">How many of <paramref name="Sent"/> were read from the model's cache (billed at less, where billed at all).</param>
/// <param name="Written">Tokens the model wrote.</param>
internal sealed record TokenUse(long Sent, long Cached, long Written)
{
    public static readonly TokenUse None = new(0, 0, 0);
    public long Total => Sent + Written;
    /// <summary>The part of <see cref="Sent"/> that was not read from the model's cache: input sent afresh. Never less than nothing.</summary>
    public long Fresh => Math.Max(0, Sent - Cached);
    /// <summary>
    /// Whether this could be a later reading of the conversation <paramref name="earlier"/> was read from: a
    /// conversation's totals only go up, so neither what was sent nor what was written is less. (What was read from
    /// cache is part of what was sent, and is not asked about.)
    /// </summary>
    public bool AtLeast(TokenUse earlier) => Sent >= earlier.Sent && Written >= earlier.Written;
    public static TokenUse operator +(TokenUse a, TokenUse b) => new(a.Sent + b.Sent, a.Cached + b.Cached, a.Written + b.Written);
    /// <summary>What <paramref name="a"/> has over <paramref name="b"/>, never less than nothing.</summary>
    public static TokenUse operator -(TokenUse a, TokenUse b) => new(Math.Max(0, a.Sent - b.Sent), Math.Max(0, a.Cached - b.Cached), Math.Max(0, a.Written - b.Written));
}

/// <summary>
/// Adds up what a conversation used from its transcript, for each agent that writes it down: Claude Code, Codex and
/// Antigravity. Read whole each time it's asked, which is seldom (as a run records its numbers), not for a meter.
/// </summary>
internal static class TokenTotals
{
    /// <summary>
    /// A Claude Code transcript: each reply's line carries its usage so far, and a reply is written as several lines
    /// (one a block) with the same message id, so the last line of each id is the reply's.
    /// </summary>
    public static TokenUse? Claude(string path)
    {
        var replies = new Dictionary<string, TokenUse>(StringComparer.Ordinal);
        var loose = TokenUse.None;
        var any = Lines(path, "\"usage\"", e =>
        {
            if (!Obj(e, "message", out var m) || !Obj(m, "usage", out var u)) return;
            long cached = Int(u, "cache_read_input_tokens");
            var use = new TokenUse(Int(u, "input_tokens") + Int(u, "cache_creation_input_tokens") + cached, cached, Int(u, "output_tokens"));
            if (m.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } key) replies[key] = use;
            else loose += use;
        });
        return any ? replies.Values.Aggregate(loose, (a, b) => a + b) : null;
    }

    /// <summary>A Codex rollout: each token_count says the conversation's total so far, so the last one is it.</summary>
    public static TokenUse? Codex(string path)
    {
        TokenUse? last = null;
        Lines(path, "\"token_count\"", e =>
        {
            if (Obj(e, "payload", out var p) && Obj(p, "info", out var info) && Obj(info, "total_token_usage", out var t) && Int(t, "input_tokens") + Int(t, "output_tokens") > 0)
                last = new TokenUse(Int(t, "input_tokens"), Int(t, "cached_input_tokens"), Int(t, "output_tokens"));
        });
        return last;
    }

    /// <summary>An Antigravity transcript: each PLANNER_RESPONSE step says what that one reply was sent and wrote.</summary>
    public static TokenUse? Antigravity(string path)
    {
        var sum = TokenUse.None;
        var seen = false;
        Lines(path, "PLANNER_RESPONSE", e =>
        {
            if (!(e.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "PLANNER_RESPONSE")) return;
            long cached = Int(e, "cache_read_tokens");
            sum += new TokenUse(Int(e, "input_tokens") + cached, cached, Int(e, "output_tokens"));
            seen = true;
        });
        return seen ? sum : null;
    }

    /// <summary>Hands each line of <paramref name="path"/> that holds <paramref name="holding"/> to <paramref name="read"/>, parsed. False when the file can't be read.</summary>
    private static bool Lines(string path, string holding, Action<JsonElement> read)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                if (line.Length < 2 || line[0] != '{' || !line.Contains(holding, StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    read(doc.RootElement);
                }
                catch (Exception ex) when (ConversationReader.IsMalformedLine(ex)) { }   // a half-written last line, or one in another shape
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Obj(JsonElement e, string name, out JsonElement value)
    {
        value = default;
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
    }

    private static long Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? Math.Max(0, n) : 0;
}
