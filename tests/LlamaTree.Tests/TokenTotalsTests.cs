using LlamaTree.Sessions;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// What a conversation used, added up from its agent's own transcript (Claude Code, Codex, Antigravity), and how a run
/// keeps that for each of its sessions: a worker's from its first word, the lead's from when the run first looked, and
/// a session whose agent doesn't say named as missing rather than counted as nothing.
/// </summary>
public class TokenTotalsTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_claude_transcript_counts_each_reply_once_though_it_is_written_as_several_lines()
    {
        using var temp = new TempFolder();
        var file = temp.File("claude.jsonl");
        File.WriteAllLines(file,
        [
            """{"type":"user","message":{"role":"user","content":"hello"}}""",
            // One reply in two lines (a block each), the second with the reply's usage in full.
            """{"type":"assistant","message":{"id":"msg_1","usage":{"input_tokens":10,"cache_creation_input_tokens":100,"cache_read_input_tokens":1000,"output_tokens":5},"content":[]}}""",
            """{"type":"assistant","message":{"id":"msg_1","usage":{"input_tokens":10,"cache_creation_input_tokens":100,"cache_read_input_tokens":1000,"output_tokens":40},"content":[]}}""",
            // A helper it started itself, in the same file, counts too.
            """{"type":"assistant","isSidechain":true,"message":{"id":"msg_2","usage":{"input_tokens":3,"cache_read_input_tokens":200,"output_tokens":7},"content":[]}}""",
            """{"type":"assistant","message":{"id":"msg_3","usage":{"input_tokens":1,"output_tokens":2},"content":[]}}""",
            """{"type":"assistant","message":{"id":"msg_4","usa""",   // being written as it's read
        ]);

        Assert.Equal(new TokenUse(Sent: 1110 + 203 + 1, Cached: 1200, Written: 49), TokenTotals.Claude(file));
        Assert.Equal(1363, TokenTotals.Claude(file)!.Total);
        Assert.Null(TokenTotals.Claude(temp.File("missing.jsonl")));
    }

    [Fact]
    public void A_codex_rollout_gives_its_running_total_and_an_antigravity_transcript_is_added_up()
    {
        using var temp = new TempFolder();
        var codex = temp.File("rollout.jsonl");
        File.WriteAllLines(codex,
        [
            """{"type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"input_tokens":500,"cached_input_tokens":300,"output_tokens":20},"last_token_usage":{"input_tokens":500,"output_tokens":20}}}}""",
            """{"type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"input_tokens":1500,"cached_input_tokens":900,"output_tokens":80},"last_token_usage":{"input_tokens":1000,"output_tokens":60}}}}""",
            """{"type":"event_msg","payload":{"type":"token_count","info":null}}""",   // as Codex writes straight after compacting
        ]);
        Assert.Equal(new TokenUse(1500, 900, 80), TokenTotals.Codex(codex));

        var agy = temp.File("agy.jsonl");
        File.WriteAllLines(agy,
        [
            """{"type":"USER_INPUT","text":"hello"}""",
            """{"type":"PLANNER_RESPONSE","input_tokens":100,"cache_read_tokens":400,"output_tokens":10}""",
            """{"type":"PLANNER_RESPONSE","input_tokens":50,"cache_read_tokens":600,"output_tokens":30}""",
        ]);
        Assert.Equal(new TokenUse(1150, 1000, 40), TokenTotals.Antigravity(agy));

        File.WriteAllText(agy, """{"type":"USER_INPUT","text":"hello"}""" + "\n");
        Assert.Null(TokenTotals.Antigravity(agy));   // nothing said yet isn't "used nothing"
    }

    [Fact]
    public void A_run_adds_up_what_its_sessions_used_and_says_which_it_couldnt_count()
    {
        var (n, h) = (0, 0);
        var s = new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
        var run = new EngineeringRun
        {
            RunId = "run", LeadSessionId = "lead", BaseCommit = "base", StartedAt = T0,
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 2 }],
        };
        Assert.Contains("not known", EngineeringBoard.Summary(run, T0)["usage"]!.GetValue<string>());
        Assert.Null(EngineeringBoard.Summary(run, T0)["tokens"]);

        // The lead had a conversation before the run: what it had used by the first look isn't the run's.
        // (Each reading says which it is in the order they were taken, and which conversation it is of: the run counts by those.)
        static UsageReading Lead(long sequence, long sent, long cached, long written) => new("lead", sequence, T0.AddMinutes(sequence), new TokenUse(sent, cached, written), "lead-1", Lead: true, Role: "Lead");
        static UsageReading Writer(long sequence, string conversation, long sent, long cached, long written) => new("s1", sequence, T0.AddMinutes(sequence), new TokenUse(sent, cached, written), conversation, Role: "Writer", Agent: "Codex");
        Assert.True(s.Apply(run, new RecordUsage([Lead(1, 50_000, 40_000, 2_000), Writer(1, "c1", 1_000, 600, 100)]), T0).Ok);
        Assert.Equal((0L, 1_000L), (run.Ledger[0].Used!.Sent, run.Ledger[1].Used!.Sent));

        // Read again later: only what's new is added.
        Assert.True(s.Apply(run, new RecordUsage([Lead(5, 58_000, 46_000, 2_500), Writer(5, "c1", 4_000, 3_000, 350)]), T0.AddMinutes(5)).Ok);
        Assert.Equal(new TokenUse(8_000, 6_000, 500), run.Ledger[0].Used);
        Assert.Equal(new TokenUse(4_000, 3_000, 350), run.Ledger[1].Used);

        // Another conversation in the same session, by its own name: counted from nothing, on top of the old. (That its
        // total is lower no longer says so by itself: a late reading of the same conversation is lower too.)
        Assert.True(s.Apply(run, new RecordUsage([Writer(6, "c2", 700, 0, 50)]), T0.AddMinutes(6)).Ok);
        Assert.Equal(new TokenUse(4_700, 3_000, 400), run.Ledger[1].Used);

        // A session that worked and whose agent doesn't say is named as not counted.
        run.Attempts.Add(new EngineeringAttempt { AttemptId = "a1", WorkerId = "w1", RoleId = "writer", SessionId = "s1", StartedAt = T0 });
        run.Attempts.Add(new EngineeringAttempt { AttemptId = "a2", WorkerId = "w2", RoleId = "writer", SessionId = "s2", StartedAt = T0 });
        var numbers = EngineeringBoard.Summary(run, T0.AddMinutes(10));
        var tokens = numbers["tokens"]!;
        Assert.Equal((12_700L, 9_000L, 900L, 13_600L), (tokens["sent"]!.GetValue<long>(), tokens["cached"]!.GetValue<long>(), tokens["written"]!.GetValue<long>(), tokens["total"]!.GetValue<long>()));
        Assert.Equal((2, 1), (tokens["sessions"]!.GetValue<int>(), tokens["notCounted"]!.GetValue<int>()));
        Assert.Equal(("Writer", "Codex", 4_700L), (tokens["bySession"]![1]!["role"]!.GetValue<string>(), tokens["bySession"]![1]!["agent"]!.GetValue<string>(), tokens["bySession"]![1]!["sent"]!.GetValue<long>()));
        var usage = numbers["usage"]!.GetValue<string>();
        Assert.Contains("13,600 tokens counted in 2 sessions, as their agents' own transcripts tell it: 12,700 sent to the models (9,000 of them read from cache, 3,700 sent afresh) and 900 written by them.", usage);
        Assert.Contains("1 session isn't counted, whose agent doesn't say", usage);
        Assert.Contains("1 conversation began again and is counted from nothing, on top of the one before.", usage);
        Assert.Contains("The lead's session is counted from when the run began", usage);
        Assert.Contains("What it cost isn't worked out", usage);

        // And it's in the record someone else can read.
        Assert.Contains("\"total\": 13600", EngineeringRecord.Text(EngineeringRecord.Build(run, _ => null, T0.AddMinutes(10))));
    }

    [Fact]
    public void Cached_input_is_part_of_what_was_sent_and_a_conversations_totals_only_go_up()
    {
        var use = new TokenUse(Sent: 1_500, Cached: 900, Written: 80);
        Assert.Equal((600L, 1_580L), (use.Fresh, use.Total));   // read from cache is in Sent, not on top of it
        Assert.Equal(0, new TokenUse(100, 250, 0).Fresh);        // a transcript that says more was cached than sent: never less than nothing

        Assert.True(new TokenUse(120, 0, 10).AtLeast(new TokenUse(100, 50, 10)));    // further on; what was cached isn't asked about
        Assert.True(use.AtLeast(use));
        Assert.False(new TokenUse(100, 0, 10).AtLeast(new TokenUse(120, 0, 10)));    // 120 then 100: not a later reading of the same conversation
        Assert.False(new TokenUse(130, 0, 9).AtLeast(new TokenUse(120, 0, 10)));     // nor is one that wrote less
    }

    [Fact]
    public void The_same_readings_through_the_ledger_agree_where_todays_rule_is_right_and_not_where_it_guesses()
    {
        static UsageReading Lead(long n, long sent, long cached, long written) => new("lead", n, T0.AddMinutes(n), new TokenUse(sent, cached, written), "L1", Lead: true, Role: "Lead");
        static UsageReading Writer(long n, long sent, long cached, long written, string? conversation = null) => new("s1", n, T0.AddMinutes(n), new TokenUse(sent, cached, written), conversation, Role: "Writer", Agent: "Codex");

        // The readings of the test above, in the order they were taken.
        IReadOnlyList<SessionUsage> kept = [];
        foreach (var r in new[] { Lead(1, 50_000, 40_000, 2_000), Writer(2, 1_000, 600, 100), Lead(3, 58_000, 46_000, 2_500), Writer(4, 4_000, 3_000, 350) }) kept = UsageLedger.Record(kept, r);
        Assert.Equal((new TokenUse(8_000, 6_000, 500), new TokenUse(4_000, 3_000, 350)), (kept[0].Used, kept[1].Used));   // as today
        Assert.Equal(new TokenUse(50_000, 40_000, 2_000), kept[0].Offset);

        // The total that went down. Today it is billed as a new conversation whatever it is. With nothing to say which
        // conversation it is of, the ledger bills nothing and keeps it apart as an estimate.
        var unnamed = UsageLedger.Record(kept, Writer(5, 700, 0, 50));
        Assert.Equal((new TokenUse(4_000, 3_000, 350), new TokenUse(700, 0, 50)), (unnamed[1].Used, unnamed[1].Suspected));
        var report = UsageLedger.Report(unnamed, ["s1", "s2"]);
        Assert.Equal((new TokenUse(12_000, 9_000, 850), new TokenUse(700, 0, 50)), (report.Actual, report.Estimated));
        Assert.Equal(["s2"], report.Missing);   // the session that worked and whose agent doesn't say

        // Where the provider names the conversations, the new one is proven, and the count is what today's rule says: 4,700.
        IReadOnlyList<SessionUsage> named = [];
        foreach (var r in new[] { Writer(2, 1_000, 600, 100, "c1"), Writer(4, 4_000, 3_000, 350, "c1"), Writer(5, 700, 0, 50, "c2") }) named = UsageLedger.Record(named, r);
        Assert.Equal((new TokenUse(4_700, 3_000, 400), 2), (named[0].Used, named[0].Conversations));
        // And where it names the same one, the lower reading is a stale one: 4,000, where today's rule says 4,700.
        Assert.Equal(new TokenUse(4_000, 3_000, 350), UsageLedger.Record(UsageLedger.Record(UsageLedger.Record([], Writer(2, 1_000, 600, 100, "c1")), Writer(4, 4_000, 3_000, 350, "c1")), Writer(5, 700, 0, 50, "c1"))[0].Used);
    }
}
