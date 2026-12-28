using System.Globalization;
using LlamaTree.Sessions;

namespace LlamaTree.Teams.Engineering;

// What a run's sessions used, kept so that a reading which arrives late, twice, or from a conversation that began
// again is told apart from one that adds to the count. Everything here is plain data and pure functions: a session's
// kept state and one reading go in, its new state comes out. Nothing reads a clock, a file or a provider.

/// <summary>
/// One reading of what a session's conversation has used so far, as its provider tells it.
/// </summary>
/// <param name="Session">The session it was read from.</param>
/// <param name="Sequence">
/// The order the readings were taken in, counted by whoever reads: it goes up with each read begun, so two readings
/// that arrive the other way round are told apart, and the same reading sent twice is known by its number.
/// </param>
/// <param name="At">When it was read.</param>
/// <param name="Totals">The conversation's totals so far. Null: the provider doesn't say, which is not "used nothing".</param>
/// <param name="Conversation">Which conversation the totals are of, where the provider gives it a name (a transcript's id). Null: not known.</param>
/// <param name="Restarted">Whether the provider itself says the conversation began again since the last reading.</param>
/// <param name="Lead">Whether this is the lead's session, which had a conversation before the run began.</param>
/// <param name="Role">Its role in the run ("Writer", "Reviewer"), or "Lead".</param>
/// <param name="Agent">Its agent's name, when known.</param>
internal sealed record UsageReading(string Session, long Sequence, DateTime At, TokenUse? Totals, string? Conversation = null, bool Restarted = false,
    bool Lead = false, string Role = "", string? Agent = null);

/// <summary>What a reading did to a session's count (<see cref="SessionUsage.Last"/>).</summary>
internal static class UsageStep
{
    /// <summary>The first reading with totals: where counting starts.</summary>
    public const string First = "first";
    /// <summary>The same conversation, further on: what is new was added. Or nothing was new.</summary>
    public const string Added = "added", Unchanged = "unchanged";
    /// <summary>The reading last counted, sent again: nothing changed.</summary>
    public const string Repeat = "repeat";
    /// <summary>A reading older than what is already counted (it arrived late, or the same conversation read lower): nothing changed.</summary>
    public const string Stale = "stale";
    /// <summary>A conversation proven to be a new one: counted from nothing, on top of the old.</summary>
    public const string Reset = "reset";
    /// <summary>A later reading that is lower, with nothing to say whether the conversation began again: not counted, kept apart as an estimate.</summary>
    public const string Unexplained = "unexplained";
    /// <summary>The provider didn't say what was used.</summary>
    public const string Unmetered = "unmetered";
}

/// <summary>A conversation that was proven to begin again in a session, kept so the count can be followed.</summary>
/// <param name="Sequence">The reading that showed it.</param>
/// <param name="Why">"conversation": the provider named another conversation. "restarted": the provider said it began again.</param>
/// <param name="From">The conversation before, and <paramref name="To"/> the one after, where they have names.</param>
/// <param name="Left">The totals the conversation before stood at when last read.</param>
internal sealed record UsageReset(long Sequence, DateTime At, string Why, string? From, string? To, TokenUse Left)
{
    public const string OtherConversation = "conversation", SaidSo = "restarted";
}

/// <summary>
/// What one session has used for a run, and what is needed to read the next reading against: kept in the run as it
/// is. A session whose provider never said has no <see cref="Used"/>: it is missing, and never shown as nothing.
/// </summary>
internal sealed record SessionUsage
{
    public string Session { get; init; } = "";
    public string Role { get; init; } = "";
    public string? Agent { get; init; }
    public bool Lead { get; init; }
    /// <summary>Used for this run, counted from the provider's own totals. Null: no reading has said, so it isn't known.</summary>
    public TokenUse? Used { get; init; }
    /// <summary>
    /// For the lead's session: what its conversation had used when the run first read it, which isn't the run's.
    /// Set once and never changed, whatever becomes of the conversation after. Null for a worker's, counted from its first word.
    /// </summary>
    public TokenUse? Offset { get; init; }
    /// <summary>The highest totals read from the conversation it is in now, which the next reading is measured from.</summary>
    public TokenUse? Seen { get; init; }
    /// <summary>The conversation it is in now, where the provider names it.</summary>
    public string? Conversation { get; init; }
    /// <summary>The latest reading taken into account (<see cref="UsageReading.Sequence"/>). Null before the first with totals.</summary>
    public long? Sequence { get; init; }
    /// <summary>How many conversations have been counted in it: one, and one more for each proven new one.</summary>
    public int Conversations { get; init; }
    public IReadOnlyList<UsageReset> Resets { get; init; } = [];
    /// <summary>How many readings were the last one sent again, and how many were older than what was already counted.</summary>
    public int Repeats { get; init; }
    public int Stale { get; init; }
    /// <summary>How many later readings were lower with nothing to say why.</summary>
    public int Unexplained { get; init; }
    /// <summary>
    /// The totals of such a reading, while nothing has settled it: what a conversation that perhaps began again has
    /// used. An estimate, never added to <see cref="Used"/>; gone once a reading carries on from <see cref="Seen"/> or proves a new conversation.
    /// </summary>
    public TokenUse? Suspected { get; init; }
    /// <summary>What the last reading did (a <see cref="UsageStep"/>).</summary>
    public string? Last { get; init; }
    /// <summary>When the reading that last changed the count was taken.</summary>
    public DateTime At { get; init; }
}

