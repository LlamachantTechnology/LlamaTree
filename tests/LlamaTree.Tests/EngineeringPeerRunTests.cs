using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Relay;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// Requests between the owners of two tasks, in a run as it is run: the run's own coordinator and store, its tools
/// called as an agent calls them, what carries out its work (real worktrees, with only the agents played by the test)
/// and a relay that carries the news. Nothing here waits for time to pass: each step waits for the run to change or a
/// message to be delivered, and a minute without either is a failure.
/// </summary>
public class EngineeringPeerRunTests : IAsyncLifetime
{
    private const string Question = "Which error code does the API give for a duplicate booking?";

    private readonly TempRepo repo = new();
    private readonly TempFolder data = new();
    private readonly EngineeringDispatchTests.Sessions sessions = new();
    private readonly List<Host> hosts = [];
    private Host host = null!;
    private string runId = "";

    /// <summary>LlamaTree as it is while it runs, over the profile's folder: opened again, it is the next time it was started.</summary>
    private sealed class Host
    {
        public readonly RelayPolicy Policy = new(null);
        public readonly RelayHub Relay;
        public readonly EngineeringRuns Runs;
        public readonly PanelMcp Mcp;
        public readonly List<EngineeringDispatch> Dispatches = [];
        /// <summary>False: LlamaTree closes before it has told anyone of what it saved.</summary>
        public bool Tells = true;

        public Host(TempFolder data, EngineeringDispatchTests.Sessions sessions)
        {
            Policy.Set(RelayPolicy.Anyone, RelayPolicy.Anyone, RelayDecision.Allow);
            Relay = new RelayHub(Policy);
            Relay.SetPeers(new[] { "lead", "s1", "s2", "s3", "s4", "s5", "s6" }.Select(id => new RelayPeer(id, id, "p", "p", "Claude", true)));
            EngineeringRuns? made = null;
            Runs = made = new EngineeringRuns(data.Path, attach: c =>
            {
                sessions.Coordinator = c;
                // As the app wires it: news of a request goes over the relay, from the session it is about.
                var dispatch = new EngineeringDispatch(c, sessions, new GitWorkspaces(), new TeamSnapshots(), new CheckRunner(made!.Store))
                {
                    Carry = (from, to, text) =>
                    {
                        if (!Tells) return false;
                        try { return Relay.Send(from, to, text).Outcome != SendOutcome.Denied; }
                        catch (RelayException) { return false; }
                    },
                };
                Dispatches.Add(dispatch);
                dispatch.Attach();
            });
            Relay.Refusal = (from, to) => Runs.Contact(from.Id, to.Id);
            Mcp = new PanelMcp(new PanelStore(data.File($"panels-{Guid.NewGuid():N}.json")), Relay, engineering: Runs);
        }
    }

