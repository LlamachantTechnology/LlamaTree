using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace LlamaTree.Sessions;

/// <summary>Where an agent keeps a conversation as JSON lines, and how they read.</summary>
/// <param name="WholeMessages">Each prompt and each answer is on one line. False for an agent that writes them a piece
/// at a time (Grok), whose lines only make sense together.</param>
internal sealed record TranscriptSource(string Path, TranscriptParser Parse, bool WholeMessages = true);

/// <summary>A saved conversation that says what was searched for.</summary>
/// <param name="Snippet">The words around the first place it's said, on one line.</param>
/// <param name="Prompt">It's in a prompt the person sent; else in an answer.</param>
internal sealed record ContentMatch(string SessionId, string Agent, string Snippet, bool Prompt);

/// <summary>A place in a session's conversation that says what was searched for.</summary>
/// <param name="Index">The turn it's in (its prompt's place in the conversation), to open the Conversation tab at.</param>
/// <param name="Time">When that turn's prompt was sent, where the agent says.</param>
internal sealed record TurnMatch(int Index, bool Prompt, string Snippet, DateTime? Time);

/// <summary>
/// Finds the saved conversations in which something was said: in a prompt or in the agent's answer, not in what its
/// tools read or printed. Nothing is indexed or kept: the transcripts are read each time. They can be hundreds of MB,
/// nearly all of it tool output, so where a message is one line only the lines whose bytes hold the words are parsed.
/// </summary>
internal static class ConversationSearch
{
    /// <summary>The fewest characters searched for: one letter is in nearly every conversation.</summary>
    internal const int MinLength = 2;

    private const int Before = 60, After = 140;

    /// <summary>A line longer than this (an image, say) isn't one that says anything: the rest of the file is left unread.</summary>
    private const int MaxLine = 256 * 1024 * 1024;

