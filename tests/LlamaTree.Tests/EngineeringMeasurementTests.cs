using System.Text.Json;
using LlamaTree.Sessions;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// A run measured before anything is decided by what it cost: what each session used, with a reading that comes late,
/// twice or from a conversation that began again told apart from one that adds to the count, and a session whose
/// agent doesn't say kept as unknown; and the run's sessions, goes, waits and checks counted from the run as it is
/// kept. Every time is handed in: nothing here waits or reads a clock.
/// </summary>
public class EngineeringMeasurementTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private static UsageReading Read(string session, long sequence, long sent, long cached = 0, long written = 0, string? conversation = null, bool restarted = false, bool lead = false) =>
        new(session, sequence, T0.AddMinutes(sequence), new TokenUse(sent, cached, written), conversation, restarted, lead, lead ? "Lead" : "Writer", lead ? null : "Codex");

    private static SessionUsage Apply(params UsageReading[] readings) => readings.Aggregate((SessionUsage?)null, UsageLedger.Apply)!;

    // ---- the run itself counts this way: what was the rule before is gone ----

    [Fact]
    public void A_late_lower_reading_recorded_by_the_run_is_not_billed_as_a_second_conversation()
    {
        var (n, h) = (0, 0);
        var s = new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
        var run = new EngineeringRun { RunId = "run", LeadSessionId = "lead", BaseCommit = "base", StartedAt = T0 };
        long Sent() => run.Ledger.Single(u => u.Session == "s1").Used!.Sent;
        void Record(UsageReading reading) => Assert.True(s.Apply(run, new RecordUsage([reading]), reading.At).Ok);

        // One conversation read three times, the first reading arriving second: 120, then the earlier 100, then 120 again.
        // (The rule before took the lower total for a new conversation and added all of it: 220, then 240.)
        Record(Read("s1", 2, 120, conversation: "c1"));
        Assert.Equal(120L, Sent());
        Record(Read("s1", 1, 100, conversation: "c1"));
        Assert.Equal((120L, 120L, 1), (Sent(), run.Ledger[0].Seen!.Sent, run.Ledger[0].Stale));   // nothing billed, and what the next is measured from not lowered
        Record(Read("s1", 3, 120, conversation: "c1"));
        Assert.Equal((120L, 1, 0), (Sent(), run.Ledger[0].Conversations, run.Ledger[0].Resets.Count));
        // The same reading sent twice, and the three in the order they were taken, come to the same.
        Record(Read("s1", 3, 120, conversation: "c1"));
        Assert.Equal((120L, 1), (Sent(), run.Ledger[0].Repeats));
        Assert.Equal(120L, Apply(Read("s1", 1, 100, conversation: "c1"), Read("s1", 2, 120, conversation: "c1"), Read("s1", 3, 120, conversation: "c1")).Used!.Sent);

        // Control: a reading that is further on does add, and one of another conversation is a conversation begun again, counted on top.
        Record(Read("s1", 4, 150, conversation: "c1"));
        Assert.Equal(150L, Sent());
        Record(Read("s1", 5, 40, conversation: "c2"));
        Assert.Equal((190L, 2, UsageReset.OtherConversation), (Sent(), run.Ledger[0].Conversations, Assert.Single(run.Ledger[0].Resets).Why));
        var tokens = EngineeringBoard.Summary(run, T0.AddHours(1))["tokens"]!;
        Assert.Equal((190L, 1, 1), (tokens["sent"]!.GetValue<long>(), tokens["sessions"]!.GetValue<int>(), tokens["conversationsBegunAgain"]!.GetValue<int>()));

        // With no name for the conversation, a later reading that is lower can't be told from one begun again: not billed, kept apart as an estimate.
        Record(Read("s2", 6, 300));
        Record(Read("s2", 7, 80));
        var unnamed = run.Ledger.Single(u => u.Session == "s2");
        Assert.Equal((300L, 80L, UsageStep.Unexplained), (unnamed.Used!.Sent, unnamed.Suspected!.Sent, unnamed.Last));
        var numbers = EngineeringBoard.Summary(run, T0.AddHours(1));
        Assert.Equal((490L, 80L, 1), (numbers["tokens"]!["sent"]!.GetValue<long>(), numbers["tokens"]!["estimatedMore"]!.GetValue<long>(), numbers["tokens"]!["estimatedSessions"]!.GetValue<int>()));
        Assert.Contains("Perhaps 80 more", numbers["usage"]!.GetValue<string>());

        // A session whose agent doesn't say is kept as one, with nothing counted: unknown everywhere, never 0.
        Record(new UsageReading("s3", 8, T0.AddMinutes(8), null, Role: "Reviewer", Agent: "Grok"));
        var silent = run.Ledger.Single(u => u.Session == "s3");
        Assert.Equal((null, UsageStep.Unmetered), (silent.Used, silent.Last));
        numbers = EngineeringBoard.Summary(run, T0.AddHours(1));
        var shown = numbers["tokens"]!["bySession"]!.AsArray().Single(u => u!["role"]!.GetValue<string>() == "Reviewer")!;
        Assert.Equal((false, null, null, 490L, 2, 1), (shown["counted"]!.GetValue<bool>(), shown["sent"], shown["written"], numbers["tokens"]!["sent"]!.GetValue<long>(), numbers["tokens"]!["sessions"]!.GetValue<int>(), numbers["tokens"]!["notCounted"]!.GetValue<int>()));
        Assert.Contains("1 session isn't counted, whose agent doesn't say: what it used is unknown, not nothing.", numbers["usage"]!.GetValue<string>());
        // And a run none of whose sessions says anything has no totals at all, rather than totals of nothing.
        var none = new EngineeringRun { RunId = "run", LeadSessionId = "lead", BaseCommit = "base", StartedAt = T0 };
        Assert.True(s.Apply(none, new RecordUsage([new UsageReading("s3", 1, T0, null)]), T0).Ok);
        Assert.Null(EngineeringBoard.Summary(none, T0)["tokens"]);
        Assert.Contains("not known", EngineeringBoard.Summary(none, T0)["usage"]!.GetValue<string>());
    }

    [Fact]
    public void A_session_kept_for_two_tasks_reads_as_one_session_and_two_goes_in_the_window_to_the_lead_and_in_the_record()
    {
        var run = TeamRun();
        var at = T0.AddHours(1);
        // One writer's session kept for two tasks and two reviewers: three sessions and four goes. (The summary before counted a session for each go: four.)
        Assert.Equal((3, 4), (RunTimings.Of(run, at).Sessions.Count, RunTimings.Of(run, at).Attempts));
        var window = EngineeringBoard.Page(run)["summary"]!;
        var record = EngineeringRecord.Build(run, _ => null, at);
        foreach (var numbers in new[] { EngineeringBoard.Summary(run, at), window, record["numbers"]! })
            Assert.Equal((3, 4, 0), (numbers["sessions"]!.GetValue<int>(), numbers["attempts"]!.GetValue<int>(), numbers["givenOutAgain"]!.GetValue<int>()));
        Assert.Contains("\"sessions\": 3", EngineeringRecord.Text(record));
        Assert.Contains("\"attempts\": 4", EngineeringRecord.Text(record));
        // Time at work is added up over everyone, and is not the time on the clock: 8 + 9 + 10 + 14 minutes of work in a run of 40.
        Assert.Equal((40.0, 41.0), (window["minutes"]!.GetValue<double>(), window["workerMinutes"]!.GetValue<double>()));

        // A worker that picked its task up with no session noted for the go worked in its own: one more session, and one more go.
        run.Attempts.Add(new EngineeringAttempt { AttemptId = "a9", TaskId = "t2", Number = 2, WorkerId = "w9", RoleId = "writer", ReservedAt = T0.AddMinutes(30), StartedAt = T0.AddMinutes(31), SubmittedAt = T0.AddMinutes(32), Status = AttemptStatus.Accepted });
        Assert.Equal((4, 5, 1), (EngineeringBoard.Summary(run, at)["sessions"]!.GetValue<int>(), EngineeringBoard.Summary(run, at)["attempts"]!.GetValue<int>(), EngineeringBoard.Summary(run, at)["givenOutAgain"]!.GetValue<int>()));
    }

    [Fact]
    public async Task The_lead_is_given_the_same_numbers_by_its_tool()
    {
        using var data = new TempFolder();
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        var run = TeamRun();
        new EngineeringStore(data.Path).Save(run);
        var runs = new EngineeringRuns(data.Path);
        Assert.Empty(await runs.OpenAsync());
        var mcp = new LlamaTree.Panels.PanelMcp(new LlamaTree.Panels.PanelStore(data.File("panels.json")), new LlamaTree.Relay.RelayHub(new LlamaTree.Relay.RelayPolicy(null)), engineering: runs);
        var call = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"engineering_status","arguments":{}}}""").RootElement;
        var reply = (await mcp.HandleAsync("lead", call, default))!["result"]!;
        Assert.False(reply["isError"]!.GetValue<bool>(), reply.ToJsonString());
        var numbers = System.Text.Json.Nodes.JsonNode.Parse(reply["content"]![0]!["text"]!.GetValue<string>())!["numbers"]!;
        Assert.Equal((3, 4), (numbers["sessions"]!.GetValue<int>(), numbers["attempts"]!.GetValue<int>()));
        Assert.Equal(EngineeringBoard.Page(runs.All.Single())["summary"]!["checks"]!.ToJsonString(), numbers["checks"]!.ToJsonString());
        foreach (var c in runs.All) await runs.Of(c.RunId)!.DisposeAsync();
    }

    // ---- what a session used ----

    [Fact]
    public void A_late_lower_reading_of_the_same_conversation_is_stale_and_neither_bills_nor_lowers()
    {
        // Arriving out of order: read first (1), here second.
        var late = Apply(Read("s1", 2, 120, 80, 10, "c1"), Read("s1", 1, 100, 60, 8, "c1"));
        Assert.Equal((new TokenUse(120, 80, 10), new TokenUse(120, 80, 10), 1, 0, 1, UsageStep.Stale), (late.Used, late.Seen, late.Conversations, late.Resets.Count, late.Stale, late.Last));
        Assert.Equal(2L, late.Sequence!.Value);   // what is newest stays what it was

        // Read later (3) and lower, and the provider names the same conversation: stale too, not a new conversation.
        var lower = Apply(Read("s1", 2, 120, 80, 10, "c1"), Read("s1", 3, 100, 60, 8, "c1"));
        Assert.Equal((new TokenUse(120, 80, 10), new TokenUse(120, 80, 10), 1, UsageStep.Stale, (TokenUse?)null), (lower.Used, lower.Seen, lower.Conversations, lower.Last, lower.Suspected));

        // Either way the conversation goes on from 120, not from 100.
        Assert.Equal(new TokenUse(150, 90, 12), UsageLedger.Apply(late, Read("s1", 4, 150, 90, 12, "c1")).Used);
        Assert.Equal(new TokenUse(150, 90, 12), UsageLedger.Apply(lower, Read("s1", 4, 150, 90, 12, "c1")).Used);

        // Positive controls: in order and higher is added; and a late reading that is higher is real use and is added.
        var up = Apply(Read("s1", 1, 100, 60, 8, "c1"), Read("s1", 2, 120, 80, 10, "c1"));
        Assert.Equal((new TokenUse(120, 80, 10), UsageStep.Added, 0), (up.Used, up.Last, up.Stale));
        var lateHigher = Apply(Read("s1", 1, 100, 0, 0, "c1"), Read("s1", 3, 110, 0, 0, "c1"), Read("s1", 2, 130, 0, 0, "c1"));
        Assert.Equal((130L, 130L, 3L, UsageStep.Added), (lateHigher.Used!.Sent, lateHigher.Seen!.Sent, lateHigher.Sequence!.Value, lateHigher.Last));
    }

    [Fact]
    public void A_reading_sent_again_changes_nothing()
    {
        var once = Apply(Read("s1", 1, 100, 40, 5, "c1"), Read("s1", 2, 120, 50, 9, "c1"));
        var twice = UsageLedger.Apply(once, Read("s1", 2, 120, 50, 9, "c1"));
        Assert.Equal((once.Used, once.Seen, once.Conversations, 1, UsageStep.Repeat), (twice.Used, twice.Seen, twice.Conversations, twice.Repeats, twice.Last));
        Assert.Equal(new TokenUse(120, 50, 9), twice.Used);

        // The same totals read anew (a later reading, nothing used since) add nothing either, and aren't a repeat.
        var again = UsageLedger.Apply(once, Read("s1", 3, 120, 50, 9, "c1"));
        Assert.Equal((new TokenUse(120, 50, 9), 0, UsageStep.Unchanged, 3L), (again.Used, again.Repeats, again.Last, again.Sequence!.Value));

        // Even a reading that says the conversation began again is counted once, however often it is sent.
        var reset = UsageLedger.Apply(once, Read("s1", 3, 30, conversation: "c2"));
        var resent = UsageLedger.Apply(reset, Read("s1", 3, 30, conversation: "c2"));
        Assert.Equal((150L, 2, 1, 1), (resent.Used!.Sent, resent.Conversations, resent.Resets.Count, resent.Repeats));

        // Positive control: the next reading on does add.
        Assert.Equal(new TokenUse(140, 50, 12), UsageLedger.Apply(twice, Read("s1", 3, 140, 50, 12, "c1")).Used);
    }

    [Fact]
    public void A_proven_new_conversation_is_counted_from_nothing_and_noted_as_a_reset()
    {
        // The provider names another conversation.
        var named = Apply(Read("s1", 1, 4_000, 3_000, 350, "c1"), Read("s1", 2, 700, 0, 50, "c2"));
        Assert.Equal((new TokenUse(4_700, 3_000, 400), new TokenUse(700, 0, 50), "c2", 2, UsageStep.Reset), (named.Used, named.Seen, named.Conversation, named.Conversations, named.Last));
        Assert.Equal(new UsageReset(2, T0.AddMinutes(2), UsageReset.OtherConversation, "c1", "c2", new TokenUse(4_000, 3_000, 350)), Assert.Single(named.Resets));

        // The provider says it began again, with no name to go by: also proven. Even when the new total is higher than the old.
        var said = Apply(Read("s1", 1, 100), Read("s1", 2, 150, restarted: true));
        Assert.Equal((250L, 2, UsageReset.SaidSo), (said.Used!.Sent, said.Conversations, said.Resets[0].Why));

        // The new conversation then goes on from its own totals.
        Assert.Equal(new TokenUse(5_000, 3_000, 420), UsageLedger.Apply(named, Read("s1", 3, 1_000, 0, 70, "c2")).Used);

        // A reading of the conversation left behind, arriving after: of one that is over, and not counted again.
        var behind = UsageLedger.Apply(named, Read("s1", 1, 4_000, 3_000, 350, "c1"));
        Assert.Equal((named.Used, 2, 1, UsageStep.Stale), (behind.Used, behind.Conversations, behind.Resets.Count, behind.Last));

        // Controls: the same lower totals under the same name are a stale reading; under no name they are not proven
        // either way, so nothing is counted and they are kept apart as an estimate until something settles it.
        var same = Apply(Read("s1", 1, 4_000, 3_000, 350, "c1"), Read("s1", 2, 700, 0, 50, "c1"));
        Assert.Equal((new TokenUse(4_000, 3_000, 350), 1, 0), (same.Used, same.Conversations, same.Resets.Count));
        var unnamed = Apply(Read("s1", 1, 4_000, 3_000, 350), Read("s1", 2, 700, 0, 50));
        Assert.Equal((new TokenUse(4_000, 3_000, 350), 1, 0, new TokenUse(700, 0, 50), 1, UsageStep.Unexplained), (unnamed.Used, unnamed.Conversations, unnamed.Resets.Count, unnamed.Suspected, unnamed.Unexplained, unnamed.Last));
        // A reading that carries on from the old totals settles it as a stale one: the estimate goes.
        var settled = UsageLedger.Apply(unnamed, Read("s1", 3, 4_100, 3_000, 360));
        Assert.Equal((new TokenUse(4_100, 3_000, 360), (TokenUse?)null), (settled.Used, settled.Suspected));
        // And a provider that then says it did begin again makes it a reset, counted in full.
        var proven = UsageLedger.Apply(unnamed, Read("s1", 3, 900, 0, 60, restarted: true));
        Assert.Equal((new TokenUse(4_900, 3_000, 410), (TokenUse?)null, 2), (proven.Used, proven.Suspected, proven.Conversations));
    }

    [Fact]
    public void The_leads_offset_is_kept_whatever_becomes_of_its_conversation()
    {
        // The lead had a conversation before the run: what it had used by the first reading isn't the run's.
        var lead = Apply(Read("lead", 1, 50_000, 40_000, 2_000, "L1", lead: true));
        Assert.Equal((TokenUse.None, new TokenUse(50_000, 40_000, 2_000), UsageStep.First), (lead.Used, lead.Offset, lead.Last));

        lead = UsageLedger.Apply(lead, Read("lead", 2, 58_000, 46_000, 2_500, "L1", lead: true));
        Assert.Equal((new TokenUse(8_000, 6_000, 500), new TokenUse(50_000, 40_000, 2_000)), (lead.Used, lead.Offset));

        // A stale reading from before the run's first doesn't move where counting started, and isn't billed.
        lead = UsageLedger.Apply(lead, Read("lead", 0, 49_000, 39_000, 1_900, "L1", lead: true));
        Assert.Equal((new TokenUse(8_000, 6_000, 500), new TokenUse(50_000, 40_000, 2_000)), (lead.Used, lead.Offset));

        // Its conversation begins again during the run: the new one is the run's from nothing, and the offset stays.
        lead = UsageLedger.Apply(lead, Read("lead", 3, 1_000, 0, 100, "L2", lead: true));
        Assert.Equal((new TokenUse(9_000, 6_000, 600), new TokenUse(50_000, 40_000, 2_000), 2), (lead.Used, lead.Offset, lead.Conversations));

        // Control: a worker's session is the run's from its first word, with no offset.
        var worker = Apply(Read("s1", 1, 50_000, 40_000, 2_000));
        Assert.Equal((new TokenUse(50_000, 40_000, 2_000), (TokenUse?)null), (worker.Used, worker.Offset));
    }

    [Fact]
    public void A_session_whose_provider_doesnt_say_is_missing_and_never_nothing()
    {
        IReadOnlyList<SessionUsage> kept = [];
        kept = UsageLedger.Record(kept, Read("lead", 1, 50_000, 40_000, 2_000, lead: true));
        kept = UsageLedger.Record(kept, Read("lead", 2, 58_000, 46_000, 2_500, lead: true));
        kept = UsageLedger.Record(kept, Read("s1", 3, 4_000, 3_000, 350));
        kept = UsageLedger.Record(kept, new UsageReading("s2", 4, T0, null, Role: "Reviewer", Agent: "Grok"));   // read, and its provider doesn't say
        Assert.Equal(["lead", "s1", "s2"], kept.Select(s => s.Session));
        Assert.Equal(((TokenUse?)null, (TokenUse?)null, UsageStep.Unmetered, 0), (kept[2].Used, kept[2].Seen, kept[2].Last, kept[2].Conversations));

        // s3 worked for the run and was never read at all: missing too.
        var report = UsageLedger.Report(kept, ["s1", "s2", "s3"]);
        Assert.Equal((new TokenUse(12_000, 9_000, 850), 2, (TokenUse?)null, 0), (report.Actual, report.Counted, report.Estimated, report.EstimatedSessions));
        Assert.Equal(["s2", "s3"], report.Missing);
        Assert.Equal(new TokenUse(50_000, 40_000, 2_000), report.LeadOffset);
        // Cached input is part of what was sent, and told apart from it.
        Assert.Equal((12_000L, 9_000L, 3_000L, 12_850L), (report.Actual!.Sent, report.Actual.Cached, report.Actual.Fresh, report.Actual.Total));

        var words = report.Words();
        Assert.Contains("12,850 tokens counted in 2 sessions", words);
        Assert.Contains("12,000 sent to the models (9,000 of them read from cache, 3,000 sent afresh) and 850 written by them", words);
        Assert.Contains("2 sessions aren't counted, whose agent doesn't say: what they used is unknown, not nothing", words);
        Assert.Contains("The lead's session is counted from when the run began", words);
        Assert.Contains("What it cost isn't worked out", words);
        Assert.Contains("holds no provider to a limit on spending", words);
        Assert.DoesNotMatch(@"[$€£]|\b(USD|dollars?|budget of|cap of)\b", words);   // no money, and no cap that nothing enforces

        // A run where nothing is counted is not a run that used nothing.
        var none = UsageLedger.Report([kept[2]], ["s2"]);
        Assert.Equal(((TokenUse?)null, 0, 1), (none.Actual, none.Counted, none.Missing.Count));
        Assert.Contains("not known to LlamaTree", none.Words());
        Assert.DoesNotContain("0 tokens", none.Words());

        // An estimate is told apart from both: not in what is counted, and not missing.
        var unsure = UsageLedger.Report([Apply(Read("s1", 1, 4_000, 3_000, 350), Read("s1", 2, 700, 0, 50))], ["s1"]);
        Assert.Equal((new TokenUse(4_000, 3_000, 350), new TokenUse(700, 0, 50), 1, 0), (unsure.Actual, unsure.Estimated, unsure.EstimatedSessions, unsure.Missing.Count));
        Assert.Contains("Perhaps 750 more, in 1 session", unsure.Words());

        // Control: once its provider does say, the session is counted and no longer missing; a reading without totals after that takes nothing away.
        kept = UsageLedger.Record(kept, new UsageReading("s2", 5, T0, new TokenUse(900, 100, 40), Role: "Reviewer", Agent: "Grok"));
        kept = UsageLedger.Record(kept, new UsageReading("s2", 6, T0, null));
        Assert.Equal((new TokenUse(900, 100, 40), "Reviewer", "Grok"), (kept[2].Used, kept[2].Role, kept[2].Agent));
        Assert.Equal((new TokenUse(12_900, 9_100, 890), 3), (UsageLedger.Report(kept, ["s1", "s2"]).Actual, UsageLedger.Report(kept, ["s1", "s2"]).Counted));

        Assert.Throws<ArgumentException>(() => UsageLedger.Apply(kept[0], Read("s1", 9, 1)));   // one session's reading is never counted for another
    }

    [Fact]
    public void What_is_kept_for_a_session_survives_being_saved_and_read_back()
    {
        var kept = Apply(Read("lead", 1, 50_000, 40_000, 2_000, "L1", lead: true), Read("lead", 2, 58_000, 46_000, 2_500, "L1", lead: true), Read("lead", 3, 1_000, 0, 100, "L2", lead: true));
        var back = JsonSerializer.Deserialize<SessionUsage>(JsonSerializer.Serialize(kept, EngineeringRun.Json), EngineeringRun.Json)!;
        Assert.Equal((kept.Used, kept.Offset, kept.Seen, kept.Conversation, kept.Sequence, kept.Conversations, kept.Lead), (back.Used, back.Offset, back.Seen, back.Conversation, back.Sequence, back.Conversations, back.Lead));
        Assert.Equal(kept.Resets, back.Resets);
        // And counting goes on from what was read back exactly as from what was kept.
        Assert.Equal(UsageLedger.Apply(kept, Read("lead", 4, 1_500, 0, 150, "L2", lead: true)).Used, UsageLedger.Apply(back, Read("lead", 4, 1_500, 0, 150, "L2", lead: true)).Used);

        var check = new CheckInvocation(CheckPurpose.Diagnostic, "tests", "abc", T0, 1_500, 2_000, 400, "database", CheckOutcome.Failed);
        Assert.Equal(check, JsonSerializer.Deserialize<CheckInvocation>(JsonSerializer.Serialize(check, EngineeringRun.Json), EngineeringRun.Json));
    }

    // ---- counts and times ----

    /// <summary>
    /// A run with one writer whose session was kept for two tasks, two reviewers each in a session of their own, and
    /// the app's own combining and checking. Times in minutes after T0.
    /// </summary>
    internal static EngineeringRun TeamRun()
    {
        static EngineeringTask Task(string id, string kind, double ready) => new() { Id = id, Key = id, Title = id, Kind = kind, Status = WorkStatus.Accepted, ReadyAt = T0.AddMinutes(ready) };
        static EngineeringAttempt Go(string id, string task, string worker, string? role, string? session, double reserved, double? started, double? submitted, string status = AttemptStatus.Accepted) => new()
        {
            AttemptId = id, TaskId = task, WorkerId = worker, RoleId = role, SessionId = session, ReservedAt = T0.AddMinutes(reserved),
            StartedAt = started is { } s ? T0.AddMinutes(s) : null, SubmittedAt = submitted is { } e ? T0.AddMinutes(e) : null, Status = status,
        };
        return new EngineeringRun
        {
            RunId = "run", LeadSessionId = "lead", BaseCommit = "base", StartedAt = T0, EndedAt = T0.AddMinutes(40), PlanRevision = 1,
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true, Max = 2 }],
            Tasks = [Task("t1", TaskKind.Implementation, 0), Task("t2", TaskKind.Implementation, 10), Task("int", TaskKind.Integration, 20), Task("ver", TaskKind.Verification, 21), Task("r1", TaskKind.Review, 22), Task("r2", TaskKind.Review, 22)],
            Attempts =
            [
                Go("a1", "t1", "w1", "writer", "s1", 1, 2, 10),
                Go("a2", "t2", "w1", "writer", "s1", 10.5, 11, 20),     // the same session, given its next task
                Go("h1", "int", EngineeringScheduler.Host, null, null, 20, 20, null),
                Go("h2", "ver", EngineeringScheduler.Host, null, null, 21, 21, null),
                Go("a3", "r1", "w2", "reviewer", "s2", 23, 24, 34),
                Go("a4", "r2", "w3", "reviewer", "s3", 24, 25, 39),
            ],
        };
    }

    [Fact]
    public void A_session_kept_for_two_tasks_is_one_session_and_two_goes()
    {
        var m = RunTimings.Of(TeamRun(), T0.AddHours(5));   // over at 40 minutes: later "now" changes nothing
        Assert.Equal([new SessionCount("s1", "writer", 2), new SessionCount("s2", "reviewer", 1), new SessionCount("s3", "reviewer", 1)], m.Sessions);
        Assert.Equal((4, 0, 2, 0, 0, 0), (m.Attempts, m.AttemptsWithoutSession, m.HostAttempts, m.Retries, m.RepairRounds, m.RepairAttempts));

        // Ready to given out: 1 + 0.5 + 1 + 2 minutes. At work: 8 + 9 + 10 + 14.
        Assert.Equal((TimeSpan.FromMinutes(4.5), 4, 0), (m.Queue, m.QueueKnown, m.QueueUnknown));
        Assert.Equal((TimeSpan.FromMinutes(41), 0, TimeSpan.Zero), (m.Active, m.ActiveUnknown, m.WaitingForPerson));
        // The two reviews went on side by side, so the work added up is more than the time on the clock.
        Assert.Equal(TimeSpan.FromMinutes(40), m.Elapsed);
        Assert.True(m.Accumulated > m.Elapsed);
        Assert.Equal(TimeSpan.FromMinutes(41), m.Accumulated);

        // Control: the same goes in sessions of their own are four sessions.
        var fresh = TeamRun();
        fresh.Attempts[1].SessionId = "s1b";
        Assert.Equal(4, RunTimings.Of(fresh, T0.AddHours(5)).Sessions.Count);

        // A go that was never given a session is a go and not a session.
        fresh.Attempts.Add(new EngineeringAttempt { AttemptId = "a5", TaskId = "t2", WorkerId = "w4", RoleId = "writer", ReservedAt = T0.AddMinutes(12), Status = AttemptStatus.Failed });
        var more = RunTimings.Of(fresh, T0.AddHours(5));
        Assert.Equal((4, 5, 1), (more.Sessions.Count, more.Attempts, more.AttemptsWithoutSession));
    }

    [Fact]
    public void Waiting_for_the_person_is_not_work_and_what_isnt_kept_is_said_to_be_unknown()
    {
        var run = TeamRun();
        run.EndedAt = null;
        // The writer asked at 4 minutes and was answered at 7: three minutes of its first task were waiting.
        run.Questions.Add(new EngineeringQuestion { QuestionId = "q1", AttemptId = "a1", Text = "Which?", Status = EngineeringQuestion.Answered, AskedAt = T0.AddMinutes(4), AnsweredAt = T0.AddMinutes(7) });
        var m = RunTimings.Of(run, T0.AddMinutes(40));
        Assert.Equal((TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(38)), (m.WaitingForPerson, m.Active));

        // A reviewer still at it, waiting on an open question since 30 minutes: measured to the time handed in.
        (run.Attempts[5].SubmittedAt, run.Attempts[5].Status) = (null, AttemptStatus.Blocked);
        run.Questions.Add(new EngineeringQuestion { QuestionId = "q2", AttemptId = "a4", Text = "And this?", AskedAt = T0.AddMinutes(30) });
        var at45 = RunTimings.Of(run, T0.AddMinutes(45));
        Assert.Equal((TimeSpan.FromMinutes(3 + 15), TimeSpan.FromMinutes(5 + 9 + 10 + 5), TimeSpan.FromMinutes(45)), (at45.WaitingForPerson, at45.Active, at45.Elapsed));
        Assert.Equal(TimeSpan.FromMinutes(3 + 30), RunTimings.Of(run, T0.AddMinutes(60)).WaitingForPerson);   // the same run, a later time handed in
        Assert.Equal(at45.Active, RunTimings.Of(run, T0.AddMinutes(60)).Active);                              // waiting longer isn't working longer

        // The second task failed and was given out again: it is ready anew, so how long its first go queued is no longer kept.
        run.Attempts[1].Status = AttemptStatus.Failed;
        run.Attempts[1].SubmittedAt = null;
        run.Tasks[1].ReadyAt = T0.AddMinutes(15);
        run.Attempts.Add(new EngineeringAttempt { AttemptId = "a5", TaskId = "t2", Number = 2, WorkerId = "w1", RoleId = "writer", SessionId = "s4", ReservedAt = T0.AddMinutes(17), StartedAt = T0.AddMinutes(18), SubmittedAt = T0.AddMinutes(20), Status = AttemptStatus.Accepted });
        var again = RunTimings.Of(run, T0.AddMinutes(45));
        Assert.Equal((5, 1, 4, 1, 1), (again.Attempts, again.Retries, again.QueueKnown, again.QueueUnknown, again.ActiveUnknown));
        Assert.Equal(TimeSpan.FromMinutes(1 + 2 + 1 + 2), again.Queue);
        Assert.Equal(TimeSpan.FromMinutes(5 + 2 + 10 + 5), again.Active);   // the failed go's work isn't guessed at
        Assert.Contains(again.CannotTell, c => c.StartsWith("How long 1 of 5 goes stood ready"));
        Assert.Contains(again.CannotTell, c => c.StartsWith("How long 1 go that ended without handing in worked"));
        Assert.DoesNotContain(RunTimings.Of(TeamRun(), T0).CannotTell, c => c.Contains("stood ready") || c.Contains("ended without handing in"));   // control: said only when it is so

        // A task that is ready now and not given out has queued up to the time handed in.
        run.Tasks.Add(new EngineeringTask { Id = "t3", Kind = TaskKind.Implementation, Status = WorkStatus.Ready, ReadyAt = T0.AddMinutes(41) });
        Assert.Equal(TimeSpan.FromMinutes(4), RunTimings.Of(run, T0.AddMinutes(45)).QueuedNow);

        // A run kept before its start was noted has no elapsed time, rather than one from nowhere.
        run.StartedAt = null;
        Assert.Null(RunTimings.Of(run, T0.AddMinutes(45)).Elapsed);
    }

    [Fact]
    public void Each_go_at_the_checks_is_counted_with_what_it_was_for_as_far_as_the_run_says()
    {
        static List<StepEvidence> Steps(params long[] ms) => [.. ms.Select((d, i) => new StepEvidence { Step = i, Ran = true, DurationMs = d })];
        var run = TeamRun();
        (run.FixRound, run.Tasks[0].Kind) = (1, TaskKind.Fix);
        run.Preflight = new EngineeringPreflight
        {
            At = T0.AddMinutes(1),
            Checks =
            [
                new PreflightCheck { ProfileId = "tests", Outcome = CheckOutcome.Passed, Steps = Steps(20_000, 40_000), Broke = "src/A.cs" },
                new PreflightCheck { ProfileId = "lint", Unavailable = "LlamaTree couldn't write the files out." },   // never ran: not a go
            ],
        };
        run.Evidence =
        [
            // The candidate failed and was compared with the starting commit inside the same go: 100 s in all, 30 s of it the candidate's own steps.
            new EngineeringEvidence { EvidenceId = "e1", ProfileId = "tests", CandidateCommit = "c1", AttemptId = "h2", Outcome = CheckOutcome.Failed, DurationMs = 100_000, Steps = Steps(10_000, 20_000), BaselineCommit = "base", At = T0.AddMinutes(21) },
            // The mended candidate passed, and two files were broken in copies of it.
            new EngineeringEvidence { EvidenceId = "e2", ProfileId = "tests", CandidateCommit = "c2", AttemptId = "h2", Outcome = CheckOutcome.Passed, DurationMs = 35_000, Steps = Steps(10_000, 20_000), Broke = "src/A.cs, then src/B.cs", At = T0.AddMinutes(30),
                // Each try is kept as one of its own, and it is those that are counted (not the names in the line above, which a file's own name could split).
                Probes = [new EngineeringProbe { Number = 1, File = "src/A.cs", Commit = "c2", At = T0.AddMinutes(31) }, new EngineeringProbe { Number = 2, File = "src/B.cs", Commit = "c2", At = T0.AddMinutes(32) }] },
            new EngineeringEvidence { EvidenceId = "e3", ProfileId = "tests", CandidateCommit = "l1", AttemptId = "landing:L1", Outcome = CheckOutcome.Passed, DurationMs = 31_000, Steps = Steps(30_000), At = T0.AddMinutes(38) },
            new EngineeringEvidence { EvidenceId = "e4", ProfileId = "tests", CandidateCommit = "c0", Outcome = CheckOutcome.Passed, DurationMs = 9_000, At = T0.AddMinutes(5) },   // kept before a go was noted
        ];

        var m = RunTimings.Of(run, T0.AddHours(1));
        Assert.Equal((1, 2, 1, 1, 3, 1), (m.ChecksFor(CheckPurpose.Baseline), m.ChecksFor(CheckPurpose.Candidate), m.ChecksFor(CheckPurpose.Comparison), m.ChecksFor(CheckPurpose.Landing), m.ChecksFor(CheckPurpose.Probe), m.ChecksFor(CheckPurpose.Unknown)));
        Assert.Equal(9, m.Checks.Count);
        Assert.Equal((0, 0), (m.ChecksFor(CheckPurpose.Diagnostic), m.ChecksFor(CheckPurpose.Target)));   // not told apart yet, and said so below
        Assert.Equal(("base", 60_000L, CheckOutcome.Passed), (m.Checks[0].Commit, m.Checks[0].RunMs, m.Checks[0].Outcome));

        // The steps' own time is compute; the go's elapsed time (waits and the comparison in it) is kept beside it, not added in.
        var failed = m.Checks.Single(c => c.EvidenceId == "e1" && c.Purpose == CheckPurpose.Candidate);
        Assert.Equal((30_000L, 100_000L), (failed.RunMs, failed.ElapsedMs));
        Assert.Equal(TimeSpan.FromSeconds(60 + 30 + 30 + 30), m.CheckCompute);
        Assert.Equal(5, m.ChecksUntimed);   // the comparison, three probes, and the evidence with no steps
        Assert.Equal(m.Active + m.CheckCompute, m.Accumulated);
        Assert.Equal((1, 1), (m.RepairRounds, m.RepairAttempts));

        // Waiting for a shared resource isn't kept by any go today: unknown, which is not none.
        Assert.Null(m.WaitingForResource);
        Assert.Contains(m.CannotTell, c => c.StartsWith("How long the checks waited for a shared resource"));
        Assert.Contains(m.CannotTell, c => c.Contains("(diagnostic)") && c.Contains("(target)"));
        Assert.Contains(m.CannotTell, c => c.StartsWith("What 5 of 9 goes at the checks took"));

        // Control: with the goes kept one by one, as the run will keep them, every purpose and the waiting are told.
        List<CheckInvocation> kept =
        [
            new(CheckPurpose.Baseline, "tests", "base", T0, 60_000, 61_000, 0),
            new(CheckPurpose.Candidate, "tests", "c1", T0, 30_000, 45_000, 12_000, "database", CheckOutcome.Failed),
            new(CheckPurpose.Comparison, "tests", "base", T0, 50_000, 51_000, 0),
            new(CheckPurpose.Diagnostic, "tests", "c1", T0, 30_000, 34_000, 3_000, "database", CheckOutcome.Failed),
            new(CheckPurpose.Probe, "tests", "c2", T0, 8_000, 9_000, 0),
            new(CheckPurpose.Target, "tests", "tip", T0, 30_000, 31_000, 0),
            new(CheckPurpose.Landing, "tests", "l1", T0, 30_000, 31_000, 0),
        ];
        var told = RunTimings.Of(run, T0.AddHours(1), kept);
        Assert.All(CheckPurpose.All, p => Assert.Equal(1, told.ChecksFor(p)));
        Assert.Equal((TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(238), 0), (told.WaitingForResource, told.CheckCompute, told.ChecksUntimed));
        Assert.DoesNotContain(told.CannotTell, c => c.Contains("shared resource") || c.Contains("(diagnostic)") || c.Contains("goes at the checks took"));
    }
}