/// <summary>
/// What a run used, with what is counted, what is only estimated and what isn't known each kept apart. No money is
/// worked out: what a token costs depends on each person's plan, and nothing here can hold a provider to a limit.
/// </summary>
/// <param name="Actual">Counted from providers' own totals, over <paramref name="Counted"/> sessions. Null when no session is counted: not known, which is not nothing.</param>
/// <param name="Estimated">On top of that, perhaps: readings that went down with nothing to say why, in <paramref name="EstimatedSessions"/> sessions. Null when there are none.</param>
/// <param name="Missing">The sessions that took part and whose provider doesn't say what they used.</param>
/// <param name="LeadOffset">What the lead's conversation had used before the run began, which is left out of <paramref name="Actual"/>.</param>
internal sealed record UsageReport(TokenUse? Actual, int Counted, TokenUse? Estimated, int EstimatedSessions, IReadOnlyList<string> Missing,
    int Conversations, int Resets, int Stale, int Repeats, TokenUse? LeadOffset)
{
    /// <summary>What the run used in a sentence or two, which also says what isn't in it.</summary>
    public string Words()
    {
        static string N(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
        static string S(int n, string one, string many) => $"{n} session{(n == 1 ? one : many)}";
        var text = Actual is { } a
            ? $"{N(a.Total)} tokens counted in {S(Counted, "", "s")}, as their agents' own transcripts tell it: {N(a.Sent)} sent to the models ({N(a.Cached)} of them read from cache, {N(a.Fresh)} sent afresh) and {N(a.Written)} written by them."
            : "What the sessions used is not known to LlamaTree: see each agent's own account of what it used.";
        if (Estimated is { } e) text += $" Perhaps {N(e.Total)} more, in {S(EstimatedSessions, "", "s")} whose count went down with nothing to say whether the conversation began again: an estimate, kept apart.";
        if (Missing.Count > 0) text += $" {S(Missing.Count, " isn't", "s aren't")} counted, whose agent doesn't say: what {(Missing.Count == 1 ? "it" : "they")} used is unknown, not nothing.";
        if (Resets > 0) text += $" {Resets} conversation{(Resets == 1 ? "" : "s")} began again and {(Resets == 1 ? "is" : "are")} counted from nothing, on top of the one before.";
        if (LeadOffset != null) text += " The lead's session is counted from when the run began.";
        return text + " What it cost isn't worked out: that depends on your plan, and LlamaTree holds no provider to a limit on spending.";
    }
}

/// <summary>Reads each reading against what is kept for its session (<see cref="Apply"/>), and adds a run's sessions up (<see cref="Report"/>).</summary>
internal static class UsageLedger
{
    /// <summary>
    /// What is kept for a session once <paramref name="reading"/> is taken into account; <paramref name="kept"/> is
    /// what was kept before (null: nothing yet) and is not changed.
    /// <list type="bullet">
    /// <item>No totals: the session stays as it is. One that was never counted stays missing.</item>
    /// <item>The first totals: a worker's count from nothing; the lead's are its offset, and its count starts there.</item>
    /// <item>The reading already counted, again: nothing.</item>
    /// <item>A reading taken before the latest one counted: nothing, unless it is of this conversation and higher (totals only go up, so that much was used).</item>
    /// <item>Another conversation by name, or the provider saying it began again: a new conversation, counted from nothing on top of the old, and noted.</item>
    /// <item>Lower, and known to be the same conversation: a stale reading. Nothing.</item>
    /// <item>Lower, with no name to tell by: not counted; its totals are kept apart as an estimate.</item>
    /// <item>Otherwise what is new since the last reading is added.</item>
    /// </list>
    /// </summary>
    public static SessionUsage Apply(SessionUsage? kept, UsageReading reading)
    {
        if (kept != null && kept.Session != reading.Session) throw new ArgumentException($"A reading of session {reading.Session} can't be counted for session {kept.Session}.", nameof(reading));
        var s = kept ?? new SessionUsage { Session = reading.Session, Role = reading.Role, Agent = reading.Agent, Lead = reading.Lead };
        if (reading.Totals is not { } now) return s with { Last = UsageStep.Unmetered };
        if (s.Seen is not { } seen)
            return s with
            {
                Agent = reading.Agent ?? s.Agent, Used = s.Lead ? TokenUse.None : now, Offset = s.Lead ? now : null, Seen = now, Conversation = reading.Conversation,
                Sequence = reading.Sequence, Conversations = 1, Last = UsageStep.First, At = reading.At,
            };
        if (reading.Sequence == s.Sequence) return s with { Repeats = s.Repeats + 1, Last = UsageStep.Repeat };

        var named = reading.Conversation != null && s.Conversation != null;
        var other = named && reading.Conversation != s.Conversation;
        var further = now.AtLeast(seen);
        if (reading.Sequence < s.Sequence)
        {
            // Taken before what is already counted, and only now here. Of another conversation, it is of one left
            // behind; lower or the same, it says nothing new. Higher in this conversation, that much was used.
            if (other || reading.Restarted || !further || Same(now, seen)) return s with { Stale = s.Stale + 1, Last = UsageStep.Stale };
            return s with { Used = s.Used! + (now - seen), Seen = Highest(now, seen), Conversation = s.Conversation ?? reading.Conversation, Last = UsageStep.Added, At = reading.At };
        }
        if (other || reading.Restarted)
            return s with
            {
                Agent = reading.Agent ?? s.Agent, Used = s.Used! + now, Seen = now, Conversation = reading.Conversation ?? s.Conversation, Sequence = reading.Sequence,
                Conversations = s.Conversations + 1, Suspected = null, Last = UsageStep.Reset, At = reading.At,
                Resets = [.. s.Resets, new UsageReset(reading.Sequence, reading.At, other ? UsageReset.OtherConversation : UsageReset.SaidSo, s.Conversation, reading.Conversation, seen)],
            };
        if (!further)
            return named
                ? s with { Sequence = reading.Sequence, Stale = s.Stale + 1, Last = UsageStep.Stale }
                : s with { Sequence = reading.Sequence, Unexplained = s.Unexplained + 1, Suspected = now, Last = UsageStep.Unexplained };
        return s with
        {
            Agent = reading.Agent ?? s.Agent, Used = s.Used! + (now - seen), Seen = Highest(now, seen), Conversation = s.Conversation ?? reading.Conversation, Sequence = reading.Sequence,
            Suspected = null, Last = Same(now, seen) ? UsageStep.Unchanged : UsageStep.Added, At = Same(now, seen) ? s.At : reading.At,
        };
    }

    /// <summary>The run's sessions once <paramref name="reading"/> is taken into account: a new list, in the order they were first read.</summary>
    public static IReadOnlyList<SessionUsage> Record(IReadOnlyList<SessionUsage> kept, UsageReading reading)
    {
        var at = kept.ToList().FindIndex(s => s.Session == reading.Session);
        var next = Apply(at < 0 ? null : kept[at], reading);
        return at < 0 ? [.. kept, next] : [.. kept.Select((s, i) => i == at ? next : s)];
    }

    /// <summary>
    /// A run's sessions added up. <paramref name="tookPart"/> names the sessions that worked for the run
    /// (<see cref="RunMeasure.Sessions"/>): one of them that has nothing counted is missing, whether a reading said
    /// so or none was ever taken.
    /// </summary>
    public static UsageReport Report(IEnumerable<SessionUsage> kept, IEnumerable<string> tookPart)
    {
        var all = kept.ToList();
        var counted = all.Where(s => s.Used != null).ToList();
        var estimated = all.Where(s => s.Suspected != null).ToList();
        var missing = all.Where(s => s.Used == null).Select(s => s.Session).Concat(tookPart.Where(id => all.All(s => s.Session != id))).Distinct(StringComparer.Ordinal).ToList();
        return new UsageReport(
            counted.Count == 0 ? null : counted.Aggregate(TokenUse.None, (sum, s) => sum + s.Used!), counted.Count,
            estimated.Count == 0 ? null : estimated.Aggregate(TokenUse.None, (sum, s) => sum + s.Suspected!), estimated.Count,
            missing, all.Sum(s => s.Conversations), all.Sum(s => s.Resets.Count), all.Sum(s => s.Stale), all.Sum(s => s.Repeats), all.FirstOrDefault(s => s.Lead)?.Offset);
    }

    private static bool Same(TokenUse a, TokenUse b) => (a.Sent, a.Written) == (b.Sent, b.Written);

    private static TokenUse Highest(TokenUse a, TokenUse b) => new(Math.Max(a.Sent, b.Sent), Math.Max(a.Cached, b.Cached), Math.Max(a.Written, b.Written));
}
