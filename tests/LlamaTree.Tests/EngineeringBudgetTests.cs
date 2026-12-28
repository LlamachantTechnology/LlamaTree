using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Sessions;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;
using Bench = LlamaTree.Tests.EngineeringReliabilityTests.Bench;
using Fixture = LlamaTree.Tests.EngineeringVerificationTests.Fixture;

namespace LlamaTree.Tests;

/// <summary>
/// What a run keeps back and what it stops at: a session held from the writers for the reviews where the profile's
/// sessions are the limit; a budget in tokens or minutes that, once reached, gives no new work out, keeps what was in
/// hand as a commit and leaves the run to the person, neither failed nor passed, until they raise it; the copies with a
/// file broken that a failure already makes pointless, left out and said to be; and that no result of a check is
/// ever taken over from another run. Beside each, the run where it doesn't apply. Time is given, never waited for.
/// </summary>
public class EngineeringBudgetTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    // ---------------------------------------------------------------- the rule by itself

    private static EngineeringRun Counted(long? budget, params (string Session, long? Used)[] sessions)
    {
        var run = new EngineeringRun { RunId = "run", LeadSessionId = "lead", StartedAt = T0, Limits = new EngineeringLimits { TokenBudget = budget } };
        foreach (var (session, used) in sessions)
        {
            run.Attempts.Add(new EngineeringAttempt { AttemptId = "a-" + session, TaskId = "t", WorkerId = "w-" + session, SessionId = session });
            if (used is { } n) run.Ledger.Add(new SessionUsage { Session = session, Role = "Writer", Used = new TokenUse(n, 0, 0) });
        }
        return run;
    }

    [Fact]
    public void A_token_budget_is_reached_by_what_is_counted_and_what_cant_be_counted_is_said_and_never_taken_for_nothing()
    {
        // No budget: never reached, and nothing is said of one.
        Assert.Null(RunBudget.Reached(Counted(null, ("s1", 5_000_000)), T0.AddDays(30)));
        Assert.Null(RunBudget.Json(Counted(null, ("s1", 5_000_000))));
        Assert.Null(RunBudget.Text(Counted(null)));

        // Within, at, and past it.
        Assert.Null(RunBudget.Reached(Counted(10_000, ("s1", 4_000), ("s2", 5_999)), T0));
        var at = RunBudget.Reached(Counted(10_000, ("s1", 4_000), ("s2", 6_000)), T0);
        Assert.Equal((RunBudget.Tokens, "The run's token budget is 10,000, and 10,000 are counted."), (at!.Value.Kind, at.Value.Why));
        Assert.Equal(RunBudget.Tokens, RunBudget.Reached(Counted(10_000, ("s1", 40_000)), T0)!.Value.Kind);

        // A session whose agent doesn't say what it used is outside the count: said beside the budget, and with the reason when it is reached.
        var part = Counted(10_000, ("s1", 4_000), ("s2", null));
        Assert.Null(RunBudget.Reached(part, T0));
        Assert.Contains("1 session is outside what can be counted", RunBudget.Outside(part));
        Assert.Contains("unknown, not nothing", RunBudget.Outside(part));
        Assert.Equal((4_000L, 1, 1), (RunBudget.Json(part)!["tokensCounted"]!.GetValue<long>(), RunBudget.Json(part)!["sessionsCounted"]!.GetValue<int>(), RunBudget.Json(part)!["sessionsNotCounted"]!.GetValue<int>()));
        Assert.Contains("1 session is outside what can be counted", RunBudget.Json(part)!["outsideTheCount"]!.GetValue<string>());
        Assert.Contains("1 session is outside what can be counted", RunBudget.Text(part));
        var partReached = RunBudget.Reached(Counted(10_000, ("s1", 12_000), ("s2", null)), T0);
        Assert.Contains("12,000 are counted. 1 session is outside what can be counted", partReached!.Value.Why);

        // None counted at all: not nought. The budget can't be reached by what can't be counted, and that is said.
        var none = Counted(10_000, ("s1", null), ("s2", null));
        Assert.Null(RunBudget.Reached(none, T0));
        Assert.Null(RunBudget.Json(none)!["tokensCounted"]);
        Assert.Contains("None of the sessions is counted (2 took part", RunBudget.Text(none));
        Assert.Contains("this budget can't be reached by what can't be counted", RunBudget.Text(none));
        Assert.DoesNotContain(" 0 tokens", RunBudget.Text(none));
    }

    [Fact]
    public void A_time_budget_is_reached_by_the_clock_from_when_the_run_began()
    {
        var run = new EngineeringRun { RunId = "run", StartedAt = T0, Limits = new EngineeringLimits { BudgetMinutes = 30 } };
        Assert.Null(RunBudget.Reached(run, T0.AddMinutes(29).AddSeconds(59)));
        var reached = RunBudget.Reached(run, T0.AddMinutes(30));
        Assert.Equal((RunBudget.Minutes, "The run's time budget is 30 minutes by the clock from when it began, and 30 have gone by."), (reached!.Value.Kind, reached.Value.Why));
        Assert.Equal("30 minutes", RunBudget.Words(run.Limits));
        // Both chosen: whichever is reached first, tokens named first when both are.
        (run.Limits.TokenBudget, run.Limits.BudgetMinutes) = (5_000, 30);
        Assert.Equal("5,000 tokens and 30 minutes", RunBudget.Words(run.Limits));
        Assert.Equal(RunBudget.Minutes, RunBudget.Reached(run, T0.AddHours(1))!.Value.Kind);
        // A run with no start noted has no clock to be held to.
        Assert.Null(RunBudget.Reached(new EngineeringRun { Limits = new EngineeringLimits { BudgetMinutes = 1 } }, T0.AddDays(1)));
    }

    // ---------------------------------------------------------------- the scheduler at the budget

    private static EngineeringScheduler Scheduler()
    {
        var (n, h) = (0, 0);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
    }

    private static EngineeringRun NewRun(int? minutes = null, long? tokens = null)
    {
        return new EngineeringRun
        {
            RunId = "run", LeadSessionId = "lead", BaseCommit = "base", StartedAt = T0,
            Limits = new EngineeringLimits { MaxActive = 3, FixRounds = 0, BudgetMinutes = minutes, TokenBudget = tokens },
            Checks = [new CheckProfile { Id = "tests", Name = "Tests", Version = 2 }],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 2 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true }],
        };
    }

    private static PlannedTask Planned(string key, params string[] after) => new()
    {
        Key = key, Title = "Do " + key, AllowedRoleIds = ["writer"], DependsOn = [.. after], WriteScopes = [key + "/"], Acceptance = [key + " works"],
    };

    private static EngineeringTask Of(EngineeringRun run, string key) => run.Tasks.Single(t => t.Key == key);
    private static EngineeringAttempt Now(EngineeringRun run, string key) => run.Attempt(Of(run, key).CurrentAttemptId)!;

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static int request;
    private static string Id() => "b" + Interlocked.Increment(ref request);

    private static void Start(EngineeringScheduler s, EngineeringRun run, string key, DateTime at)
    {
        var a = Now(run, key);
        Ok(s.Apply(run, new Provisioned(a.AttemptId, "C:/work/" + key, "base"), at));
        Ok(s.Apply(run, new OperationDone(run.Operations.Single(o => o.Kind == EngineeringOperation.Launch && o.AttemptId == a.AttemptId).OperationId, "session-" + key), at));
        Ok(s.Apply(run, new Acknowledge(a.AttemptId), at));
    }

    private static List<EngineeringOperation> BudgetOps(EngineeringRun run) => [.. run.Operations.Where(o => o.Kind == EngineeringOperation.Budget && o.State == EngineeringOperation.PendingState)];

    [Fact]
    public void At_its_budget_a_run_gives_no_new_work_out_keeps_what_was_in_hand_and_goes_on_only_when_the_person_raises_it()
    {
        var (s, run) = (Scheduler(), NewRun(minutes: 30));
        Ok(s.Apply(run, new SubmitPlan(Id(), 0, new PlanProposal { Tasks = [Planned("a"), Planned("b"), Planned("c", "a")] }), T0));
        Start(s, run, "a", T0);
        Start(s, run, "b", T0);
        // Within it: the clock is asked at every change, and nothing stops.
        Ok(s.Apply(run, new Tick(), T0.AddMinutes(29)));
        Assert.Empty(run.BudgetStops);
        Assert.Null(RunBudget.Stopped(run));

        // Reached. Noted once, with both goes in hand to be stopped and kept; nothing is failed.
        var at = T0.AddMinutes(30);
        Ok(s.Apply(run, new Tick(), at));
        var stop = Assert.Single(run.BudgetStops);
        Assert.Equal((RunBudget.Minutes, at, null), (stop.Kind, stop.At, stop.RaisedAt));
        Assert.Equal(["Do a", "Do b"], stop.Recoverable.Select(k => k.Title).Order());
        Assert.Equal(2, BudgetOps(run).Count);
        Ok(s.Apply(run, new Tick(), at.AddMinutes(1)));
        Assert.Single(run.BudgetStops);   // not noted again while it stands
        Assert.DoesNotContain(run.Attempts, a => a.Status == AttemptStatus.Failed);
        Assert.DoesNotContain(run.Tasks, t => t.Status == WorkStatus.Failed);

        // Work that is being handed in is work done, and is recorded: a's worker hands in, and its result is taken.
        var a = Now(run, "a");
        var handed = s.Apply(run, new SubmitResult(Id(), a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done"), at.AddMinutes(1));
        Assert.True(handed.Ok, handed.Message);
        Ok(WriterHandIn.Record(s, run, a.AttemptId, "commit-a", at.AddMinutes(1)));
        Assert.Equal(WorkStatus.Accepted, Of(run, "a").Status);
        // What was to be kept of a is told afterwards: noted with the stop, and a's result is left as it is.
        Ok(s.Apply(run, new Finish(BudgetOps(run).Single(o => o.AttemptId == a.AttemptId).OperationId, new BudgetHeld(a.AttemptId, null, null, "It was handed in meanwhile.")), at.AddMinutes(1)));
        Assert.Equal((WorkStatus.Accepted, "commit-a"), (Of(run, "a").Status, Of(run, "a").OutputCommit));

        // But nothing new is given out: c, which a's result makes ready, has nobody, and nobody can take it.
        Assert.Equal(WorkStatus.Ready, Of(run, "c").Status);
        Assert.DoesNotContain(run.Attempts, x => x.TaskId == Of(run, "c").Id);
        var claim = s.Apply(run, new ClaimTask(Id(), a.WorkerId, Of(run, "c").Id), at.AddMinutes(1));
        Assert.Equal((false, EngineeringScheduler.BudgetReached), (claim.Ok, claim.Code));

        // b is stopped and kept: held as interrupted with where its work is, which is not a failure.
        var b = Now(run, "b");
        Ok(s.Apply(run, new Finish(BudgetOps(run).Single().OperationId, new BudgetHeld(b.AttemptId, "0123456789abcdef0123456789abcdef01234567", "refs/llamatree/run/budget-" + b.AttemptId, "Its session was stopped. What it had written is kept as that commit.")), at.AddMinutes(2)));
        Assert.Equal((WorkStatus.Interrupted, AttemptStatus.Interrupted), (Of(run, "b").Status, b.Status));
        Assert.StartsWith("The run reached its budget, so this was stopped: not a failure.", Of(run, "b").Note);
        var kept = stop.Recoverable.Single(k => k.AttemptId == b.AttemptId);
        Assert.Equal(("0123456789abcdef0123456789abcdef01234567", "refs/llamatree/run/budget-" + b.AttemptId, "C:/work/b"), (kept.Commit, kept.Ref, kept.Folder));
        // The run is the person's to decide on; its result is nothing yet, neither failed nor passed.
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(run));
        Assert.Equal((ResultLabel.None, "at its budget: waiting for you to decide"), (ResultDecision.Of(run).Label, EngineeringBoard.Place(run)));
        Assert.True(EngineeringBoard.NeedsPerson(run));
        Assert.Contains("BUDGET REACHED", RunBudget.Text(run));
        Assert.Contains("not a failure and not a pass", RunBudget.Text(run));
        Assert.Contains("\"Do b\" as commit 0123456789abcdef0123456789abcdef01234567", RunBudget.Text(run));

        // Raising it: only for the stop that was shown, and only to more than is used.
        var later = at.AddMinutes(10);
        var other = s.Apply(run, new RaiseBudget(null, 600, new BudgetBinding("run", "another")), later);
        Assert.Equal((false, EngineeringScheduler.StaleBudget), (other.Ok, other.Code));
        var tooLow = s.Apply(run, new RaiseBudget(null, 35, new BudgetBinding("run", stop.Id)), later);
        Assert.Equal((false, EngineeringScheduler.BudgetNotRaised), (tooLow.Ok, tooLow.Code));
        Assert.Contains("would be at its budget still", tooLow.Message);
        var outOfRange = s.Apply(run, new RaiseBudget(5, 600, new BudgetBinding("run", stop.Id)), later);
        Assert.Equal((false, EngineeringScheduler.BudgetNotRaised), (outOfRange.Ok, outOfRange.Code));
        Assert.Equal((30, null, null), (run.Limits.BudgetMinutes, run.Limits.TokenBudget, stop.RaisedAt));   // nothing was changed by any of them
        Assert.Equal(WorkStatus.Ready, Of(run, "c").Status);

        var decisions = run.Interventions;
        Ok(s.Apply(run, new RaiseBudget(null, 600, new BudgetBinding("run", stop.Id)), later));
        Assert.Equal((600, later, "600 minutes", decisions + 1), (run.Limits.BudgetMinutes, stop.RaisedAt, stop.RaisedTo, run.Interventions));
        Assert.Null(RunBudget.Stopped(run));
        // The work goes on: b is given out again (what was kept of it stays noted), and c has someone.
        Assert.True(WorkStatus.Held(Of(run, "b").Status));
        Assert.NotEqual(b.AttemptId, Of(run, "b").CurrentAttemptId);
        Assert.True(WorkStatus.Held(Of(run, "c").Status));
        Assert.Equal("0123456789abcdef0123456789abcdef01234567", run.BudgetStops[0].Recoverable.Single(k => k.TaskId == Of(run, "b").Id).Commit);
        Assert.Contains("Reached before (minutes), and raised by you to 600 minutes.", RunBudget.Text(run));
        // Asked again, there is nothing to raise.
        var again = s.Apply(run, new RaiseBudget(null, 900, new BudgetBinding("run", stop.Id)), later);
        Assert.Equal((false, EngineeringScheduler.BudgetNotReached), (again.Ok, again.Code));
    }

    [Fact]
    public void Without_a_budget_the_same_run_at_the_same_time_stops_at_nothing_and_a_token_budget_is_reached_by_what_is_counted()
    {
        // The same plan and clock with no budget: both write on, and nothing is noted.
        var (s, run) = (Scheduler(), NewRun());
        Ok(s.Apply(run, new SubmitPlan(Id(), 0, new PlanProposal { Tasks = [Planned("a"), Planned("b")] }), T0));
        Start(s, run, "a", T0);
        Start(s, run, "b", T0);
        Ok(s.Apply(run, new Tick(), T0.AddMinutes(44)));
        Assert.Empty(run.BudgetStops);
        Assert.Empty(BudgetOps(run));
        Assert.Equal((WorkStatus.Running, WorkStatus.Running), (Of(run, "a").Status, Of(run, "b").Status));

        // Tokens: counted from the readings; the session that isn't counted is said to be outside it when it is reached.
        var (s2, counted) = (Scheduler(), NewRun(tokens: 10_000));
        Ok(s2.Apply(counted, new SubmitPlan(Id(), 0, new PlanProposal { Tasks = [Planned("a"), Planned("b")] }), T0));
        Start(s2, counted, "a", T0);
        Start(s2, counted, "b", T0);
        Ok(s2.Apply(counted, new RecordUsage([new UsageReading("session-a", 1, T0, new TokenUse(6_000, 0, 500), Role: "Writer")]), T0));
        Assert.Null(RunBudget.Stopped(counted));
        Ok(s2.Apply(counted, new RecordUsage([new UsageReading("session-a", 2, T0, new TokenUse(9_000, 0, 1_200), Role: "Writer")]), T0));
        var stop = RunBudget.Stopped(counted)!;
        Assert.Equal(RunBudget.Tokens, stop.Kind);
        Assert.Contains("The run's token budget is 10,000, and 10,200 are counted. 1 session is outside what can be counted", stop.Why);
        Assert.Equal(2, BudgetOps(counted).Count);
        // Raised to more than is counted, or taken away: either carries it on. Less than is counted doesn't.
        foreach (var a in new[] { "a", "b" })
            Ok(s2.Apply(counted, new Finish(BudgetOps(counted).First().OperationId, new BudgetHeld(Now(counted, a).AttemptId, null, null, "It had changed nothing yet.")), T0));
        Assert.Equal((false, EngineeringScheduler.BudgetNotRaised), (s2.Apply(counted, new RaiseBudget(10_100, null), T0).Ok, s2.Apply(counted, new RaiseBudget(10_100, null), T0).Code));
        Ok(s2.Apply(counted, new RaiseBudget(null, null), T0));
        Assert.Equal((null, "no budget"), (counted.Limits.TokenBudget, stop.RaisedTo));
        Assert.True(WorkStatus.Held(Of(counted, "a").Status) && WorkStatus.Held(Of(counted, "b").Status));
    }

    // ---------------------------------------------------------------- how a budget is chosen and raised, as the window sends it

    private static JsonElement Message(object message) => JsonDocument.Parse(JsonSerializer.Serialize(message)).RootElement;

    [Fact]
    public void A_start_takes_a_budget_only_where_one_is_given_and_the_windows_decision_raises_the_one_that_was_shown()
    {
        string[] installed = ["claude", "codex"];
        Assert.Equal((null, null), (EngineeringBoard.Start(Message(new { goal = "Do it.", writer = "codex", checks = "dotnet build" }), installed).Limits!.TokenBudget, new EngineeringLimits().BudgetMinutes));
        var both = EngineeringBoard.Start(Message(new { goal = "Do it.", writer = "codex", checks = "dotnet build", tokenBudget = 250000, budgetMinutes = 90 }), installed).Limits!;
        Assert.Equal((250000L, 90), (both.TokenBudget, both.BudgetMinutes));
        var typed = EngineeringBoard.Start(Message(new { goal = "Do it.", writer = "codex", checks = "dotnet build", tokenBudget = "", budgetMinutes = "45" }), installed).Limits!;
        Assert.Equal((null, 45), (typed.TokenBudget, typed.BudgetMinutes));
        foreach (var bad in new object[] { new { goal = "Do it.", writer = "codex", checks = "dotnet build", tokenBudget = 10 }, new { goal = "Do it.", writer = "codex", checks = "dotnet build", budgetMinutes = 0 }, new { goal = "Do it.", writer = "codex", checks = "dotnet build", budgetMinutes = "soon" } })
            Assert.Contains("or left empty for none", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Message(bad), installed)).Message);
        // Kept with the run, and read back; a run kept before there were budgets has none.
        var kept = JsonSerializer.Deserialize<EngineeringRun>(JsonSerializer.Serialize(new EngineeringRun { RunId = "r", Limits = both }, EngineeringRun.Json), EngineeringRun.Json)!;
        Assert.Equal((250000L, 90), (kept.Limits.TokenBudget, kept.Limits.BudgetMinutes));
        var old = JsonSerializer.Deserialize<EngineeringRun>("""{ "runId": "old", "limits": { "maxActive": 3 } }""", EngineeringRun.Json)!;
        Assert.Equal((null, null, 0), (old.Limits.TokenBudget, old.Limits.BudgetMinutes, old.BudgetStops.Count));

        // The window's decision: the budget as it is to be, bound to the stop that was on show.
        var raise = Assert.IsType<RaiseBudget>(AppHost.EngineeringDecision(Message(new { action = "raiseBudget", run = "r", tokens = 500000, minutes = "", seenBudget = new { run = "r", stop = "s1" } })));
        Assert.Equal((500000L, null, new BudgetBinding("r", "s1")), (raise.Tokens, raise.Minutes, raise.Seen));
        Assert.Contains("which budget stop", Assert.Throws<ArgumentException>(() => AppHost.EngineeringDecision(Message(new { action = "raiseBudget", run = "r", tokens = 500000 }))).Message);
    }

    // ---------------------------------------------------------------- whole runs: the tools, real Git, played sessions

    private static Task<Bench> StartAsync(string mode, long? tokens = null, int? maxSessions = null, params CheckProfile[] checks) => Bench.StartAsync(new EngineeringStart("Change the library, and flag what was changed.",
        [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 3 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
        checks.Length > 0 ? checks : [EngineeringReliabilityTests.Checks()], new EngineeringLimits { FixRounds = 0, MaxActive = 3, Mode = mode, TokenBudget = tokens }), Project, maxSessions: maxSessions);

    /// <summary>The bench's project, with a second check that passes unless strict.flag is there.</summary>
    private static (string, string)[] Project =>
        [.. EngineeringReliabilityTests.Project, .. Fixture.Script("strict", "if exist strict.flag (echo strict.flag: error: not allowed& exit /b 1)\necho fine\nexit /b 0", "if [ -f strict.flag ]; then echo 'strict.flag: error: not allowed'; exit 1; fi\necho fine")];

    private static object Piece(string key, params string[] scopes) => new { key, title = "Change " + key, allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = scopes, acceptance = new[] { key + " is done" } };

    private static async Task PlanAsync(Bench b, params object[] tasks)
    {
        await b.OkAsync("lead", "engineering_plan", new { requestId = "plan-1", expectedPlanRevision = 0, tasks });
        await b.UntilAsync(() => b.Run.Tasks.Where(t => WorkStatus.Held(t.Status) && t.Kind == TaskKind.Implementation).All(t => b.Attempt(t) is { SessionId: not null, Worktree: not null }) && b.Dispatch.Idle, "the writers' sessions");
    }

    [Fact]
    public async Task Where_the_profile_has_two_sessions_and_someone_reviews_Auto_has_one_writer_and_shows_what_it_holds_back()
    {
        object[] Apart() => [Piece("a", "lib.py", "a.flag"), Piece("b", "b.note"), Piece("c", "c.txt")];

        await using (var b = await StartAsync(RunMode.Auto, maxSessions: 2))
        {
            await PlanAsync(b, Apart());
            Assert.Single(b.Sessions.Started);
            Assert.Equal(1, EngineeringScheduler.AtWork(b.Run));   // never more than the profile has, less what is held back
            var shown = await b.AgreeAsync("Auto where the profile has two sessions", RunStatus.Active);
            Assert.Equal((1, 1, 1), (shown.Page["mode"]!["writersNow"]!.GetValue<int>(), shown.Page["mode"]!["reserve"]!.GetValue<int>(), shown.Page["concurrency"]!["reserve"]!.GetValue<int>()));
            Assert.Equal((2, 1), (shown.Page["concurrency"]!["profileCapacity"]!.GetValue<int>(), shown.Page["concurrency"]!["writersNow"]!.GetValue<int>()));
            Assert.All(shown.All, t => Assert.Contains("runs share 2 sessions, and 1 is held back for this run", t));
            Assert.Contains("because this profile's runs share 2 sessions, and 1 is held back for this run's reviews", shown.Page["mode"]!["reason"]!.GetValue<string>());
            Assert.Contains("Held back for the reviews: 1 of the sessions this profile", b.Runs.PanelOf(b.Run).ToJsonString());
            Assert.StartsWith("Waiting for a writer to be free. Auto: one writer now, though 3 tasks", b.Run.Tasks.First(t => t.Kind == TaskKind.Implementation && t.Status == WorkStatus.Ready).Note);
        }
        // Beside it: the same two sessions as a team (both write, nothing held back, and it says so), and Auto with four (three write, one held back).
        await using (var b = await StartAsync(RunMode.Team, maxSessions: 2))
        {
            await PlanAsync(b, Apart());
            Assert.Equal(2, b.Sessions.Started.Count);
            var shown = await b.AgreeAsync("a team where the profile has two sessions", RunStatus.Active);
            Assert.Equal((2, 0), (shown.Page["mode"]!["writersNow"]!.GetValue<int>(), shown.Page["mode"]!["reserve"]!.GetValue<int>()));
            Assert.Contains("Nothing is held back for the reviews in this mode.", shown.Page["mode"]!["reason"]!.GetValue<string>());
        }
        await using (var b = await StartAsync(RunMode.Auto, maxSessions: 4))
        {
            await PlanAsync(b, Apart());
            Assert.Equal(3, b.Sessions.Started.Count);
            var shown = await b.AgreeAsync("Auto where the profile has four sessions", RunStatus.Active);
            Assert.Equal((3, 1), (shown.Page["mode"]!["writersNow"]!.GetValue<int>(), shown.Page["mode"]!["reserve"]!.GetValue<int>()));
            Assert.Contains("1 of this profile's 4 sessions is held back for this run's reviews.", shown.Page["mode"]!["reason"]!.GetValue<string>());
        }
    }

    [Fact]
    public async Task A_budget_stop_keeps_what_was_in_hand_as_a_commit_lists_it_and_the_work_is_taken_up_again_once_the_budget_is_raised()
    {
        await using var b = await StartAsync(RunMode.Team, tokens: 10_000);
        await PlanAsync(b, Piece("a", "lib.py", "a.flag"), Piece("b", "b.note"));
        var (first, second) = (b.Attempt("a"), b.Attempt("b"));
        // a has written something and not handed it in; b has changed nothing yet.
        File.WriteAllText(Path.Combine(first.Worktree!, "a.flag"), "half done\n");
        var within = await b.AgreeAsync("within its budget", RunStatus.Active);
        Assert.Equal(("within", 10_000L), (within.Page["budget"]!["state"]!.GetValue<string>(), within.Page["budget"]!["tokens"]!.GetValue<long>()));
        Assert.Null(within.Page["budget"]!["stop"]);

        // What a's session says it used takes the run to its budget.
        var told = await b.Coordinator.SendAsync(new RecordUsage([new UsageReading(first.SessionId!, 1, DateTime.UtcNow, new TokenUse(11_000, 0, 1_000), Role: "Writer", Agent: "codex")]));
        Assert.True(told.Ok, told.Message);
        await b.UntilAsync(() => b.Task("a").Status == WorkStatus.Interrupted && b.Task("b").Status == WorkStatus.Interrupted && b.Dispatch.Idle, "both goes to be stopped and kept");

        // Both sessions are stopped. Nothing is failed, nothing recorded as a result, nothing deleted.
        Assert.Contains(first.SessionId!, b.Sessions.Stopped);
        Assert.Contains(second.SessionId!, b.Sessions.Stopped);
        Assert.DoesNotContain(b.Run.Tasks, t => t.Status == WorkStatus.Failed);
        Assert.Null(b.Task("a").OutputCommit ?? b.Task("b").OutputCommit);
        Assert.Equal("half done\n", File.ReadAllText(Path.Combine(first.Worktree!, "a.flag")));
        // What a had written is a commit kept under the run's own references, holding exactly that; b had nothing to keep, and says so.
        var stop = RunBudget.Stopped(b.Run)!;
        var kept = stop.Recoverable.Single(k => k.AttemptId == first.AttemptId);
        Assert.Equal(CandidateBuilder.RefOf(b.RunId, EngineeringDispatch.BudgetName(first.AttemptId)), kept.Ref);
        Assert.Equal(kept.Commit, b.Repo.Git("rev-parse", "--verify", kept.Ref! + "^{commit}").Trim());
        Assert.Equal("half done", b.Repo.Git("show", kept.Commit + ":a.flag").Trim());
        Assert.Equal((null, "Its session was stopped. It had changed nothing yet, so there was nothing to keep."), (stop.Recoverable.Single(k => k.AttemptId == second.AttemptId).Commit, stop.Recoverable.Single(k => k.AttemptId == second.AttemptId).Note));

        // The run is the person's to decide on, neither failed nor passed, and what is kept is listed in every place.
        var stopped = await b.AgreeAsync("at its budget", RunStatus.NeedsDecision);
        Assert.Equal((ResultLabel.None, "reached", true), (stopped.Decision.Label, stopped.Page["budget"]!["state"]!.GetValue<string>(), stopped.Page["needsYou"]!.GetValue<bool>()));
        Assert.All(stopped.All, t => Assert.Contains(kept.Commit!, t));
        Assert.All(stopped.All, t => Assert.Contains("not a failure and not a pass", t));
        Assert.Contains("The run reached its budget, which is neither a failure nor a pass", stopped.View["next"]!.GetValue<string>());
        Assert.Equal("at its budget: waiting for you to decide", stopped.Page["place"]!.GetValue<string>());
        // While it stands nobody is started for anything, and nobody can take a task.
        var sessions = b.Sessions.Started.Count;
        var claim = await b.CallAsync(first.SessionId!, "engineering_claim", new { requestId = "claim-1", taskId = b.Task("b").Id });
        Assert.True(claim.Refused, claim.Text);
        Assert.Equal(sessions, b.Sessions.Started.Count);

        // The person raises it, for the stop the window showed: the work is given out again, in new sessions.
        var raise = AppHost.EngineeringDecision(JsonDocument.Parse(new JsonObject { ["action"] = "raiseBudget", ["run"] = b.RunId, ["tokens"] = 1_000_000, ["minutes"] = "", ["seenBudget"] = stopped.Page["budget"]!["stop"]!["seen"]!.DeepClone() }.ToJsonString()).RootElement);
        var raised = await b.Coordinator.SendAsync(raise);
        Assert.True(raised.Ok, raised.Message);
        await b.UntilAsync(() => new[] { "a", "b" }.All(k => b.Task(k).Status == WorkStatus.Running && b.Attempt(k) is { SessionId: not null, Worktree: not null }) && b.Dispatch.Idle, "the work to be given out again");
        Assert.Equal(sessions + 2, b.Sessions.Started.Count);
        Assert.NotEqual(first.AttemptId, b.Attempt("a").AttemptId);
        // Whoever takes a up is told where the earlier work is kept; it is still there, and its commit can be taken from.
        var brief = b.Sessions.Started.Single(x => x.Id == b.Attempt("a").SessionId).Brief;
        Assert.Contains($"An earlier go at this task was stopped when the run reached its budget", brief);
        Assert.Contains(kept.Commit!, brief);
        Assert.DoesNotContain("An earlier go at this task was stopped", b.Sessions.Started.Single(x => x.Id == b.Attempt("b").SessionId).Brief);
        b.Repo.Git("-C", b.Attempt("a").Worktree!, "checkout", kept.Commit!, "--", "a.flag");
        Assert.Equal("half done\n", File.ReadAllText(Path.Combine(b.Attempt("a").Worktree!, "a.flag")).Replace("\r\n", "\n"));
        var on = await b.AgreeAsync("its budget raised", RunStatus.Active);
        Assert.Equal(("within", 1_000_000L), (on.Page["budget"]!["state"]!.GetValue<string>(), on.Page["budget"]!["tokens"]!.GetValue<long>()));
        Assert.Contains("Reached before (tokens), and raised by you to 1,000,000 tokens.", on.Text);

        // And the run comes to its end as any other: handed in, checked, reviewed, verified.
        File.WriteAllText(Path.Combine(b.Attempt("b").Worktree!, "b.note"), "2\n");
        await b.HandInAsync(b.Task("a"), "hand-a");
        await b.HandInAsync(b.Task("b"), "hand-b");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the reviewer to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var done = await b.AgreeAsync("after a budget stop, reviewed clean", RunStatus.Verified);
        SeenStrictly.ShortByOriginOnly(done.Decision);   // the checks are a script: nothing a budget stop did keeps it from verified
    }

    // ---------------------------------------------------------------- probes a failure makes pointless

    [Fact]
    public async Task Once_one_set_of_checks_has_failed_on_a_commit_no_file_is_broken_for_the_sets_after_it_and_that_is_kept_with_why()
    {
        static CheckProfile Strict() => new() { Id = "strict", Name = "Strict", Version = 1, Steps = [Fixture.Step("strict", tests: false)] };
        static CheckProfile Tests()
        {
            var p = EngineeringReliabilityTests.Checks();
            (p.Id, p.Name) = ("tests", "Tests");
            return p;
        }
        async Task<Bench> CheckedAsync(bool flag, params CheckProfile[] checks)
        {
            var b = await StartAsync(RunMode.Team, checks: checks);
            await PlanAsync(b, Piece("a", "lib.py", "a.flag", "strict.flag"));
            File.WriteAllText(Path.Combine(b.Attempt("a").Worktree!, "a.flag"), "2\n");
            if (flag) File.WriteAllText(Path.Combine(b.Attempt("a").Worktree!, "strict.flag"), "1\n");
            await b.HandInAsync(b.Task("a"), "hand-a");
            await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status is WorkStatus.Accepted or WorkStatus.Failed && b.Dispatch.Idle, "the checks to be in");
            return b;
        }
        EngineeringEvidence Of(Bench b, string profile) => b.Run.Evidence.Last(e => e.ProfileId == profile && e.CandidateCommit == b.Kind(TaskKind.Integration).OutputCommit);

        // The strict set fails first: the tests after it are run (their result is kept), and no copy is broken for them.
        await using (var b = await CheckedAsync(flag: true, Strict(), Tests()))
        {
            var (failed, after) = (Of(b, "strict"), Of(b, "tests"));
            Assert.Equal(CheckOutcome.Failed, failed.Outcome);
            Assert.NotNull(failed.LogRef);
            Assert.True(Verifier.Decides(failed, failed.CandidateCommit));
            Assert.Empty(EngineeringLogs.Probes(after));
            Assert.Null(after.Broke);
            Assert.Contains($"another set had already failed on this very commit (result {failed.EvidenceId}, with its output kept)", after.ProbesSkipped);
            Assert.Contains(after.ProbesSkipped!, after.Reasons!);
            Assert.NotEqual(CheckOutcome.Failed, after.Outcome);
            // What the checks come to is what the failure makes it, and why nothing was broken is shown with the result.
            var shown = await b.AgreeAsync("one set failed, the next not probed", EngineeringScheduler.Status(b.Run));
            Assert.Equal(CheckFact.Failed, shown.Decision.Checks);
            Assert.Contains("No copy with a file broken on purpose was made for these checks", shown.Page.ToJsonString());
            Assert.Contains("No copy with a file broken on purpose was made for these checks", shown.Text);
        }
        // Beside it, the tests first: they pass with nothing decided yet, so a file is broken for them as ever; the strict set then fails.
        await using (var b = await CheckedAsync(flag: true, Tests(), Strict()))
        {
            var (first, failed) = (Of(b, "tests"), Of(b, "strict"));
            Assert.Equal(CheckOutcome.Failed, failed.Outcome);
            Assert.NotEmpty(EngineeringLogs.Probes(first));
            Assert.Null(first.ProbesSkipped);
        }
        // And with nothing failing, both sets as ever: the tests probed, the result verified by its checks.
        await using (var b = await CheckedAsync(flag: false, Strict(), Tests()))
        {
            Assert.Equal((CheckOutcome.Passed, CheckOutcome.Passed), (Of(b, "strict").Outcome, Of(b, "tests").Outcome));
            Assert.NotEmpty(EngineeringLogs.Probes(Of(b, "tests")));
            Assert.Null(Of(b, "tests").ProbesSkipped);
        }
    }

    [Fact]
    public void Only_a_failure_on_the_very_commit_with_its_output_kept_decides()
    {
        EngineeringEvidence E(string outcome, string commit = "c1", string id = "e1", string? log = "log1") => new() { Outcome = outcome, CandidateCommit = commit, EvidenceId = id, LogRef = log };
        foreach (var outcome in new[] { CheckOutcome.Failed, CheckOutcome.ExistingFailure, CheckOutcome.UnclassifiedFailure }) Assert.True(Verifier.Decides(E(outcome), "c1"));
        foreach (var outcome in new[] { CheckOutcome.Passed, CheckOutcome.Incomplete }) Assert.False(Verifier.Decides(E(outcome), "c1"));
        Assert.False(Verifier.Decides(null, "c1"));
        Assert.False(Verifier.Decides(E(CheckOutcome.Failed, commit: "c0"), "c1"));   // of another commit
        Assert.False(Verifier.Decides(E(CheckOutcome.Failed, log: null), "c1"));      // nothing kept to show it
        Assert.False(Verifier.Decides(E(CheckOutcome.Failed, id: ""), "c1"));
    }

    // ---------------------------------------------------------------- nothing is taken over from another run

    [Fact]
    public async Task The_checks_are_run_for_each_run_and_no_result_is_taken_over_from_another_run_of_the_same_commit()
    {
        // The check leaves a mark outside the copy each time it really runs.
        using var repo = new TempRepo();
        using var data = new TempFolder();
        var marks = data.File("ran-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        repo.Commit([("lib.py", "x = 1\n"), .. Fixture.Script("mark", $"echo ran>> \"{marks}\"\necho Passed: 1 tests\nexit /b 0", $"echo ran >> '{marks}'\necho 'Passed: 1 tests'")]);
        var commit = repo.Git("rev-parse", "HEAD").Trim();
        var store = new EngineeringStore(data.Path);
        var runner = new CheckRunner(store);
        var profile = Fixture.Profile(Fixture.Step("mark"));
        int Ran() => File.Exists(marks) ? File.ReadAllLines(marks).Count(l => l.Trim() == "ran") : 0;

        // Two runs of the same repository, the same commit, the same checks, on the same machine, one after the other.
        var (one, two) = (new EngineeringRun { RunId = "run1", PlanRevision = 1, BaseCommit = commit, RepoIdentity = repo.Root }, new EngineeringRun { RunId = "run2", PlanRevision = 1, BaseCommit = commit, RepoIdentity = repo.Root });
        var first = await runner.RunAsync(repo.Root, one, profile, commit, everyStep: true, origin: false);
        Assert.Equal((CheckOutcome.Passed, 1), (first.Outcome, Ran()));
        var second = await runner.RunAsync(repo.Root, two, profile, commit, everyStep: true, origin: false);
        // The second run's checks ran: nothing was taken over from the first, though everything that could key a cache is the same.
        Assert.Equal((CheckOutcome.Passed, 2), (second.Outcome, Ran()));
        Assert.Equal((first.TreeId, first.EnvironmentId), (second.TreeId, second.EnvironmentId));
        Assert.NotEqual(first.EvidenceId, second.EvidenceId);
        // Each run keeps its own output, and can't read the other's.
        Assert.NotNull(store.ReadArtifact("run1", first.LogRef!));
        Assert.NotNull(store.ReadArtifact("run2", second.LogRef!));
        // And the same for the starting commit's checks as a run tries them: a second run is given nothing to stand on
        // (EngineeringDispatch passes only the run's own earlier trying, never another run's), and runs them itself.
        var verifier = new Verifier(runner);
        var before = Ran();
        var tried = await verifier.BaselineAsync(two, profile, [], reuse: null, CancellationToken.None);
        Assert.Equal(CheckOutcome.Passed, tried.Outcome);
        Assert.True(Ran() > before);
    }
}