    /// <summary>
    /// The conversations among those the resume list shows (see the "conversations" request: the same agents, folder
    /// and <paramref name="max"/>) that say <paramref name="text"/>, in no order. Those found so far when
    /// <paramref name="stop"/> is set.
    /// </summary>
    public static List<ContentMatch> Find(IEnumerable<AgentProfile> agents, string? directory, int max, string text, CancellationToken stop)
    {
        text = text.Trim();
        if (text.Length < MinLength) return [];
        var listed = agents
            .Where(a => a.Conversations != null)
            .SelectMany(a => a.ListConversations(directory, max).Select(c => (Store: a.Conversations!, Info: c)))
            .OrderByDescending(x => x.Info.Modified).Take(max).ToList();

        var found = new ConcurrentBag<ContentMatch>();
        try
        {
            Parallel.ForEach(listed, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), CancellationToken = stop }, x =>
            {
                if (x.Store.Search(x.Info, text, stop) is { } match) found.Add(match);
            });
        }
        catch (OperationCanceledException)
        {
            // A newer search took over: nobody is waiting for this one.
        }
        return [.. found];
    }

    /// <summary>Where <paramref name="text"/> is first said in the transcript, or null when it isn't (or the file can't be read).</summary>
    public static ContentMatch? InFile(ConversationInfo conversation, TranscriptSource source, string text, CancellationToken stop = default)
    {
        var hint = source.WholeMessages ? Hint(text) : null;
        var turns = new List<ConversationTurn>();
        ContentMatch? Line(ReadOnlyMemory<byte> line)
        {
            if (line.Length < 2 || hint != null && !ContainsIgnoreCase(line.Span, hint)) return null;
            // A whole message is read on its own: an answer needs a turn to go in, and this stands in for the one it answers.
            if (source.WholeMessages)
            {
                turns.Clear();
                turns.Add(new ConversationTurn { Index = 0, Prompt = "" });
            }
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.ValueKind == JsonValueKind.Object) source.Parse(doc.RootElement, turns);
            }
            catch (Exception ex) when (ConversationReader.IsMalformedLine(ex))
            {
                return null;   // half-written, or in a shape the parser doesn't expect
            }
            return source.WholeMessages ? In(conversation, turns, text) : null;
        }

        try
        {
            using var stream = new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[256 * 1024];
            var filled = 0;
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                if (filled == buffer.Length)
                {
                    if (buffer.Length >= MaxLine) break;
                    Array.Resize(ref buffer, buffer.Length * 2);
                }
                var read = stream.Read(buffer, filled, buffer.Length - filled);
                if (read == 0)
                {
                    // The last line, when it has no line break after it.
                    if (Line(buffer.AsMemory(0, filled)) is { } last) return last;
                    break;
                }
                filled += read;
                var start = 0;
                while (buffer.AsSpan(start, filled - start).IndexOf((byte)'\n') is >= 0 and var at)
                {
                    if (Line(buffer.AsMemory(start, at)) is { } match) return match;
                    start += at + 1;
                }
                buffer.AsSpan(start, filled - start).CopyTo(buffer);
                filled -= start;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return source.WholeMessages ? null : In(conversation, turns, text);
    }

    /// <summary>
    /// Every prompt and every answer of a session's conversation that says <paramref name="text"/>, in order, for the
    /// Find tab: the first <paramref name="max"/> of them, and how many there are in all.
    /// </summary>
    public static (List<TurnMatch> Matches, int Total) InConversation(Conversation conversation, string text, int max)
    {
        var matches = new List<TurnMatch>();
        var total = 0;
        text = text.Trim();
        if (text.Length < MinLength) return (matches, 0);
        void Add(ConversationTurn turn, string said, bool prompt)
        {
            if (Snippet(said, text) is not { } snippet) return;
            if (total++ < max) matches.Add(new TurnMatch(turn.Index, prompt, snippet, turn.Time));
        }
        foreach (var turn in conversation.Turns)
        {
            Add(turn, turn.Prompt, true);
            foreach (var item in turn.Items)
                if (item.Kind == "text") Add(turn, item.Text, false);
        }
        return (matches, total);
    }

    /// <summary>The first prompt or answer among the turns that says it.</summary>
    private static ContentMatch? In(ConversationInfo conversation, List<ConversationTurn> turns, string text)
    {
        foreach (var turn in turns)
        {
            if (Snippet(turn.Prompt, text) is { } prompt) return new ContentMatch(conversation.SessionId, conversation.Agent, prompt, true);
            foreach (var item in turn.Items)
                if (item.Kind == "text" && Snippet(item.Text, text) is { } answer)
                    return new ContentMatch(conversation.SessionId, conversation.Agent, answer, false);
        }
        return null;
    }

    /// <summary>The words around <paramref name="text"/> where <paramref name="said"/> first has it (whatever its case), on one line; null when it doesn't.</summary>
    internal static string? Snippet(string said, string text)
    {
        var at = said.IndexOf(text, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        int from = Math.Max(0, at - Before), to = Math.Min(said.Length, at + text.Length + After);
        // Not through the middle of a character written as two.
        if (from > 0 && char.IsLowSurrogate(said[from])) from++;
        if (to < said.Length && char.IsLowSurrogate(said[to])) to--;
        var words = string.Join(' ', said[from..to].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (from > 0 ? "…" : "") + words + (to < said.Length ? "…" : "");
    }

    /// <summary>
    /// What a line's bytes must hold for a message on it to say <paramref name="text"/>: its longest run of characters
    /// that the agents' JSON has as they are (letters, digits, spaces and most marks: a quote or a backslash is always
    /// written escaped, and a slash, &lt;, &gt;, &amp;, ' or an é may be). Null when it has no such run of two or more, so
    /// every line is read, which takes many times longer.
    /// </summary>
    internal static byte[]? Hint(string text)
    {
        int best = 0, length = 0;
        for (int i = 0, start = 0; i <= text.Length; i++)
        {
            if (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || " -_.,:;#+()[]{}!?@$%^*=|~".Contains(text[i]))) continue;
            if (i - start > length) (best, length) = (start, i - start);
            start = i + 1;
        }
        return length < 2 ? null : Encoding.ASCII.GetBytes(text.Substring(best, length));
    }

    /// <summary>Whether the bytes hold <paramref name="ascii"/>, whatever the case of its letters.</summary>
    internal static bool ContainsIgnoreCase(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> ascii)
    {
        byte lower = (byte)char.ToLowerInvariant((char)ascii[0]), upper = (byte)char.ToUpperInvariant((char)ascii[0]);
        while (true)
        {
            var at = lower == upper ? bytes.IndexOf(lower) : bytes.IndexOfAny(lower, upper);
            if (at < 0 || bytes.Length - at < ascii.Length) return false;
            if (Ascii.EqualsIgnoreCase(bytes.Slice(at, ascii.Length), ascii)) return true;
            bytes = bytes[(at + 1)..];
        }
    }
}
