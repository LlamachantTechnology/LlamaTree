using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Relay;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// A request sent again, and the brief a worker is given, as an agent meets them through the run's tools: two workers
/// that pick the same request id are each answered for their own; a claim sent again after a lost answer (and after
/// LlamaTree has started again) is the same claim, of the same attempt; the same id with something else is refused; a
/// claim made against an earlier state of a task loses; an answer kept before who asked was noted is given again only
/// for the very same request; and a brief as long as a run may legally make it still says how to hand in, and is read
/// whole, a page at a time, only by the session that has the task.
/// </summary>
public class EngineeringRequestTests : IAsyncLifetime
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly TempRepo repo = new();
    private readonly TempFolder data = new();
    private EngineeringRuns runs = null!;
    private PanelMcp mcp = null!;
    private string runId = "";

    public Task InitializeAsync()
    {
        repo.Commit(("a.txt", "4\n"));
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        runs = new EngineeringRuns(data.Path);
        mcp = new PanelMcp(new PanelStore(data.File("panels.json")), engineering: runs);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        repo.Dispose();
        data.Dispose();
        return Task.CompletedTask;
    }

    private EngineeringCoordinator Coordinator => runs.Of(runId)!;
    private EngineeringRun Run => Coordinator.Run;

    private static int calls;

    /// <summary>A tool call from <paramref name="session"/>: whether it was refused, and what it answered.</summary>
    private async Task<(bool Refused, string Text)> CallAsync(string session, string tool, object? args = null)
    {
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref calls), ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonSerializer.SerializeToNode(args ?? new { }) },
        };
        var reply = (await mcp.HandleAsync(session, JsonDocument.Parse(message.ToJsonString()).RootElement, default))!;
        return (reply["result"]!["isError"]!.GetValue<bool>(), reply["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    private async Task<JsonNode> OkAsync(string session, string tool, object? args = null)
    {
        var (refused, text) = await CallAsync(session, tool, args);
        Assert.False(refused, text);
        return JsonNode.Parse(text)!;
    }

    private async Task<string> RefusedAsync(string session, string tool, object? args = null)
    {
        var (refused, text) = await CallAsync(session, tool, args);
        Assert.True(refused, text);
        return text[..text.IndexOf(':')];
    }

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static object Planned(string key, string[]? after = null, string[]? scopes = null, string[]? acceptance = null) =>
        new { key, title = "Change " + key, allowedRoleIds = new[] { "writer" }, dependsOn = after ?? [], writeScopes = scopes ?? [key + ".txt"], acceptance = acceptance ?? [key + " is raised"] };

    private EngineeringTask TaskOf(string key) => Run.Tasks.Single(t => t.Key == key);
    private EngineeringAttempt AttemptOf(string key) => Run.Attempt(TaskOf(key).CurrentAttemptId)!;

    /// <summary>Starts a run led by "lead" with up to two writers, who take their own tasks once they have a session and are free.</summary>
    private async Task StartAsync(string goal = "Raise a and b.", IReadOnlyList<string>? constraints = null)
    {
        runId = (await runs.StartAsync("lead", repo.Root, new EngineeringStart(goal,
            [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }], [new CheckProfile { Id = "rule", Name = "Rule" }],
            Constraints: constraints, WorkersChoose: true))).RunId;
    }

    /// <summary>Binds each task that was just given out to <paramref name="session"/>, or to a session named after its key, as the app does before starting or prompting one.</summary>
    private async Task BindAsync(string? session = null)
    {
        foreach (var op in Run.Operations.Where(o => o.Kind == EngineeringOperation.Launch && o.State == EngineeringOperation.PendingState).ToList())
            Ok(await Coordinator.SendAsync(new OperationDone(op.OperationId, session ?? "session-" + Run.TaskOf(Run.Attempt(op.AttemptId)!.TaskId)!.Key)));
    }

    /// <summary>
    /// A run whose two writers (in "session-a" and "session-b") have each a task under way, a and b, with c, d and e
    /// waiting on both. <see cref="FreeAsync"/> hands a and b in, after which both are free and c, d and e are theirs to take.
    /// </summary>
    private async Task UnderWayAsync()
    {
        await StartAsync();
        await OkAsync("lead", "engineering_plan", new
        {
            requestId = "plan-1", expectedPlanRevision = 0,
            tasks = new[] { Planned("a"), Planned("b"), Planned("c", ["a", "b"]), Planned("d", ["a", "b"]), Planned("e", ["a", "b"]) },
        });
        await BindAsync();
    }

    private object Submit(string key, string request) =>
        new { requestId = request, taskId = TaskOf(key).Id, attemptId = AttemptOf(key).AttemptId, handoffId = AttemptOf(key).HandoffId, summary = "Raised " + key + "." };

    /// <summary>Both workers hand in what they have under the request id <paramref name="request"/>, and LlamaTree records it.</summary>
    private async Task FreeAsync(string request = "s1")
    {
        foreach (var key in new[] { "a", "b" })
        {
            await OkAsync("session-" + key, "engineering_submit", Submit(key, request));
            Ok(await WriterHandIn.RecordAsync(Coordinator, AttemptOf(key).AttemptId, "commit-" + key));
        }
    }

    /// <summary>What engineering_status shows <paramref name="session"/> as ready to take, by the tasks' labels.</summary>
    private async Task<Dictionary<string, (string Id, int Version)>> ReadyAsync(string session) =>
        (await OkAsync(session, "engineering_status"))["ready"]!.AsArray().ToDictionary(
            r => Run.TaskOf(r!["taskId"]!.GetValue<string>())!.Key, r => (r!["taskId"]!.GetValue<string>(), r!["taskVersion"]!.GetValue<int>()));

    // ---------------------------------------------------------------- whose request it is

    [Fact]
    public async Task Two_workers_that_pick_the_same_request_id_are_each_answered_for_their_own_request()
    {
        await UnderWayAsync();

        // Each hands in its own task as "s1", knowing nothing of the other's ids.
        var first = await OkAsync("session-a", "engineering_submit", Submit("a", "s1"));
        var second = await OkAsync("session-b", "engineering_submit", Submit("b", "s1"));
        Assert.Equal((AttemptOf("a").AttemptId, AttemptOf("b").AttemptId), (first["attemptId"]!.GetValue<string>(), second["attemptId"]!.GetValue<string>()));
        Assert.Equal((AttemptStatus.Submitted, AttemptStatus.Submitted), (AttemptOf("a").Status, AttemptOf("b").Status));

        // Each sent again is answered as it was, with its own.
        Assert.Equal(first.ToJsonString(), (await OkAsync("session-a", "engineering_submit", Submit("a", "s1"))).ToJsonString());
        Assert.Equal(second.ToJsonString(), (await OkAsync("session-b", "engineering_submit", Submit("b", "s1"))).ToJsonString());
        // The id is still one worker's for one request: with something else under it, that worker is refused.
        Assert.Equal("request_reused", await RefusedAsync("session-a", "engineering_submit", new { requestId = "s1", taskId = TaskOf("a").Id, attemptId = AttemptOf("a").AttemptId, handoffId = AttemptOf("a").HandoffId, summary = "Something else." }));
        Assert.Equal("Raised a.", AttemptOf("a").Summary);

        // And so with claims: both take a task as "c1".
        foreach (var key in new[] { "a", "b" }) Ok(await WriterHandIn.RecordAsync(Coordinator, AttemptOf(key).AttemptId, "commit-" + key));
        var ready = await ReadyAsync("session-a");
        var mine = await OkAsync("session-a", "engineering_claim", new { requestId = "c1", taskId = ready["c"].Id, expectedTaskVersion = ready["c"].Version });
        var theirs = await OkAsync("session-b", "engineering_claim", new { requestId = "c1", taskId = ready["d"].Id, expectedTaskVersion = ready["d"].Version });
        Assert.Equal((ready["c"].Id, ready["d"].Id), (mine["taskId"]!.GetValue<string>(), theirs["taskId"]!.GetValue<string>()));
        Assert.NotEqual(AttemptOf("c").WorkerId, AttemptOf("d").WorkerId);
    }

    [Fact]
    public async Task A_claim_sent_again_after_a_lost_answer_is_the_same_claim_also_once_LlamaTree_has_started_again()
    {
        await UnderWayAsync();
        await FreeAsync();
        var ready = await ReadyAsync("session-a");
        var claim = new { requestId = "claim-1", taskId = ready["c"].Id, expectedTaskVersion = ready["c"].Version };
        // An earlier caller, which doesn't say which state of the task it read: taken as against the task as it is.
        var plain = new { requestId = "claim-1", taskId = ready["d"].Id };

        var taken = await OkAsync("session-a", "engineering_claim", claim);
        var other = await OkAsync("session-b", "engineering_claim", plain);
        var (attempt, version) = (AttemptOf("c"), Run.Version);
        Assert.Equal((ready["c"].Id, attempt.AttemptId), (taken["taskId"]!.GetValue<string>(), taken["attemptId"]!.GetValue<string>()));
        Assert.True(TaskOf("c").TaskVersion > ready["c"].Version);   // taking it changed it, which the same claim sent again must not trip over
        int Launches() => Run.Operations.Count(o => o.Kind == EngineeringOperation.Launch);
        var launches = Launches();

        // The answers never arrived, and both ask again: the same answers, one attempt each, and nothing started twice.
        Assert.Equal(taken.ToJsonString(), (await OkAsync("session-a", "engineering_claim", claim)).ToJsonString());
        Assert.Equal(other.ToJsonString(), (await OkAsync("session-b", "engineering_claim", plain)).ToJsonString());
        Assert.Equal((version, launches), (Run.Version, Launches()));
        Assert.Single(Run.Attempts, a => a.TaskId == ready["c"].Id);
        Assert.Single(Run.Attempts, a => a.TaskId == ready["d"].Id);

        // The same id with anything else is refused, and changes nothing; with an id of its own the same would be judged afresh.
        Assert.Equal("request_reused", await RefusedAsync("session-a", "engineering_claim", new { requestId = "claim-1", taskId = ready["e"].Id, expectedTaskVersion = ready["e"].Version }));
        Assert.Equal("request_reused", await RefusedAsync("session-a", "engineering_claim", new { requestId = "claim-1", taskId = ready["c"].Id, expectedTaskVersion = ready["c"].Version + 1 }));
        Assert.Equal("busy", await RefusedAsync("session-a", "engineering_claim", new { requestId = "claim-2", taskId = ready["e"].Id, expectedTaskVersion = ready["e"].Version }));
        Assert.Equal(WorkStatus.Ready, TaskOf("e").Status);
        Assert.Equal(version, Run.Version);

        // LlamaTree closes and starts again: the run is read from disk, by a new coordinator. The claim sent once more
        // is still that claim, of that attempt, though the attempt has been held meanwhile.
        runs = new EngineeringRuns(data.Path);
        Assert.Empty(await runs.OpenAsync());
        mcp = new PanelMcp(new PanelStore(data.File("panels.json")), engineering: runs);
        Assert.Equal(AttemptStatus.Interrupted, Run.Attempt(attempt.AttemptId)!.Status);
        var reopened = Run.Version;
        var again = await OkAsync("session-a", "engineering_claim", claim);
        Assert.Equal(taken.ToJsonString(), again.ToJsonString());
        Assert.Equal(attempt.AttemptId, Run.Receipt(EngineeringScheduler.Actor(new ClaimTask("claim-1", attempt.WorkerId, ready["c"].Id)), "claim-1")!.Result.AttemptId);
        Assert.Equal(other.ToJsonString(), (await OkAsync("session-b", "engineering_claim", plain)).ToJsonString());
        Assert.Equal((reopened, launches), (Run.Version, Launches()));
        Assert.Single(Run.Attempts, a => a.TaskId == ready["c"].Id);
        Assert.Equal("request_reused", await RefusedAsync("session-a", "engineering_claim", new { requestId = "claim-1", taskId = ready["e"].Id }));
    }

    [Fact]
    public async Task A_claim_made_against_an_earlier_state_of_the_task_loses_and_one_made_against_it_as_it_is_wins()
    {
        await UnderWayAsync();
        await FreeAsync();
        var read = await ReadyAsync("session-a");

        // Meanwhile the other worker takes c, its session is lost, and c is ready again: not the task as it was read.
        await OkAsync("session-b", "engineering_claim", new { requestId = "c-b", taskId = read["c"].Id, expectedTaskVersion = read["c"].Version });
        Ok(await Coordinator.SendAsync(new Fail(AttemptOf("c").AttemptId, "Its session was lost.", Transient: true)));
        Assert.Equal(WorkStatus.Ready, TaskOf("c").Status);

        Assert.Equal("stale_task", await RefusedAsync("session-a", "engineering_claim", new { requestId = "c-a", taskId = read["c"].Id, expectedTaskVersion = read["c"].Version }));
        Assert.Single(Run.Attempts, a => a.TaskId == read["c"].Id);
        Assert.Equal("invalid", await RefusedAsync("session-a", "engineering_claim", new { requestId = "c-a2", taskId = read["c"].Id, expectedTaskVersion = "the latest" }));
        Assert.Equal("unknown_task", await RefusedAsync("session-a", "engineering_claim", new { requestId = "c-a3", taskId = "no-such-task" }));

        // Read again, it's taken. (The refused request left no answer behind, so its id is free to use.)
        var now = await ReadyAsync("session-a");
        Assert.True(now["c"].Version > read["c"].Version);
        var taken = await OkAsync("session-a", "engineering_claim", new { requestId = "c-a", taskId = now["c"].Id, expectedTaskVersion = now["c"].Version });
        Assert.Equal(AttemptOf("c").AttemptId, taken["attemptId"]!.GetValue<string>());
        Assert.Equal(Run.Workers.Single(w => w.SessionId == "session-a").Id, AttemptOf("c").WorkerId);
    }

    [Fact]
    public async Task Two_that_claim_one_task_at_the_same_moment_through_the_tool_one_gets_it()
    {
        await UnderWayAsync();
        await FreeAsync();
        var ready = await ReadyAsync("session-a");

        // Both read the same state of c and ask at once, each from a thread of its own, under the same request id.
        using var go = new Barrier(2);
        var answers = await Task.WhenAll(new[] { "session-a", "session-b" }.Select(session => Task.Run(() =>
        {
            go.SignalAndWait();
            return CallAsync(session, "engineering_claim", new { requestId = "claim", taskId = ready["c"].Id, expectedTaskVersion = ready["c"].Version });
        })));

        var won = Assert.Single(answers, a => !a.Refused);
        Assert.StartsWith("already_claimed:", Assert.Single(answers, a => a.Refused).Text);
        Assert.Equal(Assert.Single(Run.Attempts, a => a.TaskId == ready["c"].Id).AttemptId, JsonNode.Parse(won.Text)!["attemptId"]!.GetValue<string>());
    }

    // ---------------------------------------------------------------- answers kept before who asked was noted

    private static EngineeringScheduler Scheduler()
    {
        var (n, h) = (0, 0);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
    }

    /// <summary>A run where two free workers take their own tasks, with a and b ready to take.</summary>
    private static (EngineeringScheduler Scheduler, EngineeringRun Run) Claimable()
    {
        var run = new EngineeringRun
        {
            RunId = "run", LeadSessionId = "lead", BaseCommit = "base", AutoAssign = false,
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 2 }],
            Workers = [new EngineeringWorker { Id = "w1", RoleId = "writer", SessionId = "s1" }, new EngineeringWorker { Id = "w2", RoleId = "writer", SessionId = "s2" }],
        };
        var s = Scheduler();
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal
        {
            Tasks = [.. new[] { "a", "b" }.Select(k => new PlannedTask { Key = k, Title = "Do " + k, AllowedRoleIds = ["writer"], WriteScopes = [k + "/"], Acceptance = [k + " works"] })],
        }), T0));
        return (s, run);
    }

    /// <summary>What an earlier LlamaTree kept a request as: its kind and everything in it, the version of the task it read itself included.</summary>
    private static string KeptAs(EngineeringCommand command) => command.GetType().Name + JsonSerializer.Serialize(command, command.GetType(), EngineeringRun.Json);

    [Fact]
    public void An_answer_kept_before_who_asked_was_noted_is_given_again_only_for_the_very_same_request()
    {
        var (s, run) = Claimable();
        var (a, b) = (run.Tasks.Single(t => t.Key == "a"), run.Tasks.Single(t => t.Key == "b"));
        // As an earlier LlamaTree left it: w1 took a as "c1", kept under the bare id with the task's version as it was then.
        var first = Ok(s.Apply(run, new ClaimTask("c1", "w1", a.Id, a.TaskVersion), T0));
        var kept = KeptAs(new ClaimTask("c1", "w1", a.Id, a.TaskVersion - 1));
        run.Receipts = new() { ["c1"] = new EngineeringReceipt { Body = kept, Result = first } };
        var (version, attempts) = (run.Version, run.Attempts.Count);

        // The very same request: answered as it was, whether or not the caller now says which state of the task it read.
        Assert.Same(first, s.Apply(run, new ClaimTask("c1", "w1", a.Id), T0.AddMinutes(1)));
        Assert.Same(first, s.Apply(run, new ClaimTask("c1", "w1", a.Id, a.TaskVersion - 1), T0.AddMinutes(1)));
        // Anything else under that id is refused: another task, or another worker, whose it may or may not have been.
        Assert.Equal("request_reused", s.Apply(run, new ClaimTask("c1", "w1", b.Id), T0.AddMinutes(1)).Code);
        Assert.Equal("request_reused", s.Apply(run, new ClaimTask("c1", "w2", b.Id, b.TaskVersion), T0.AddMinutes(1)).Code);
        Assert.Equal("request_reused", s.Apply(run, new ClaimTask("c1", "w2", a.Id), T0.AddMinutes(1)).Code);
        // Nothing was done twice, and nothing new was done under the old id.
        Assert.Equal((version, attempts, WorkStatus.Ready), (run.Version, run.Attempts.Count, b.Status));
        Assert.Equal(["c1"], run.Receipts.Keys);

        // With an id nobody used, the other worker's claim is taken, and kept as its own.
        var second = Ok(s.Apply(run, new ClaimTask("c2", "w2", b.Id, b.TaskVersion), T0.AddMinutes(2)));
        Assert.Equal(second.AttemptId, run.Receipt(EngineeringScheduler.Actor(new ClaimTask("c2", "w2", b.Id)), "c2")!.Result.AttemptId);
        Assert.Null(run.Receipt(EngineeringScheduler.Actor(new ClaimTask("c2", "w1", b.Id)), "c2"));
    }

    [Fact]
    public void A_result_kept_before_who_asked_was_noted_is_not_handed_in_twice_nor_taken_for_anothers()
    {
        var (s, run) = Claimable();
        var a = run.Tasks.Single(t => t.Key == "a");
        var attempt = run.Attempt(Ok(s.Apply(run, new ClaimTask("c1", "w1", a.Id), T0)).AttemptId)!;
        var send = new SubmitResult("s1", "w1", a.Id, attempt.AttemptId, attempt.HandoffId, "done");
        var first = Ok(s.Apply(run, send, T0));
        run.Receipts = new() { ["s1"] = new EngineeringReceipt { Body = KeptAs(send), Result = first } };
        var version = run.Version;

        Assert.Same(first, s.Apply(run, send with { }, T0.AddMinutes(1)));
        Assert.Equal("request_reused", s.Apply(run, send with { Summary = "something else" }, T0.AddMinutes(1)).Code);
        // Another worker that picks "s1" now can't be told from whoever used it then: refused, and told to pick another.
        var b = run.Tasks.Single(t => t.Key == "b");
        var theirs = run.Attempt(Ok(s.Apply(run, new ClaimTask("c1", "w2", b.Id), T0.AddMinutes(1))).AttemptId)!;
        var other = new SubmitResult("s1", "w2", b.Id, theirs.AttemptId, theirs.HandoffId, "done too");
        var before = run.Version;
        Assert.Equal("request_reused", s.Apply(run, other, T0.AddMinutes(2)).Code);
        Assert.Equal((before, AttemptStatus.Reserved, "done"), (run.Version, theirs.Status, attempt.Summary));
        Assert.True(before > version);   // its claim, under an id of its own, was taken
        Ok(s.Apply(run, other with { RequestId = "s2" }, T0.AddMinutes(2)));
        Assert.Equal(AttemptStatus.Submitted, theirs.Status);
    }

    // ---------------------------------------------------------------- the brief

    private const string Rule11 = "Never rename the Ledger table: the nightly export reads it by name.";
    private const string LastScope = "the-one-that-matters/";

    /// <summary>As much as a run may legally hold: twenty constraints of five hundred characters, with what matters in the eleventh.</summary>
    private static List<string> Constraints() =>
        [.. Enumerable.Range(1, EngineeringBoard.MaxConstraints).Select(i => (i == 11 ? Rule11 + " " : $"Rule {i}. ").PadRight(EngineeringBoard.MaxConstraint, (char)('a' + i % 26)))];

    private static string[] Scopes() =>
        [.. Enumerable.Range(1, PlanValidator.MaxScopes).Select(i => $"area{i:00}/{new string('p', 200)}/" + (i == PlanValidator.MaxScopes ? LastScope : ""))];

    private static string[] Acceptance() => [.. Enumerable.Range(1, PlanValidator.MaxAcceptance).Select(i => $"Criterion {i} holds. ".PadRight(PlanValidator.MaxCriterion, 'c'))];

    /// <summary>A run as long as it may be, with the long task "a" in "session-a" and a short one, "b", in "session-b".</summary>
    private async Task LongAsync()
    {
        await StartAsync("Goal. ".PadRight(EngineeringBoard.MaxGoal - 9, 'g') + " The end.", Constraints());
        await OkAsync("lead", "engineering_plan", new { requestId = "plan-1", expectedPlanRevision = 0, tasks = new[] { Planned("a", scopes: Scopes(), acceptance: Acceptance()), Planned("b") } });
        await BindAsync();
    }

    /// <summary>The whole brief as <paramref name="session"/> reads it: page after page, each of the same brief, until there's no more.</summary>
    private async Task<(string Text, string Version, int Pages)> ReadBriefAsync(string session)
    {
        var (text, version, pages) = ("", (string?)null, 0);
        for (int? cursor = 0; cursor != null; pages++)
        {
            Assert.True(pages < 20);
            var page = await OkAsync(session, "engineering_brief", version == null ? new { } : (object)new { cursor, briefVersion = version });
            Assert.InRange(page["text"]!.GetValue<string>().Length, 1, EngineeringTools.PageSize);
            Assert.Equal(version ?? page["briefVersion"]!.GetValue<string>(), page["briefVersion"]!.GetValue<string>());
            version = page["briefVersion"]!.GetValue<string>();
            text += page["text"]!.GetValue<string>();
            cursor = page["nextCursor"]?.GetValue<int>();
            if (cursor == null) Assert.Equal(text.Length, page["characters"]!.GetValue<int>());
        }
        return (text, version!, pages);
    }

    private static string Ids(EngineeringTask task, EngineeringAttempt attempt) => $"taskId {task.Id} · attemptId {attempt.AttemptId} · handoffId {attempt.HandoffId}";

    [Fact]
    public async Task A_brief_as_long_as_a_run_may_make_it_still_says_how_to_hand_in_and_is_read_whole_a_page_at_a_time()
    {
        await LongAsync();
        var (task, attempt, other) = (TaskOf("a"), AttemptOf("a"), AttemptOf("b"));

        // What is typed into the session, new or kept from a task before: one prompt, with the ids and how to hand in
        // whole, and where the rest is read.
        foreach (var sent in new[] { EngineeringPrompts.Brief(Run, task, attempt), EngineeringPrompts.Brief(Run, task, attempt, next: true) })
        {
            Assert.InRange(sent.Length, 2000, SessionControl.MaxPrompt);
            Assert.False(SessionControl.HasControl(sent, "\n"));
            Assert.Contains(Ids(task, attempt), sent);
            Assert.Contains("engineering_submit (taskId, attemptId, handoffId, a summary", sent);
            Assert.EndsWith("what you write here in the conversation doesn't.", sent);
            Assert.Contains("Task: Change a\n", sent);
            Assert.Contains("A change outside is refused.", sent);
            Assert.Contains("read the whole of it with engineering_brief", sent);
            // It doesn't pass a part off as the whole: what isn't all there says so.
            Assert.DoesNotContain(LastScope, sent);
            Assert.Contains("more, which the whole brief lists. A change outside is refused.", sent);
            Assert.Contains("more or longer in the whole brief", sent);
        }

        // The whole of it, through the tool: every constraint, criterion and scope, as the person and the lead gave them.
        var (whole, version, pages) = await ReadBriefAsync("session-a");
        Assert.True(pages > 3, $"{pages} pages");
        Assert.Equal(EngineeringPrompts.Whole(Run, task, attempt), whole);
        Assert.Contains("Constraint 11: " + Rule11, whole);
        Assert.All(Constraints(), c => Assert.Contains(c, whole));
        Assert.All(Acceptance(), c => Assert.Contains(c, whole));
        Assert.All(Scopes(), c => Assert.Contains(c, whole));
        Assert.EndsWith(LastScope + ". A change outside is refused.\n", whole[..whole.IndexOf("\ntaskId ", StringComparison.Ordinal)]);
        Assert.Contains(Run.Goal, whole);
        Assert.Contains(Ids(task, attempt), whole);
        Assert.DoesNotContain("shortened", whole);
        // Nothing of the other worker is in it.
        Assert.All(new[] { other.AttemptId, other.HandoffId, other.WorkerId, other.TaskId, "Change b" }, hidden => Assert.DoesNotContain(hidden, whole));

        // Its status names the same brief, and holds every constraint too.
        var status = await OkAsync("session-a", "engineering_status");
        Assert.Equal((version, whole.Length, pages), (status["task"]!["brief"]!["briefVersion"]!.GetValue<string>(), status["task"]!["brief"]!["characters"]!.GetValue<int>(), status["task"]!["brief"]!["pages"]!.GetValue<int>()));
        Assert.Equal(Constraints(), status["constraints"]!.AsArray().Select(c => c!.GetValue<string>()));
        // A page asked for as part of another brief than the one there is isn't given as if it were.
        Assert.Equal("brief_changed", await RefusedAsync("session-a", "engineering_brief", new { cursor = EngineeringTools.PageSize, briefVersion = "000000000000" }));

        // The other worker's task is short, and all of it is there, though the run's goal and constraints still aren't.
        var small = EngineeringPrompts.Brief(Run, TaskOf("b"), other);
        Assert.Contains("You may change files only under: b.txt. A change outside is refused.", small);
        Assert.Contains(Ids(TaskOf("b"), other), small);

        // The lead's own brief keeps how to go on, and says where the whole goal and every constraint are.
        var lead = EngineeringPrompts.LeadBrief(Run);
        Assert.InRange(lead.Length, 2000, SessionControl.MaxPrompt);
        Assert.Contains("engineering_status has the whole of both", lead);
        Assert.EndsWith("read it rather than remember it.", lead);
        Assert.Equal(Constraints(), (await OkAsync("lead", "engineering_status"))["constraints"]!.AsArray().Select(c => c!.GetValue<string>()));
    }

    [Fact]
    public async Task A_mending_task_with_as_much_to_deal_with_as_there_can_be_still_says_how_to_hand_in()
    {
        await LongAsync();
        // As LlamaTree makes one: what the checks came to, what each reviewer found and what the person said, each whole
        // and at its longest (a finding is as long as a hand-in's summary may be; nothing is shortened when the task is made).
        var fix = new EngineeringTask
        {
            Id = "fix-1", Kind = TaskKind.Fix, Title = "Mend the candidate (the checks failed), time 1", WriteScopes = [.. Scopes()],
            Acceptance = ["The checks LlamaTree runs pass. Now: ".PadRight(1500, 'x'), "What Reviewer found is dealt with: " + new string('y', EngineeringTools.MaxSummary), "What Second reviewer found is dealt with: " + new string('z', EngineeringTools.MaxSummary - 1) + "!", "The person says: " + new string('w', EngineeringBoard.MaxReason)],
        };
        var attempt = new EngineeringAttempt { AttemptId = "attempt-9", TaskId = fix.Id, WorkerId = AttemptOf("a").WorkerId, HandoffId = "handoff-9", SessionId = "session-a" };

        var sent = EngineeringPrompts.Brief(Run, fix, attempt);
        Assert.InRange(sent.Length, 2000, SessionControl.MaxPrompt);
        Assert.Contains("Your task is to mend the run's combined result", sent);
        Assert.Contains(Ids(fix, attempt), sent);
        Assert.Contains("don't reach outside, ask the person with engineering_question.", sent);
        Assert.Contains("read the whole of it with engineering_brief", sent);
        Assert.EndsWith("what you write here in the conversation doesn't.", sent);

        var whole = EngineeringPrompts.Whole(Run, fix, attempt);
        Assert.All(fix.Acceptance, a => Assert.Contains(a, whole));
        Assert.Contains(LastScope, whole);
        Assert.Contains("Constraint 11: " + Rule11, whole);
        Assert.Contains(Ids(fix, attempt), whole);
    }

    [Fact]
    public async Task Only_the_session_that_has_a_task_reads_its_brief_and_once_the_task_is_given_to_another_that_one_does()
    {
        await LongAsync();
        var (first, theirs) = (AttemptOf("a"), AttemptOf("b"));

        // Each worker reads its own, and can't ask for the other's. The lead has the board instead; a stranger nothing.
        Assert.Contains(first.HandoffId, (await ReadBriefAsync("session-a")).Text);
        var own = (await ReadBriefAsync("session-b")).Text;
        Assert.Contains(theirs.HandoffId, own);
        Assert.DoesNotContain(first.HandoffId, own);
        Assert.Equal("not_yours", await RefusedAsync("session-b", "engineering_brief", new { attemptId = first.AttemptId }));
        Assert.Equal(first.AttemptId, (await OkAsync("session-a", "engineering_brief", new { attemptId = first.AttemptId }))["attemptId"]!.GetValue<string>());
        Assert.Equal("not_worker", await RefusedAsync("lead", "engineering_brief", new { attemptId = first.AttemptId }));
        Assert.Equal("not_in_run", await RefusedAsync("someone-else", "engineering_brief", new { attemptId = first.AttemptId }));

        // b is handed in, a's session is lost, and the worker that did b takes a: the task is its now.
        await OkAsync("session-b", "engineering_submit", Submit("b", "s1"));
        Ok(await WriterHandIn.RecordAsync(Coordinator, theirs.AttemptId, "commit-b"));
        Ok(await Coordinator.SendAsync(new Fail(first.AttemptId, "Its session was lost.", Transient: true)));
        var ready = await ReadyAsync("session-b");
        await OkAsync("session-b", "engineering_claim", new { requestId = "take-a", taskId = ready["a"].Id, expectedTaskVersion = ready["a"].Version });
        await BindAsync("session-b");
        var second = AttemptOf("a");
        Assert.NotEqual((first.AttemptId, first.HandoffId, first.WorkerId), (second.AttemptId, second.HandoffId, second.WorkerId));

        // Whoever has it now reads all of it, with the ids it was handed; whoever had it reads nothing, by any name.
        var (now, _, _) = await ReadBriefAsync("session-b");
        Assert.Contains(Ids(TaskOf("a"), second), now);
        Assert.Contains("Constraint 11: " + Rule11, now);
        Assert.Contains(LastScope, now);
        Assert.StartsWith($"[LlamaTree engineering run {Run.RunId}] Your next task in the same run.", now);   // as it was typed into the session it kept
        Assert.DoesNotContain(first.HandoffId, now);
        Assert.Equal("no_task", await RefusedAsync("session-a", "engineering_brief"));
        Assert.Equal("not_yours", await RefusedAsync("session-a", "engineering_brief", new { attemptId = first.AttemptId }));
        Assert.Equal("not_yours", await RefusedAsync("session-a", "engineering_brief", new { attemptId = second.AttemptId }));
        Assert.Null((await OkAsync("session-a", "engineering_status"))["task"]);
    }

    // ---------------------------------------------------------------- what the person typed

    [Fact]
    public void Constraints_that_dont_fit_are_said_before_the_run_starts_and_none_is_cut_to_fit()
    {
        static JsonElement Sent(IEnumerable<string> constraints) =>
            JsonDocument.Parse(JsonSerializer.Serialize(new { goal = "Raise it.", writer = "codex", checks = "dotnet test", constraints = string.Join("\n", constraints) })).RootElement;

        // As many and as long as a run takes: every one kept, to the letter.
        Assert.Equal(Constraints(), EngineeringBoard.Start(Sent(Constraints()), ["codex"]).Constraints!.ToList());

        var many = Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Sent(Constraints().Append("One more.")), ["codex"]));
        Assert.Contains("up to 20 constraints", many.Message);
        Assert.Contains("this is 21", many.Message);
        var longer = Constraints();
        longer[10] += "!";
        var wide = Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Sent(longer), ["codex"]));
        Assert.Contains("up to 500 characters", wide.Message);
        Assert.Contains("line 11 is 501", wide.Message);
    }
}
