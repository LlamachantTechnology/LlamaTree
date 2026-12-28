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
        Assert.True(s.Apply(run, new RecordUsage([new UsageSample("lead", "Lead", null, true, 50_000, 40_000, 2_000), new UsageSample("s1", "Writer", "Codex", false, 1_000, 600, 100)]), T0).Ok);
        Assert.Equal((0L, 1_000L), (run.Usage[0].Sent, run.Usage[1].Sent));

        // Read again later: only what's new is added.
        Assert.True(s.Apply(run, new RecordUsage([new UsageSample("lead", "Lead", null, true, 58_000, 46_000, 2_500), new UsageSample("s1", "Writer", "Codex", false, 4_000, 3_000, 350)]), T0.AddMinutes(5)).Ok);
        Assert.Equal((8_000L, 6_000L, 500L), (run.Usage[0].Sent, run.Usage[0].Cached, run.Usage[0].Written));
        Assert.Equal((4_000L, 3_000L, 350L), (run.Usage[1].Sent, run.Usage[1].Cached, run.Usage[1].Written));

        // A total that went down is a new conversation in the same session: counted from nothing, on top of the old.
        Assert.True(s.Apply(run, new RecordUsage([new UsageSample("s1", "Writer", "Codex", false, 700, 0, 50)]), T0.AddMinutes(6)).Ok);
        Assert.Equal((4_700L, 3_000L, 400L), (run.Usage[1].Sent, run.Usage[1].Cached, run.Usage[1].Written));

        // A session that worked and whose agent doesn't say is named as not counted.
        run.Attempts.Add(new EngineeringAttempt { AttemptId = "a1", WorkerId = "w1", RoleId = "writer", SessionId = "s1", StartedAt = T0 });
        run.Attempts.Add(new EngineeringAttempt { AttemptId = "a2", WorkerId = "w2", RoleId = "writer", SessionId = "s2", StartedAt = T0 });
        var numbers = EngineeringBoard.Summary(run, T0.AddMinutes(10));
        var tokens = numbers["tokens"]!;
        Assert.Equal((12_700L, 9_000L, 900L, 13_600L), (tokens["sent"]!.GetValue<long>(), tokens["cached"]!.GetValue<long>(), tokens["written"]!.GetValue<long>(), tokens["total"]!.GetValue<long>()));
        Assert.Equal((2, 1), (tokens["sessions"]!.GetValue<int>(), tokens["notCounted"]!.GetValue<int>()));
        Assert.Equal(("Writer", "Codex", 4_700L), (tokens["bySession"]![1]!["role"]!.GetValue<string>(), tokens["bySession"]![1]!["agent"]!.GetValue<string>(), tokens["bySession"]![1]!["sent"]!.GetValue<long>()));
        var usage = numbers["usage"]!.GetValue<string>();
        Assert.Contains("13,600 tokens: 12,700 sent to the models (9,000 of them read from cache) and 900 written by them, in 2 sessions", usage);
        Assert.Contains("1 session isn't counted, whose agent doesn't say", usage);
        Assert.Contains("the lead's session is counted from when the run began", usage);
        Assert.Contains("What it cost isn't worked out", usage);

        // And it's in the record someone else can read.
        Assert.Contains("\"total\": 13600", EngineeringRecord.Text(EngineeringRecord.Build(run, _ => null, T0.AddMinutes(10))));
    }
}