    public Task InitializeAsync()
    {
        repo.Commit(("a.txt", "4\n"), ("b.txt", "4\n"), ("c.txt", "4\n"),
            ("rule.cmd", "@echo off\r\nexit /b 0\r\n"), ("rule.sh", "exit 0\n"));
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        hosts.Add(host = new Host(data, sessions));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (var h in hosts)
        {
            for (var until = DateTime.UtcNow.AddMinutes(1); h.Dispatches.Any(d => !d.Idle) && DateTime.UtcNow < until;) await Task.Delay(20);
            foreach (var run in h.Runs.All) await h.Runs.Of(run.RunId)!.DisposeAsync();
        }
        foreach (var worktree in Directory.EnumerateDirectories(Path.GetDirectoryName(repo.Root)!, Path.GetFileName(repo.Root) + "-eng-*"))
            try { FileSystemFixtures.DeleteTree(worktree); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        repo.Dispose();
        data.Dispose();
    }

    private EngineeringCoordinator Coordinator => host.Runs.Of(runId)!;
    private EngineeringRun Run => Coordinator.Run;
    private EngineeringTask TaskOf(string key) => Run.Tasks.Single(t => t.Key == key);
    private EngineeringAttempt AttemptOf(string key) => Run.Attempt(TaskOf(key).CurrentAttemptId)!;
    private string SessionOf(string key) => AttemptOf(key).SessionId!;
    private TaskDecision Kept(string id) => Run.Decisions.Single(d => d.RequestId == id);
    private List<RelayMessage> Messages(string to) => [.. host.Relay.Log().Select(e => e.Message).Where(m => m.To == to)];
    private string OnDisk() => File.ReadAllText(host.Runs.Store.PathOf(runId));

    /// <summary>
    /// Everything of a run that a call from an agent could change: its requests, plan, tasks, goes, questions, who takes
    /// part and the answers already given. Not what LlamaTree notes beside the work meanwhile (the checks tried on the
    /// starting commit, what the sessions used), which may be saved at any moment.
    /// </summary>
    private static string Held(EngineeringRun run) => JsonSerializer.Serialize(new { run.Decisions, run.PlanRevision, run.Phase, run.Tasks, run.Attempts, run.Questions, run.Workers, run.Interventions, Answered = run.Receipts.Keys.Order() }, EngineeringRun.Json);

    private string HeldOnDisk() => Held(JsonSerializer.Deserialize<EngineeringRun>(OnDisk(), EngineeringRun.Json)!);

    private static int calls;

    private async Task<(bool Refused, string Text)> CallAsync(string session, string tool, object? args = null)
    {
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref calls), ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonSerializer.SerializeToNode(args ?? new { }) },
        };
        var reply = (await host.Mcp.HandleAsync(session, JsonDocument.Parse(message.ToJsonString()).RootElement, default))!;
        return (reply["result"]!["isError"]!.GetValue<bool>(), reply["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    private async Task<JsonNode> OkAsync(string session, string tool, object? args = null)
    {
        var (refused, text) = await CallAsync(session, tool, args);
        Assert.False(refused, text);
        return JsonNode.Parse(text)!;
    }

    /// <summary>A call that must be refused, having changed nothing the run keeps: what it was refused with.</summary>
    private async Task<string> RefusedAsync(string session, string tool, object args)
    {
        // Once nothing is left to tell of: noting that news was given is a change too, and not this call's.
        await WhenAsync(() => TaskDecisions.Notices(Run.Decisions, Run).Count == 0, "the news of every request to be given");
        var (held, disk) = (Held(Run), HeldOnDisk());
        var (refused, text) = await CallAsync(session, tool, args);
        Assert.True(refused, "Taken, where it was to be refused: " + text);
        Assert.Equal((held, disk), (Held(Run), HeldOnDisk()));
        return text;
    }

    /// <summary>
    /// Waits until <paramref name="so"/> holds, looking again each time the run changes or a message is delivered:
    /// a barrier, not a pause. A minute in which it never came to hold fails the test, saying what was waited for.
    /// </summary>
    private async Task WhenAsync(Func<bool> so, string what)
    {
        using var moved = new SemaphoreSlim(0);
        void Changed(EngineeringRun _) { try { moved.Release(); } catch (ObjectDisposedException) { } }
        void Delivered(RelayMessage _) { try { moved.Release(); } catch (ObjectDisposedException) { } }
        host.Runs.Changed += Changed;
        host.Relay.Delivered += Delivered;
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            while (!so())
                try { await moved.WaitAsync(limit.Token); }
                catch (OperationCanceledException)
                {
                    throw new TimeoutException($"Never came about: {what}. Tasks: {string.Join(", ", Run.Tasks.Select(t => $"{t.Kind}/{t.Key}={t.Status} {t.Note}"))}. Requests: {string.Join(", ", Run.Decisions.Select(d => $"{d.RequestId}={d.State} notify={d.NotifyPending} outcome={d.OutcomePending}"))}");
                }
        }
        finally
        {
            host.Runs.Changed -= Changed;
            host.Relay.Delivered -= Delivered;
        }
    }

    private static object Planned(string key, string[]? after = null, string[]? scopes = null, string? accepted = null) =>
        new { key, title = "Change " + key, allowedRoleIds = new[] { "writer" }, dependsOn = after ?? [], writeScopes = scopes ?? [key + ".txt"], acceptance = new[] { accepted ?? key + " is raised" } };

    /// <summary>Starts a run, gives it its plan through the lead's tool, and waits until each task that can start has its session and its folder.</summary>
    private async Task StartAsync(params object[] tasks)
    {
        var check = new CheckProfile
        {
            Id = "rule", Name = "Rule",
            Steps = [OperatingSystem.IsWindows() ? new CheckStep { Executable = "cmd", Arguments = ["/d", "/c", ".\\rule.cmd"] } : new CheckStep { Executable = "sh", Arguments = ["rule.sh"] }],
        };
        var started = await host.Runs.StartAsync("lead", repo.Root, new EngineeringStart("Raise a, b and c.",
            [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
            [check], new EngineeringLimits { MaxActive = 2, FixRounds = 0, LaunchMinutes = 600 }));
        runId = started.RunId;
        await OkAsync("lead", "engineering_plan", new { requestId = "plan-1", expectedPlanRevision = 0, tasks });
        await AtWorkAsync("a", "b");
    }

    private Task AtWorkAsync(params string[] keys) => WhenAsync(
        () => keys.All(k => Run.Tasks.SingleOrDefault(t => t.Key == k) is { } t && Run.Attempt(t.CurrentAttemptId) is { SessionId: not null, Worktree: not null, Status: AttemptStatus.Running }),
        "the sessions of " + string.Join(" and ", keys) + " to be at work");

    /// <summary>The worker with <paramref name="key"/> writes its file and makes the first call to hand in: its folder is frozen, and nothing is recorded.</summary>
    private async Task<JsonNode> FreezeAsync(string key)
    {
        var a = AttemptOf(key);
        File.WriteAllText(Path.Combine(a.Worktree!, key + ".txt"), "5\n");
        var first = await OkAsync(a.SessionId!, "engineering_submit", new { requestId = "hand-" + key, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = $"Raised {key}.", waitSeconds = 50 });
        Assert.Equal("frozen", first["state"]!.GetValue<string>());
        return first;
    }

    /// <summary>Both calls: what was frozen is recorded as the task's result.</summary>
    private async Task HandInAsync(string key)
    {
        var a = AttemptOf(key);
        var first = await FreezeAsync(key);
        var done = await OkAsync(a.SessionId!, "engineering_submit", new { requestId = "hand-" + key, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, captureToken = first["captureToken"]!.GetValue<string>() });
        Assert.True(done["recorded"]!.GetValue<bool>());
    }

    /// <summary>Whoever has <paramref name="from"/> asks whoever has <paramref name="to"/>, through the tool; the run's id for the request.</summary>
    private async Task<string> AskAsync(string from, string to, string? kind = null, string? call = null)
    {
        var asked = await OkAsync(SessionOf(from), "engineering_ask_peer", new { requestId = call ?? Guid.NewGuid().ToString("N"), task = to, question = Question, kind });
        return asked["requestId"]!.GetValue<string>();
    }

    private Task ToldAsync(string id) => WhenAsync(() => !Kept(id).NotifyPending, $"whoever the request {id} is for to be told of it");
    private Task OutcomeToldAsync(string id) => WhenAsync(() => !Kept(id).OutcomePending, $"whoever asked {id} to be told what became of it");

    /// <summary>What each task covers and who may take it, and who takes part: everything a request must never change.</summary>
    private string Shape() => string.Join("\n", Run.Tasks.Select(t => $"{t.Key}|{t.Kind}|{string.Join(",", t.WriteScopes)}|{string.Join(",", t.AllowedRoleIds)}|{string.Join(",", t.DependsOn)}|{string.Join(";", t.Acceptance)}|{t.CurrentAttemptId}|{Run.Attempt(t.CurrentAttemptId)?.WorkerId}"))
        + "\n" + string.Join("\n", Run.Workers.Select(w => $"{w.Id}|{w.RoleId}|{w.SessionId}")) + "\n" + string.Join("\n", Run.Roles.Select(r => $"{r.Id}|{r.Writes}|{r.Reviews}|{r.Max}"));

    // ---------------------------------------------------------------- asked and answered

    [Fact]
    public async Task One_worker_asks_another_and_is_answered_through_the_runs_tools_without_the_lead_taking_part()
    {
        await StartAsync(Planned("a"), Planned("b"));
        var (sa, sb, shape) = (SessionOf("a"), SessionOf("b"), Shape());
        // Each was told at the start that there is someone to ask, and how.
        Assert.All(sessions.Started, s => Assert.Contains("engineering_ask_peer", s.Brief));
        Assert.Equal(["a"], (await OkAsync(sb, "engineering_status"))["peers"]!.AsArray().Select(p => p!.GetValue<string>()));

        var call = new { requestId = "r1", task = "a", question = Question };
        var asked = await OkAsync(sb, "engineering_ask_peer", call);
        var id = asked["requestId"]!.GetValue<string>();
        Assert.Equal(("b", "a", DecisionState.Open, Question), (asked["request"]!["from"]!.GetValue<string>(), asked["request"]!["to"]!.GetValue<string>(), asked["request"]!["state"]!.GetValue<string>(), asked["request"]!["question"]!.GetValue<string>()));
        Assert.Contains("engineering_withdraw", asked["next"]!.GetValue<string>());
        // The connection dropped and the call is sent again: the same answer, and one request. The same id for other words is refused.
        Assert.Equal(asked.ToJsonString(), (await OkAsync(sb, "engineering_ask_peer", call)).ToJsonString());
        Assert.Single(Run.Decisions);
        Assert.StartsWith("request_reused:", await RefusedAsync(sb, "engineering_ask_peer", new { requestId = "r1", task = "a", question = "Something else?" }));
        // The other worker picking the same id for a call of its own doesn't meet it: its own request, under its own id.
        Assert.StartsWith("own_task:", await RefusedAsync(sa, "engineering_ask_peer", new { requestId = "r1", task = "a", question = Question }));

        // Saved first, told after, and told once: as a message from the asking session to the one asked, naming the tool that answers it.
        await ToldAsync(id);
        var told = Assert.Single(Messages(sa));
        Assert.Equal(sb, told.From);
        Assert.Contains($"Request {id} from the task \"b\" to yours (\"a\"): {Question}", told.Text);
        Assert.Contains($"engineering_decide (requestId {id}", told.Text);

        // Reading the message settles nothing, and neither does a message in reply: only the run's tool does.
        Assert.Contains(Question, (await CallAsync(sa, "read_messages")).Text);
        Assert.False((await CallAsync(sa, "send_message", new { to = sb, text = "409, I think.", reply_to = told.Id })).Refused);
        Assert.Equal((DecisionState.Open, (string?)null), (Kept(id).State, Kept(id).Decision));
        var waiting = await OkAsync(sa, "engineering_status");
        Assert.Equal((id, DecisionState.Open), (waiting["requests"]![0]!["requestId"]!.GetValue<string>(), waiting["requests"]![0]!["state"]!.GetValue<string>()));
        Assert.Contains("engineering_decide", waiting["requestsNext"]!.GetValue<string>());
        Assert.Null((await OkAsync(sb, "engineering_status"))["requestsNext"]);   // whoever asked has nothing to answer

        // Nobody but whoever was asked answers it: not whoever asked, and not the lead.
        Assert.StartsWith("not_yours:", await RefusedAsync(sb, "engineering_decide", new { requestId = id, decision = "409" }));
        Assert.StartsWith("not_worker:", await RefusedAsync("lead", "engineering_decide", new { requestId = id, decision = "409" }));
        Assert.StartsWith("no_such_request:", await RefusedAsync(sa, "engineering_decide", new { requestId = "q0000000000", decision = "409" }));

        var decided = await OkAsync(sa, "engineering_decide", new { requestId = id, decision = "409 Conflict, with the booking's id in the body." });
        Assert.Equal((DecisionState.Resolved, "409 Conflict, with the booking's id in the body."), (decided["request"]!["state"]!.GetValue<string>(), decided["request"]!["decision"]!.GetValue<string>()));
        // Answered once: the same answer again changes nothing, and another is refused.
        await OutcomeToldAsync(id);
        var held = Held(Run);
        Assert.False((await CallAsync(sa, "engineering_decide", new { requestId = id, decision = "409 Conflict, with the booking's id in the body." })).Refused);
        Assert.Equal(held, Held(Run));
        Assert.StartsWith("already_resolved:", await RefusedAsync(sa, "engineering_decide", new { requestId = id, decision = "422" }));
        Assert.StartsWith("resolved:", await RefusedAsync(sb, "engineering_withdraw", new { requestId = id }));

        // Whoever asked is told what was decided, once, by a message from whoever answered.
        await OutcomeToldAsync(id);
        var outcome = Assert.Single(Messages(sb), m => m.Text.Contains($"Request {id}"));
        Assert.Equal(sa, outcome.From);
        Assert.Contains("was answered: 409 Conflict", outcome.Text);
        Assert.Equal(1, Messages(sa).Count(m => m.Text.Contains($"Request {id}")));
        Assert.Equal("409 Conflict, with the booking's id in the body.", (await OkAsync(sb, "engineering_status"))["requests"]![0]!["decision"]!.GetValue<string>());

        // The lead took no part: nothing was sent to it or typed into its session, it decided nothing, and the plan is as it was.
        Assert.Empty(Messages("lead"));
        Assert.DoesNotContain(sessions.Prompted, p => p.Session == "lead");
        Assert.Equal((1, 0, shape), (Run.PlanRevision, Run.Interventions, Shape()));
        Assert.Empty(Run.Questions);

        // It reads it all the same, as does the window and the run's record: who asked whom, by the tasks' names, and what was decided.
        var board = await OkAsync("lead", "engineering_status");
        var page = host.Runs.PageOf(Run);
        var record = host.Runs.RecordOf(Run, DateTime.UtcNow);
        foreach (var shown in new[] { board["requests"]!, page["requests"]!, record["requests"]! })
            Assert.Equal((id, "b", "a", "answered", "409 Conflict, with the booking's id in the body."),
                (shown[0]!["requestId"]!.GetValue<string>(), shown[0]!["from"]!.GetValue<string>(), shown[0]!["to"]!.GetValue<string>(), shown[0]!["stateText"]!.GetValue<string>(), shown[0]!["decision"]!.GetValue<string>()));
        Assert.Contains("\"b\" asked \"a\" (answered)", EngineeringRecord.Text(record));
        Assert.Contains("\"b\" asked \"a\" (answered)", host.Runs.PanelOf(Run).ToJsonString().Replace("\\u0022", "\""));
        Assert.Contains($"Request {id}: \"b\" asked \"a\" (answered)", EngineeringPrompts.Whole(Run, TaskOf("a"), AttemptOf("a")));

        // Nothing a peer is shown names a go at a task, a hand-off or a worker: not its status, not a message, not the lists above.
        var (a, b) = (AttemptOf("a"), AttemptOf("b"));
        string[] Private(EngineeringAttempt of) => [of.AttemptId, of.HandoffId, of.WorkerId];
        var (seenByA, seenByB) = ((await OkAsync(sa, "engineering_status")).ToJsonString(), (await OkAsync(sb, "engineering_status")).ToJsonString());
        Assert.All(Private(a), secret => Assert.DoesNotContain(secret, seenByB));
        Assert.All(Private(b), secret => Assert.DoesNotContain(secret, seenByA));
        Assert.All(Private(a).Concat(Private(b)), secret =>
        {
            Assert.All(host.Relay.Log(), e => Assert.DoesNotContain(secret, e.Message.Text));
            Assert.DoesNotContain(secret, asked.ToJsonString() + decided.ToJsonString() + board["requests"]!.ToJsonString() + page["requests"]!.ToJsonString() + record["requests"]!.ToJsonString());
        });
        Assert.DoesNotContain(b.HandoffId, EngineeringPrompts.Whole(Run, TaskOf("a"), a));
        // Positive control: its own status does carry its own ids, so the search above could have found one.
        Assert.Contains(a.HandoffId, seenByA);
    }

    [Fact]
    public async Task An_answer_from_a_session_that_has_been_given_its_next_task_is_refused_and_changes_nothing()
    {
        await StartAsync(Planned("a"), Planned("b"), Planned("c", ["a"]));
        var (sa, sb) = (SessionOf("a"), SessionOf("b"));

        // Positive control: asked and answered while the session still has the task.
        var first = await AskAsync("b", "a");
        Assert.False((await CallAsync(sa, "engineering_decide", new { requestId = first, decision = "409" })).Refused);
        Assert.Equal(DecisionState.Resolved, Kept(first).State);

        // Asked again, and told; then whoever was asked hands its task in, and its session is given the next one.
        var second = await AskAsync("b", "a");
        await ToldAsync(second);
        await HandInAsync("a");
        await WhenAsync(() => Run.ActiveIn(sa)?.TaskId == TaskOf("c").Id && Run.ActiveIn(sa)!.Status == AttemptStatus.Running, "the session that had a to be given c");
        Assert.Equal(WorkStatus.Accepted, TaskOf("a").Status);

        // The request went with the task: withdrawn, with why, and whoever asked is told (by LlamaTree itself: nobody has the task to speak for).
        var gone = Kept(second);
        Assert.Equal((DecisionState.Withdrawn, (string?)null), (gone.State, gone.Decision));
        Assert.Contains("no longer with whoever had it", gone.Note);
        await OutcomeToldAsync(second);
        Assert.Contains(sessions.Prompted, p => p.Session == sb && p.Text.Contains($"Request {second}") && p.Text.Contains("was withdrawn"));

        // The same session answers now: too late. Refused, and nothing the run keeps is changed by it.
        var shape = Shape();
        Assert.StartsWith("withdrawn:", await RefusedAsync(sa, "engineering_decide", new { requestId = second, decision = "409" }));
        Assert.Equal((gone, shape), (Kept(second), Shape()));
        Assert.Equal((DecisionState.Resolved, "409"), (Kept(first).State, Kept(first).Decision));   // what was answered in time stands
        // And nobody has a any more, so there is nobody to ask about it.
        Assert.StartsWith("no_owner:", await RefusedAsync(sb, "engineering_ask_peer", new { requestId = "late", task = "a", question = Question }));
        // The session's new task is a task like any other: it can be asked, and answers.
        var third = await AskAsync("b", "c");
        Assert.False((await CallAsync(sa, "engineering_decide", new { requestId = third, decision = "The same: 409." })).Refused);
        Assert.Equal(DecisionState.Resolved, Kept(third).State);
    }

    [Fact]
    public async Task A_change_of_plan_withdraws_what_was_asked_under_the_plan_before()
    {
        await StartAsync(Planned("a"), Planned("b"));
        var (sa, sb) = (SessionOf("a"), SessionOf("b"));
        var id = await AskAsync("b", "a");
        await ToldAsync(id);

        // The lead changes what a is accepted by: a is a new task under a new plan, and b is as it was.
        await OkAsync("lead", "engineering_plan", new { requestId = "plan-2", expectedPlanRevision = 1, tasks = new[] { Planned("a", accepted: "a is raised to 5"), Planned("b") } });
        Assert.Equal(2, Run.PlanRevision);
        var gone = Kept(id);
        Assert.Equal((DecisionState.Withdrawn, "The plan has changed since it was asked.", false, false), (gone.State, gone.Note, gone.NotifyPending, gone.OutcomePending));
        Assert.Equal("withdrawn", (await OkAsync("lead", "engineering_status"))["requests"]![0]!["state"]!.GetValue<string>());

        // An answer from the session that had a under the old plan is refused, and changes nothing.
        var late = await CallAsync(sa, "engineering_decide", new { requestId = id, decision = "409" });
        Assert.True(late.Refused, late.Text);
        Assert.Equal(gone, Kept(id));

        // Positive control: asked again under the new plan, of whoever has a now, it is answered.
        await AtWorkAsync("a", "b");
        Assert.NotEqual(sa, SessionOf("a"));
        Assert.Equal(sb, SessionOf("b"));
        var again = await AskAsync("b", "a");
        Assert.False((await CallAsync(SessionOf("a"), "engineering_decide", new { requestId = again, decision = "409" })).Refused);
        Assert.Equal((DecisionState.Resolved, 2), (Kept(again).State, Kept(again).PlanRevision));
    }

    [Fact]
    public async Task Two_tasks_are_never_left_each_waiting_on_the_other()
    {
        await StartAsync(Planned("a"), Planned("b"));
        var (sa, sb) = (SessionOf("a"), SessionOf("b"));
        var first = await AskAsync("a", "b");

        var circle = await RefusedAsync(sb, "engineering_ask_peer", new { requestId = "back", task = "a", question = Question });
        Assert.StartsWith("circular_wait:", circle);
        Assert.Contains("\"b\" waits on \"a\" waits on \"b\"", circle);
        Assert.Single(Run.Decisions);

        // Positive control: once b has answered what it was asked, it waits on nobody, and may ask.
        Assert.False((await CallAsync(sb, "engineering_decide", new { requestId = first, decision = "409" })).Refused);
        var back = await AskAsync("b", "a", call: "back");
        Assert.Equal((DecisionState.Open, 2), (Kept(back).State, Run.Decisions.Count));
        // And taken back by whoever asked, it is no longer a wait either.
        Assert.StartsWith("not_yours:", await RefusedAsync(sa, "engineering_withdraw", new { requestId = back }));
        Assert.Equal(DecisionState.Withdrawn, (await OkAsync(sb, "engineering_withdraw", new { requestId = back }))["request"]!["state"]!.GetValue<string>());
        Assert.Equal(DecisionState.Open, Kept(await AskAsync("a", "b")).State);
    }

    [Fact]
    public async Task A_question_of_scope_goes_to_the_lead_one_that_is_unclear_to_the_person_and_no_task_may_change_more_for_any_of_it()
    {
        await StartAsync(Planned("a"), Planned("b"));
        var (sa, sb, shape) = (SessionOf("a"), SessionOf("b"), Shape());

        // Said to be a question of scope by whoever asks: never put to the peer, and the lead is told.
        var scope = await OkAsync(sb, "engineering_ask_peer", new { requestId = "r1", task = "a", question = "May I change a.txt as well?", kind = "scope" });
        var first = scope["requestId"]!.GetValue<string>();
        Assert.Equal((DecisionState.Escalated, "lead"), (scope["request"]!["state"]!.GetValue<string>(), scope["request"]!["passedTo"]!.GetValue<string>()));
        Assert.Contains("the lead", scope["next"]!.GetValue<string>());
        await ToldAsync(first);
        var toLead = Assert.Single(Messages("lead"));
        Assert.Equal(sb, toLead.From);
        Assert.Contains("May I change a.txt as well?", toLead.Text);
        Assert.Contains("engineering_plan", toLead.Text);
        Assert.Empty(Messages(sa));
        Assert.StartsWith("escalated:", await RefusedAsync(sa, "engineering_decide", new { requestId = first, decision = "Yes, go ahead." }));
        Assert.Equal("passed to the lead", (await OkAsync("lead", "engineering_status"))["requests"]![0]!["stateText"]!.GetValue<string>());

        // Put to the peer, who says it isn't theirs to settle: passed to the lead with why, and whoever asked is told where it went.
        var second = await AskAsync("b", "a");
        await ToldAsync(second);
        var passed = await OkAsync(sa, "engineering_decide", new { requestId = second, decision = "That needs the booking table changed, which neither task covers.", kind = "scope" });
        Assert.Equal((DecisionState.Escalated, "lead", (string?)null), (passed["request"]!["state"]!.GetValue<string>(), passed["request"]!["passedTo"]!.GetValue<string>(), Kept(second).Decision));
        await ToldAsync(second);
        await OutcomeToldAsync(second);
        Assert.Contains(Messages("lead"), m => m.Text.Contains($"Request {second}") && m.Text.Contains("neither task covers"));
        Assert.Contains(sessions.Prompted, p => p.Session == sb && p.Text.Contains($"Request {second}") && p.Text.Contains("went to the lead"));

        // Unclear what is wanted: the person's, as a question of the task that asked, in the run's own way of asking them.
        var carried = host.Relay.Log().Count;
        var unclear = await OkAsync(sb, "engineering_ask_peer", new { requestId = "r3", task = "a", question = "Should a duplicate booking be an error at all?", kind = "ambiguous" });
        var third = unclear["requestId"]!.GetValue<string>();
        Assert.Equal("person", unclear["request"]!["passedTo"]!.GetValue<string>());
        await ToldAsync(third);
        var question = Assert.Single(Run.Questions);
        Assert.Equal((AttemptOf("b").AttemptId, EngineeringQuestion.Open, AttemptStatus.Blocked), (question.AttemptId, question.Status, AttemptOf("b").Status));
        Assert.Contains("Should a duplicate booking be an error at all?", question.Text);
        Assert.True(host.Runs.PageOf(Run)["needsYou"]!.GetValue<bool>());
        Assert.Equal(carried, host.Relay.Log().Count);   // nobody else is told of it
        Assert.True((await Coordinator.SendAsync(new AnswerQuestion(question.QuestionId, "Yes: an error."))).Ok);
        Assert.Equal("Yes: an error.", (await OkAsync(sb, "engineering_status"))["questions"]![0]!["answer"]!.GetValue<string>());
        Assert.Single(Run.Questions);   // asked of the person once

        // Through all of it, what each task covers, who may take it and who has it are exactly what the plan made them.
        Assert.Equal(shape, Shape());
        Assert.Equal(1, Run.PlanRevision);
        // Positive control: the plan is what changes that, and the comparison above sees it when it does.
        await OkAsync("lead", "engineering_plan", new { requestId = "plan-2", expectedPlanRevision = 1, tasks = new[] { Planned("a"), Planned("b", scopes: ["b.txt", "a.txt"]) } });
        Assert.NotEqual(shape, Shape());
    }

    // ---------------------------------------------------------------- LlamaTree closes and starts again

    private async Task<Host> ReopenAsync()
    {
        await Coordinator.DisposeAsync();   // nothing more is taken by what was running
        var next = new Host(data, sessions);
        hosts.Add(next);
        Assert.Empty(await next.Runs.OpenAsync());
        return host = next;
    }

    [Fact]
    public async Task Closed_between_saving_a_request_and_telling_of_it_it_is_told_of_once_and_answered_once_when_opened_again()
    {
        await StartAsync(Planned("a"), Planned("b"));
        var (sa, sb) = (SessionOf("a"), SessionOf("b"));
        // Both have handed in and wait to confirm what was frozen: that is kept as it is when LlamaTree starts again.
        await FreezeAsync("a");
        await FreezeAsync("b");

        // The request is saved, and LlamaTree closes before it has told anyone.
        host.Tells = false;
        var id = await AskAsync("b", "a");
        await host.Dispatches[0].PumpAsync();
        Assert.Equal((DecisionState.Open, true), (Kept(id).State, Kept(id).NotifyPending));
        Assert.Empty(host.Relay.Log());
        Assert.Contains(id, OnDisk());

        // Opened again: told of once, from what was kept.
        await ReopenAsync();
        await ToldAsync(id);
        var told = Assert.Single(Messages(sa));
        Assert.Equal((sb, DecisionState.Open), (told.From, Kept(id).State));
        Assert.Contains($"engineering_decide (requestId {id}", told.Text);
        await host.Dispatches[0].PumpAsync();
        Assert.Single(host.Relay.Log());   // looked at again, and not sent again

        // Answered once, and whoever asked told once.
        Assert.False((await CallAsync(sa, "engineering_decide", new { requestId = id, decision = "409" })).Refused);
        await OutcomeToldAsync(id);
        var held = Held(Run);
        Assert.False((await CallAsync(sa, "engineering_decide", new { requestId = id, decision = "409" })).Refused);   // sent again: the answer already kept
        Assert.Equal((held, DecisionState.Resolved, "409"), (Held(Run), Kept(id).State, Kept(id).Decision));
        Assert.Single(Messages(sb));
        Assert.Equal(2, host.Relay.Log().Count);

        // Opened once more: there is nothing left to tell, and nothing is told.
        var kept = Kept(id);
        await ReopenAsync();
        await host.Dispatches[0].PumpAsync();
        Assert.Empty(host.Relay.Log());
        Assert.DoesNotContain(sessions.Prompted, p => p.Text.Contains($"Request {id}"));
        Assert.Equal(kept, Kept(id));
    }

    [Fact]
    public async Task Closed_while_the_workers_were_at_work_the_request_is_withdrawn_and_an_answer_after_changes_nothing()
    {
        await StartAsync(Planned("a"), Planned("b"));
        var sa = SessionOf("a");
        host.Tells = false;
        var id = await AskAsync("b", "a");
        Assert.Equal(DecisionState.Open, Kept(id).State);

        // Nobody knows what became of the sessions at work, so their tasks are held for the person; the request went with them.
        await ReopenAsync();
        Assert.Equal((WorkStatus.Interrupted, WorkStatus.Interrupted), (TaskOf("a").Status, TaskOf("b").Status));
        var gone = Kept(id);
        Assert.Equal((DecisionState.Withdrawn, false, false), (gone.State, gone.NotifyPending, gone.OutcomePending));
        Assert.Contains("no longer has the task \"b\"", gone.Note);
        await host.Dispatches[0].PumpAsync();
        Assert.Empty(host.Relay.Log());   // nobody is told of a request that no longer stands

        var late = await CallAsync(sa, "engineering_decide", new { requestId = id, decision = "409" });
        Assert.True(late.Refused, late.Text);
        Assert.Equal(gone, Kept(id));
    }

    // ---------------------------------------------------------------- the rules where they meet the run

    [Fact]
    public async Task A_refusal_that_leaves_a_request_stale_is_saved_and_told_and_any_other_refusal_saves_nothing()
    {
        var (s, run) = EngineeringPeerDecisionTests.Team();
        var at = new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);
        // A request kept under a plan the run is no longer at, as only a file from elsewhere could hold it: nothing brought it in line yet.
        var open = TaskDecisions.Open([], run, new OpenDecision("q1", "s-ui", "api", Question), at);
        run.Decisions = [open.Decision! with { PlanRevision = run.PlanRevision - 1 }];
        var (saved, told) = (new List<EngineeringRun>(), 0);
        await using var coordinator = new EngineeringCoordinator(run, s, save: r => { saved.Add(r); return Task.CompletedTask; });
        coordinator.Committed += _ => told++;

        // From someone it wasn't put to: refused, nothing changed, nothing saved.
        var other = await coordinator.SendAsync(new AnswerPeer("s-ui", "q1", "409"));
        Assert.Equal((false, "not_yours", false, 0, 0), (other.Ok, other.Code, other.Changed, saved.Count, told));

        // From whoever was asked, too late: refused, and the request is left stale, which is saved and told as any change is.
        var version = coordinator.Run.Version;
        var late = await coordinator.SendAsync(new AnswerPeer("s-api", "q1", "409"));
        Assert.Equal((false, "stale_request", true, 1, 1), (late.Ok, late.Code, late.Changed, saved.Count, told));
        var stale = Assert.Single(coordinator.Run.Decisions);
        Assert.Equal((DecisionState.Stale, (string?)null, version + 1, version + 1), (stale.State, stale.Decision, coordinator.Run.Version, late.Version));
        Assert.Equal(DecisionState.Stale, Assert.Single(saved[0].Decisions).State);

        // Sent again: it is stale already, and nothing more is saved.
        var again = await coordinator.SendAsync(new AnswerPeer("s-api", "q1", "409"));
        Assert.Equal((false, DecisionState.Stale, 1, 1), (again.Ok, again.Code, saved.Count, told));

        // A save that fails leaves it as it was, and says so.
        var (s2, run2) = EngineeringPeerDecisionTests.Team();
        run2.Decisions = [TaskDecisions.Open([], run2, new OpenDecision("q1", "s-ui", "api", Question), at).Decision! with { PlanRevision = run2.PlanRevision - 1 }];
        await using var failing = new EngineeringCoordinator(run2, s2, save: _ => Task.FromException(new IOException("The disk is full.")));
        Assert.Equal("not_saved", (await failing.SendAsync(new AnswerPeer("s-api", "q1", "409"))).Code);
        Assert.Equal(DecisionState.Open, Assert.Single(failing.Run.Decisions).State);
    }

    [Fact]
    public void Every_change_to_the_run_brings_its_requests_in_line_and_one_that_changes_nothing_of_theirs_leaves_them_alone()
    {
        var (s, run) = EngineeringPeerDecisionTests.Team();
        var at = new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);
        EngineeringResult Ok(EngineeringResult r) { Assert.True(r.Ok, r.Code + ": " + r.Message); return r; }
        var ui = run.ActiveIn("s-ui")!;
        var asked = Ok(s.Apply(run, new AskPeer("r1", ui.WorkerId, "s-ui", "api", Question), at));
        Assert.Equal((EngineeringScheduler.DecisionIdOf(run, "worker:" + ui.WorkerId, "r1"), DecisionState.Open), (asked.DecisionId, asked.DecisionState));
        // The same call again is the answer already given; the same id from the other worker is its own request.
        Assert.True(s.Apply(run, new AskPeer("r1", ui.WorkerId, "s-ui", "api", Question), at) is { Ok: true, Replayed: true });
        Assert.NotEqual(asked.DecisionId, EngineeringScheduler.DecisionIdOf(run, "worker:" + run.ActiveIn("s-api")!.WorkerId, "r1"));

        // Time passing, numbers read: nothing of the request's changes.
        var kept = run.Decisions[0];
        Ok(s.Apply(run, new Tick(), at.AddMinutes(1)));
        Ok(s.Apply(run, new PeerNotified(asked.DecisionId!, DecisionNotice.Request), at.AddMinutes(1)));
        Assert.Equal(kept with { NotifyPending = false }, run.Decisions[0]);
        Assert.True(s.Apply(run, new PeerNotified(asked.DecisionId!, DecisionNotice.Request), at.AddMinutes(1)) is { Ok: true, Replayed: true });

        // The run is stopped: the request is withdrawn in the same change, with why.
        Ok(s.Apply(run, new Cancel(), at.AddMinutes(2)));
        Assert.Equal((DecisionState.Withdrawn, "The run was stopped."), (run.Decisions[0].State, run.Decisions[0].Note));
        Assert.Equal("cancelled", s.Apply(run, new AskPeer("r2", ui.WorkerId, "s-ui", "api", Question), at.AddMinutes(3)).Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_reviewer_is_not_asked_by_an_author_nor_answered_by_one_while_the_run_keeps_its_reviews_independent(bool independent)
    {
        var (s, run, reviews) = EngineeringPeerDecisionTests.UnderReview();
        var at = new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);
        run.Limits.IndependentReview = independent;
        // Someone who wrote is at work again while the candidate is under review, as when it is being mended: put so by
        // hand, since only the rule between the two is looked at here.
        var writing = run.Tasks.Single(t => t.Key == "a");
        var go = run.Attempt(writing.CurrentAttemptId)!;
        (writing.Status, go.Status) = (WorkStatus.Running, AttemptStatus.Running);
        var (reviewer, review) = (run.ActiveIn("review-0")!, TaskDecisions.Alias(run, reviews[0]));

        // Two reviewers of one candidate: never, whatever the option says.
        var pair = s.Apply(run, new AskPeer("r1", reviewer.WorkerId, "review-0", TaskDecisions.Alias(run, reviews[1]), "What did you find?"), at);
        Assert.Equal((EngineeringScheduler.KeptApart, ReviewContact.Reviewers), (pair.Code, pair.Message));

        // A reviewer asks an author (whose answer would be an author's words to a reviewer), and an author asks a reviewer.
        var toAuthor = s.Apply(run, new AskPeer("r3", reviewer.WorkerId, "review-0", "a", "Why is it done this way?"), at);
        var answered = toAuthor.Ok ? s.Apply(run, new AnswerPeer("writer-1", toAuthor.DecisionId!, "Because."), at) : null;
        var toReviewer = s.Apply(run, new AskPeer("r2", go.WorkerId, "writer-1", review, "Is the naming all right?"), at);
        if (independent)
        {
            Assert.Equal((EngineeringScheduler.KeptApart, ReviewContact.Author), (toReviewer.Code, toReviewer.Message));
            Assert.Equal(EngineeringScheduler.KeptApart, toAuthor.Code);
            Assert.Contains("engineering_question", toAuthor.Message);
            Assert.Empty(run.Decisions);
            // And one that was asked before the option could stop it is not answered across the line either.
            run.Decisions = [TaskDecisions.Open([], run, new OpenDecision("q9", "review-0", "a", "Why?"), at).Decision!];
            var answer = s.Apply(run, new AnswerPeer("writer-1", "q9", "Because."), at);
            Assert.Equal((EngineeringScheduler.KeptApart, ReviewContact.Author, DecisionState.Open), (answer.Code, answer.Message, run.Decisions[0].State));
        }
        else
        {
            // Off: as a run has always been, the two may be in touch.
            Assert.True(toReviewer.Ok && toAuthor.Ok && answered!.Ok, toReviewer.Message + toAuthor.Message + answered?.Message);
            Assert.Equal(DecisionState.Resolved, run.Decisions.Single(d => d.RequestId == toAuthor.DecisionId).State);
            Assert.Equal(DecisionState.Open, run.Decisions.Single(d => d.RequestId == toReviewer.DecisionId).State);
        }
    }

    // ---------------------------------------------------------------- an older run, and the relay

    [Fact]
    public void A_run_kept_in_the_format_before_opens_with_no_requests_and_its_reviews_not_kept_independent()
    {
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        var (_, run) = EngineeringPeerDecisionTests.Team();
        // As a LlamaTree writing format 3 kept it: none of what format 4 adds is in the file.
        var node = JsonSerializer.SerializeToNode(run, EngineeringRun.Json)!.AsObject();
        node["schemaVersion"] = 3;
        Assert.True(node.Remove("decisions"));
        Assert.True(node["limits"]!.AsObject().Remove("independentReview"));
        var path = store.PathOf(run.RunId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var was = node.ToJsonString();
        File.WriteAllText(path, was);

        var (found, problems) = store.Load();
        var opened = Assert.Single(found);
        Assert.Empty(problems);
        Assert.Equal(was, File.ReadAllText(path));   // opening it writes nothing
        Assert.Equal((3, 3, 0, false), (opened.SchemaVersion, opened.UpgradedFrom, opened.Decisions.Count, opened.Limits.IndependentReview));
        // It is shown as a run with no requests, and goes on as any run: its workers can ask from here on.
        Assert.Empty(EngineeringBoard.Page(opened)["requests"]!.AsArray());
        Assert.False(EngineeringBoard.Page(opened)["independentReview"]!.GetValue<bool>());
        var asked = new EngineeringScheduler().Apply(opened, new AskPeer("r1", opened.ActiveIn("s-ui")!.WorkerId, "s-ui", "api", Question), DateTime.UtcNow);
        Assert.True(asked.Ok, asked.Message);

        // Saved in this format, with the file as it was put beside it, once.
        store.Save(opened);
        var aside = Path.Combine(Path.GetDirectoryName(path)!, "run.v3.json");
        Assert.Equal(was, File.ReadAllText(aside));
        Assert.Equal(EngineeringRun.CurrentSchema, JsonNode.Parse(File.ReadAllText(path))!["schemaVersion"]!.GetValue<int>());
        var again = Assert.Single(store.Load().Runs);
        Assert.Equal((EngineeringRun.CurrentSchema, 3, DecisionState.Open), (again.SchemaVersion, again.UpgradedFrom, Assert.Single(again.Decisions).State));
        Assert.Equal(Assert.Single(opened.Decisions), again.Decisions[0]);   // a request reads back exactly as it was kept
        store.Save(again);
        Assert.Equal(was, File.ReadAllText(aside));
    }

    [Fact]
    public void The_start_takes_independent_review_only_when_it_is_asked_for()
    {
        static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);
        string[] installed = ["claude", "codex"];
        Assert.False(new EngineeringLimits().IndependentReview);
        Assert.False(EngineeringBoard.Start(Json(new { goal = "g", writer = "codex", checks = "x" }), installed).Limits!.IndependentReview);
        Assert.False(EngineeringBoard.Start(Json(new { goal = "g", writer = "codex", checks = "x", independentReview = "yes" }), installed).Limits!.IndependentReview);
        Assert.True(EngineeringBoard.Start(Json(new { goal = "g", writer = "codex", checks = "x", independentReview = true }), installed).Limits!.IndependentReview);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_a_run_keeps_apart_is_refused_by_name_and_by_the_relay_and_with_the_option_off_that_is_two_reviewers_and_nothing_more(bool independent)
    {
        using var temp = new TempFolder();
        var (_, run, _) = EngineeringPeerDecisionTests.UnderReview();
        run.Limits.IndependentReview = independent;
        new EngineeringStore(temp.Path).Save(run);
        var runs = new EngineeringRuns(temp.Path);
        Assert.Empty(await runs.OpenAsync());
        Assert.Equal(independent, Assert.Single(runs.All).Limits.IndependentReview);

        string[] everyone = ["lead", "writer-1", "review-0", "review-1", "someone"];
        RelayHub Hub(bool hooked)
        {
            var policy = new RelayPolicy(null);
            policy.Set(RelayPolicy.Anyone, RelayPolicy.Anyone, RelayDecision.Allow);
            var hub = new RelayHub(policy);
            if (hooked) hub.Refusal = (from, to) => runs.Contact(from.Id, to.Id);   // as the app sets it
            hub.SetPeers(everyone.Select(id => new RelayPeer(id, id, "p", "p", "Claude", true)));
            return hub;
        }
        var relay = Hub(hooked: true);
        var mcp = new PanelMcp(new PanelStore(temp.File("panels.json")), relay, engineering: runs);
        var n = 0;
        async Task<(bool Refused, string Text)> SendAsync(string from, string to)
        {
            var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++n, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "send_message", ["arguments"] = new JsonObject { ["to"] = to, ["text"] = "A word." } } };
            var reply = (await mcp.HandleAsync(from, JsonDocument.Parse(message.ToJsonString()).RootElement, default))!;
            return (reply["result"]!["isError"]!.GetValue<bool>(), reply["result"]!["content"]![0]!["text"]!.GetValue<string>());
        }

        // What a run has always refused, written out: two reviewers of one candidate, either way, and nobody else.
        static bool Reviews(string id) => id.StartsWith("review-", StringComparison.Ordinal);
        string? Expected(string from, string to) =>
            Reviews(from) && Reviews(to) ? ReviewContact.Reviewers
            : !independent || !Reviews(to) ? null
            : from == "lead" ? ReviewContact.Lead : from == "writer-1" ? ReviewContact.Author : null;

        var refusals = 0;
        foreach (var from in everyone)
            foreach (var to in everyone.Where(t => t != from))
            {
                var expected = Expected(from, to);
                refusals += expected == null ? 0 : 1;
                Assert.Equal(expected, runs.Contact(from, to));
                // The tool says so by name before anything is sent.
                var (refused, text) = await SendAsync(from, to);
                Assert.True(refused == (expected != null) && (expected == null ? text.StartsWith("Delivered", StringComparison.Ordinal) : text == expected), $"{from} to {to}: {text}");
                // And the relay refuses it whichever way it is sent (a plugin's frame, a message that waited), in the same words.
                if (expected != null) Assert.Equal(expected, Assert.Throws<RelayException>(() => relay.Send(from, to, "A word.")).Message);
                else Assert.Equal(SendOutcome.Delivered, relay.Send(from, to, "A word.").Outcome);
            }
        Assert.Equal(independent ? 6 : 2, refusals);   // both cases were met: the comparison had something to refuse and something to carry

        // With no run at all (the preview off, nothing kept): the relay with the hook carries exactly what it carries without.
        using var off = new TempFolder();
        var none = new EngineeringRuns(off.Path);
        Assert.False(none.Enabled);
        var (plain, hooked) = (Hub(hooked: false), Hub(hooked: false));
        hooked.Refusal = (from, to) => none.Contact(from.Id, to.Id);
        foreach (var from in everyone)
            foreach (var to in everyone.Where(t => t != from))
                Assert.Equal(plain.Send(from, to, "A word.").Outcome, hooked.Send(from, to, "A word.").Outcome);
        foreach (var session in everyone) Assert.Equal(plain.Read(session).Select(m => (m.From, m.Text)), hooked.Read(session).Select(m => (m.From, m.Text)));
    }
}
