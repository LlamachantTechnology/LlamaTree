using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Sessions;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// What a run's sessions used and what its checks took, as the run itself comes to keep them: read by what carries
/// out its work, recorded through its own coordinator, and run by its own runner. Nothing here waits for time to
/// pass: where two things must overlap, one is held at a barrier until the other is done.
/// </summary>
public class EngineeringUsageRunTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task A_reading_begun_first_and_finished_last_adds_nothing_a_new_conversation_adds_and_a_session_that_doesnt_say_stays_unknown()
    {
        using var data = new TempFolder();
        var sessions = new EngineeringDispatchTests.Sessions();
        await using var coordinator = new EngineeringCoordinator(EngineeringMeasurementTests.TeamRun(), new EngineeringScheduler(), save: _ => Task.CompletedTask);
        var dispatch = new EngineeringDispatch(coordinator, sessions, new GitWorkspaces(), new TeamSnapshots(), new CheckRunner(new EngineeringStore(data.Path)));
        SessionUsage Of(string session) => coordinator.Run.Ledger.Single(u => u.Session == session);

        // The writer's agent (s1) says what it used and names its conversation; the reviewers' agents (s2, s3) and the lead's don't say.
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var (reads, conversation, total) = (0, "c1", 120L);
        sessions.ConversationOf = id => id == "s1" ? conversation : null;
        sessions.UsedBy = id =>
        {
            if (id != "s1") return null;
            // The first read of the transcript is slow: it saw 100, and is held here until a later read has come and gone.
            if (Interlocked.Increment(ref reads) != 1) return new TokenUse(Volatile.Read(ref total), 0, 0);
            entered.Set();
            release.Wait();
            return new TokenUse(100, 0, 0);
        };

        var slow = dispatch.TallyAsync();
        entered.Wait();
        await dispatch.TallyAsync();   // begun after, finished before: 120
        Assert.Equal((120L, "c1", 1, UsageStep.First), (Of("s1").Used!.Sent, Of("s1").Conversation, Of("s1").Conversations, Of("s1").Last));
        release.Set();
        await slow;
        // The reading that was begun first arrived last, with the lower total. By its number it is the earlier one: nothing is added, and nothing lowered.
        Assert.Equal((120L, 120L, 1, UsageStep.Stale, 0), (Of("s1").Used!.Sent, Of("s1").Seen!.Sent, Of("s1").Stale, Of("s1").Last, Of("s1").Resets.Count));
        Assert.Equal(2, Volatile.Read(ref reads));   // control: both reads were made

        // The sessions whose agents don't say are kept as taking part with nothing counted, and reading them again records nothing more.
        Assert.Equal(["lead", "s1", "s2", "s3"], coordinator.Run.Ledger.Select(u => u.Session).Order());
        Assert.All(new[] { "lead", "s2", "s3" }, id => Assert.Null(Of(id).Used));
        var version = coordinator.Run.Version;
        await dispatch.TallyAsync();
        Assert.Equal((version, 120L), (coordinator.Run.Version, Of("s1").Used!.Sent));   // nothing new was read: nothing is saved

        // Control: the conversation goes on, and what is new is added.
        Volatile.Write(ref total, 150);
        await dispatch.TallyAsync();
        Assert.Equal((150L, UsageStep.Added), (Of("s1").Used!.Sent, Of("s1").Last));
        // The agent names another conversation in the same session (it was restarted): counted from nothing, on top.
        (conversation, total) = ("c2", 30);
        await dispatch.TallyAsync();
        Assert.Equal((180L, 2, "c2", UsageReset.OtherConversation), (Of("s1").Used!.Sent, Of("s1").Conversations, Of("s1").Conversation, Assert.Single(Of("s1").Resets).Why));

        // The window, the record and the numbers agree: three sessions and four goes, one session counted, the other two and the lead's unknown.
        var run = coordinator.Run;
        var numbers = EngineeringBoard.Summary(run, T0.AddHours(1));
        Assert.Equal((3, 4, 180L, 1, 3, 1), (numbers["sessions"]!.GetValue<int>(), numbers["attempts"]!.GetValue<int>(), numbers["tokens"]!["total"]!.GetValue<long>(), numbers["tokens"]!["sessions"]!.GetValue<int>(),
            numbers["tokens"]!["notCounted"]!.GetValue<int>(), numbers["tokens"]!["conversationsBegunAgain"]!.GetValue<int>()));
        Assert.Contains("3 sessions aren't counted, whose agent doesn't say: what they used is unknown, not nothing.", numbers["usage"]!.GetValue<string>());
        Assert.Equal(numbers["tokens"]!.ToJsonString(), EngineeringRecord.Build(run, _ => null, T0.AddHours(1))["numbers"]!["tokens"]!.ToJsonString());
        Assert.Equal(numbers["tokens"]!.ToJsonString(), EngineeringBoard.Page(run)["summary"]!["tokens"]!.ToJsonString());
    }

    [Fact]
    public async Task Each_go_the_runner_makes_says_what_it_was_for_and_how_long_it_waited_for_something_shared()
    {
        using var repo = new TempRepo();
        using var data = new TempFolder();
        // The starting commit's check ends well; the work's doesn't, so a go on it is compared with the start.
        repo.Commit(("a.txt", "4\n"), ("rule.cmd", "@echo off\r\nexit /b 0\r\n"), ("rule.sh", "exit 0\n"));
        var start = repo.Git("rev-parse", "HEAD").Trim();
        repo.Commit(("a.txt", "5\n"), ("rule.cmd", "@echo off\r\nexit /b 1\r\n"), ("rule.sh", "exit 1\n"));
        var work = repo.Git("rev-parse", "HEAD").Trim();
        var shared = "Shared DB " + Guid.NewGuid().ToString("N")[..8];
        var profile = new CheckProfile
        {
            Id = "rule", Name = "Rule", Resources = [" " + shared + " "],
            Steps = [OperatingSystem.IsWindows() ? new CheckStep { Executable = "cmd", Arguments = ["/d", "/c", ".\\rule.cmd"] } : new CheckStep { Executable = "sh", Arguments = ["rule.sh"] }],
        };
        var run = new EngineeringRun { RunId = "run", RepoIdentity = repo.Root, BaseCommit = start, PlanRevision = 1, Checks = [profile] };
        var runner = new CheckRunner(new EngineeringStore(data.Path));

        // Nobody said what it is for: it isn't known, and it is not guessed at. Nothing else had the database: it waited for nothing, which is 0 and not unknown.
        var unsaid = await runner.RunAsync(repo.Root, run, profile, work, start);
        Assert.NotEqual(CheckOutcome.Passed, unsaid.Outcome);
        Assert.Equal((CheckPurpose.Unknown, 0L, null), (unsaid.Purpose, unsaid.WaitedMs, unsaid.WaitedFor));
        Assert.Equal(start, unsaid.BaselineCommit);   // control: the comparison was made

        // For a candidate: the go its result rests on, the comparison inside it, and a copy with a file broken, each told apart.
        CheckRunner.Asked asked;
        using (asked = CheckRunner.Begin(CheckPurpose.Candidate))
        {
            var e = await runner.RunAsync(repo.Root, run, profile, work, start);
            await runner.RunAsync(repo.Root, run, profile, start, everyStep: true, origin: false);
            Assert.Equal(CheckPurpose.Candidate, e.Purpose);
            Assert.Equal([(CheckPurpose.Candidate, work, e.EvidenceId), (CheckPurpose.Comparison, start, e.EvidenceId), (CheckPurpose.Probe, start, (string?)null)], asked.Goes.Select(g => (g.Purpose, g.Commit, g.EvidenceId)));
            Assert.All(asked.Goes, g => Assert.Equal((0L, (string?)null, "rule", true, true), (g.WaitedMs, g.WaitedFor, g.ProfileId, g.RunMs != null, g.ElapsedMs >= g.RunMs)));
            Assert.Equal(CheckOutcome.Failed, asked.Goes[0].Outcome);   // what the go itself came to, before it was compared with anything
        }
        // To land: the branch as it stands, then what would land (compared with it), then a copy with a file broken.
        using (asked = CheckRunner.Begin(CheckPurpose.Landing, CheckPurpose.Target))
        {
            await runner.RunAsync(repo.Root, run, profile, start, everyStep: true, origin: false);
            await runner.RunAsync(repo.Root, run, profile, work, start);
            await runner.RunAsync(repo.Root, run, profile, start, everyStep: true, origin: false);
            Assert.Equal([CheckPurpose.Target, CheckPurpose.Landing, CheckPurpose.Comparison, CheckPurpose.Probe], asked.Goes.Select(g => g.Purpose));
        }
        // On the starting commit: the commit as it is, and any other tree is a copy of it with a file broken.
        using (asked = CheckRunner.Begin(CheckPurpose.Baseline, CheckPurpose.Baseline, start))
        {
            await runner.RunAsync(repo.Root, run, profile, work, everyStep: true, origin: false);
            await runner.RunAsync(repo.Root, run, profile, start, everyStep: true, origin: false);
            Assert.Equal([CheckPurpose.Probe, CheckPurpose.Baseline], asked.Goes.Select(g => g.Purpose));
        }
        Assert.Equal(CheckPurpose.Unknown, (await runner.RunAsync(repo.Root, run, profile, start)).Purpose);   // said for those goes only

        // Something else has the database: the go waits for it, and keeps that it did and what for, by the name the person gave it.
        var held = await CheckLeases.AcquireAsync([shared], default);
        var waiting = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Waiting = name => waiting.TrySetResult(name);
        Task<EngineeringEvidence> going;
        using (asked = CheckRunner.Begin(CheckPurpose.Candidate)) going = runner.RunAsync(repo.Root, run, profile, start, start);
        Assert.Equal(CheckLeases.KeyOf(shared), await waiting.Task.WaitAsync(TimeSpan.FromMinutes(1)));
        Assert.False(going.IsCompleted);
        held.Dispose();
        var waited = await going;
        Assert.Equal((CheckPurpose.Candidate, shared, true), (waited.Purpose, waited.WaitedFor, waited.WaitedMs >= 0));
        var go = Assert.Single(asked.Goes);
        Assert.Equal((shared, waited.WaitedMs, waited.EvidenceId), (go.WaitedFor, go.WaitedMs, go.EvidenceId));
        Assert.Contains("waited", runner.Store.ReadArtifact(run.RunId, waited.LogRef!));

        // Kept with the run, the numbers tell a go for the candidate from one on the branch and one made again to see, and give the wait as known.
        run.CheckGoes = [.. asked.Goes, new CheckInvocation(CheckPurpose.Target, "rule", start, T0, 1_000, 1_100, 0), new CheckInvocation(CheckPurpose.Diagnostic, "rule", work, T0, 1_000, 1_100, 0), new CheckInvocation(CheckPurpose.Landing, "rule", work, T0, 1_000, 1_100, 0)];
        var numbers = EngineeringBoard.Summary(run, T0);
        Assert.Equal((1, 1, 1, 1, 0, 4, 2), (numbers["checks"]![CheckPurpose.Candidate]!.GetValue<int>(), numbers["checks"]![CheckPurpose.Target]!.GetValue<int>(), numbers["checks"]![CheckPurpose.Diagnostic]!.GetValue<int>(),
            numbers["checks"]![CheckPurpose.Landing]!.GetValue<int>(), numbers["checks"]![CheckPurpose.Unknown]!.GetValue<int>(), numbers["checkGoes"]!.GetValue<int>(), numbers["checkRuns"]!.GetValue<int>()));
        Assert.Equal(JsonValueKind.Number, numbers["waits"]!["forSomethingShared"]!.GetValueKind());
        // One go that didn't keep its wait leaves it known only for the others, and that is said; none keeping it is unknown, never 0.
        run.CheckGoes.Add(new CheckInvocation(CheckPurpose.Probe, "rule", work, null, null));
        Assert.Contains(RunTimings.Of(run, T0).CannotTell, c => c.StartsWith("How long 1 of 5 goes at the checks waited for a shared resource"));
        run.CheckGoes = [new CheckInvocation(CheckPurpose.Probe, "rule", work, null, null)];
        Assert.Equal(EngineeringBoard.Unknown, EngineeringBoard.Summary(run, T0)["waits"]!["forSomethingShared"]!.GetValue<string>());
    }

    [Fact]
    public void A_run_kept_in_the_format_before_keeps_what_it_counted_and_shows_as_unknown_what_it_never_noted()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        var run = EngineeringMeasurementTests.TeamRun();
        run.Evidence = [new EngineeringEvidence { EvidenceId = "e1", ProfileId = "tests", CandidateCommit = "c1", AttemptId = "h2", Outcome = CheckOutcome.Passed, DurationMs = 31_000, At = T0.AddMinutes(21) }];
        // As a LlamaTree writing format 3 kept it: what each session used as one total and the totals last read, and none of what format 4 adds.
        var node = JsonSerializer.SerializeToNode(run, EngineeringRun.Json)!.AsObject();
        node["schemaVersion"] = 3;
        foreach (var added in new[] { "ledger", "checkGoes", "decisionWaits", "decisions" }) Assert.True(node.Remove(added), added);
        node["usage"] = new JsonArray(
            new JsonObject { ["session"] = "lead", ["role"] = "Lead", ["lead"] = true, ["sent"] = 8_000, ["cached"] = 6_000, ["written"] = 500, ["seenSent"] = 58_000, ["seenCached"] = 46_000, ["seenWritten"] = 2_500, ["at"] = T0.AddMinutes(30) },
            new JsonObject { ["session"] = "s1", ["role"] = "Writer", ["agent"] = "Codex", ["lead"] = false, ["sent"] = 4_700, ["cached"] = 3_000, ["written"] = 400, ["seenSent"] = 700, ["seenCached"] = 0, ["seenWritten"] = 50, ["at"] = T0.AddMinutes(30) });
        var path = store.PathOf(run.RunId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var was = node.ToJsonString();
        File.WriteAllText(path, was);

        var opened = Assert.Single(store.Load().Runs);
        Assert.Equal((3, 3, null, 2, 0, 0), (opened.SchemaVersion, opened.UpgradedFrom, opened.Usage, opened.Ledger.Count, opened.CheckGoes.Count, opened.DecisionWaits.Count));
        Assert.All(opened.Attempts, a => Assert.Equal((null, null), (a.ReadyAt, a.EndedAt)));
        // What it counted stands as it was counted, the lead's from when the run began.
        var (lead, writer) = (opened.Ledger[0], opened.Ledger[1]);
        Assert.Equal((new TokenUse(8_000, 6_000, 500), new TokenUse(58_000, 46_000, 2_500), new TokenUse(50_000, 40_000, 2_000), true), (lead.Used, lead.Seen, lead.Offset, lead.Lead));
        Assert.Equal((new TokenUse(4_700, 3_000, 400), new TokenUse(700, 0, 50), null, null, "Codex"), (writer.Used, writer.Seen, writer.Offset, writer.Conversation, writer.Agent));
        var numbers = EngineeringBoard.Summary(opened, T0.AddHours(1));
        Assert.Equal((13_600L, 2, 2, 3, 4), (numbers["tokens"]!["total"]!.GetValue<long>(), numbers["tokens"]!["sessions"]!.GetValue<int>(), numbers["tokens"]!["notCounted"]!.GetValue<int>(),
            numbers["sessions"]!.GetValue<int>(), numbers["attempts"]!.GetValue<int>()));
        Assert.Contains("The lead's session is counted from when the run began", numbers["usage"]!.GetValue<string>());

        // What it never noted is unknown, in so many words, and never none: how long it waited for the person to decide,
        // how long its checks waited for something shared, and what each go at the checks was for beyond what its evidence shows.
        Assert.Equal((EngineeringBoard.Unknown, EngineeringBoard.Unknown), (numbers["waits"]!["forYourDecision"]!.GetValue<string>(), numbers["waits"]!["forSomethingShared"]!.GetValue<string>()));
        var cannot = numbers["cannotTell"]!.AsArray().Select(c => c!.GetValue<string>()).ToList();
        Assert.Contains(cannot, c => c.StartsWith("How long the run stood waiting for the person to decide"));
        Assert.Contains(cannot, c => c.StartsWith("How long the checks waited for a shared resource"));
        Assert.Contains(cannot, c => c.Contains("(diagnostic)") && c.Contains("(target)"));
        Assert.Equal((1, 1, 0, 0), (numbers["checkRuns"]!.GetValue<int>(), numbers["checks"]![CheckPurpose.Candidate]!.GetValue<int>(), numbers["checks"]![CheckPurpose.Diagnostic]!.GetValue<int>(), numbers["checks"]![CheckPurpose.Target]!.GetValue<int>()));
        var record = EngineeringRecord.Text(EngineeringRecord.Build(opened, _ => null, T0.AddHours(1)));
        Assert.Contains("\"forYourDecision\": \"unknown\"", record);
        // Control: the same run begun in this format has waited for no decision, and says none.
        Assert.Equal(0.0, EngineeringBoard.Summary(EngineeringMeasurementTests.TeamRun(), T0.AddHours(1))["waits"]!["forYourDecision"]!.GetValue<double>());

        // It goes on from the totals it was last read at: the same conversation further on adds only what is new.
        var s = new EngineeringScheduler();
        Assert.True(s.Apply(opened, new RecordUsage([new UsageReading("s1", 1, T0.AddMinutes(50), new TokenUse(900, 0, 80), "c7", Role: "Writer", Agent: "Codex")]), T0.AddMinutes(50)).Ok);
        Assert.Equal((new TokenUse(4_900, 3_000, 430), "c7", 1), (opened.Ledger[1].Used, opened.Ledger[1].Conversation, opened.Ledger[1].Conversations));

        // Saved in this format, with the file as it was put beside it: the older way of keeping what was used is not written again.
        store.Save(opened);
        var now = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal((EngineeringRun.CurrentSchema, null, 2), (now["schemaVersion"]!.GetValue<int>(), now["usage"], now["ledger"]!.AsArray().Count));
        Assert.Equal(was, File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "run.v3.json")));
        var again = Assert.Single(store.Load().Runs);
        Assert.Equal(JsonSerializer.Serialize(opened.Ledger, EngineeringRun.Json), JsonSerializer.Serialize(again.Ledger, EngineeringRun.Json));
        Assert.Equal(3, again.UpgradedFrom);
    }
}
