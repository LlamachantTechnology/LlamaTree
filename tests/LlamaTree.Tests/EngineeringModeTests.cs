using System.Runtime.CompilerServices;
using System.Text.Json;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;
using Bench = LlamaTree.Tests.EngineeringReliabilityTests.Bench;

namespace LlamaTree.Tests;

/// <summary>
/// Auto, One writer and Team: the one rule that says how many writers may work now (tried by itself, over every case
/// it tells apart), the scheduler giving work out under it through the same step as ever, and whole runs with real
/// Git, the tools and played sessions, where what was chosen and why is read in the window's page, the lead's tool,
/// the record and the Run panel. Beside each bound, the same plan where the bound doesn't hold. Nothing waits for time.
/// </summary>
public class EngineeringModeTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    // ---------------------------------------------------------------- the rule by itself

    private static OpenTask Task(string name, string[]? scopes = null, string[]? waitsFor = null, bool underWay = false) => new(name, "Do " + name, scopes ?? [name + "/"], waitsFor ?? [], underWay);

    private static readonly WriterCapacity Roomy = new(WriterPool: 3, AtOnce: 4);

    [Fact]
    public void One_writer_is_one_whatever_the_plan_and_the_limits()
    {
        foreach (var tasks in new OpenTask[][] { [], [Task("a")], [Task("a"), Task("b"), Task("c")] })
            foreach (var capacity in new[] { Roomy, new WriterCapacity(1, 1), new WriterCapacity(3, 4, ProfileMax: 16) })
            {
                var one = WriterMode.Choose(RunMode.One, tasks, capacity);
                Assert.Equal((RunMode.One, 1), (one.Mode, one.Writers));
                Assert.StartsWith("One writer: one writes at a time, whatever the plan", one.Reason);
            }
    }

    [Fact]
    public void A_team_is_as_many_as_its_limits_allow_whatever_the_plan_and_holds_nothing_back()
    {
        Assert.Equal(3, WriterMode.Choose(RunMode.Team, [], Roomy).Writers);
        Assert.Equal(2, WriterMode.Choose(RunMode.Team, [Task("a")], new WriterCapacity(3, 2)).Writers);
        Assert.Contains("the run may have 2 sessions with a task at once", WriterMode.Choose(RunMode.Team, [], new WriterCapacity(3, 2)).Reason);
        Assert.Contains("the writer pool is 1", WriterMode.Choose(RunMode.Team, [Task("a"), Task("b")], new WriterCapacity(1, 4)).Reason);
        // The profile's sessions, where they are fewer: respected and said. What Auto holds back for the reviews, a team doesn't.
        var shared = WriterMode.Choose(RunMode.Team, [], new WriterCapacity(3, 4, ProfileMax: 2, Reserve: 1));
        Assert.Equal(2, shared.Writers);
        Assert.Contains("this profile's runs share 2 sessions", shared.Reason);
        Assert.Contains("Nothing is held back for the reviews in this mode.", shared.Reason);
        Assert.DoesNotContain("not from measurements", shared.Reason);
        // A run kept before there were modes, or one that says something this LlamaTree doesn't know, is a team.
        foreach (var kept in new[] { null, "", "fastest" }) Assert.Equal(RunMode.Team, WriterMode.Choose(kept, [Task("a"), Task("b")], Roomy).Mode);
    }

    [Fact]
    public void Auto_stays_at_one_for_work_in_one_place_and_says_which()
    {
        // Nothing to write; nothing that is ready; one task; two that may meet; one that may write anywhere.
        var nothing = WriterMode.Choose(RunMode.Auto, [], Roomy);
        Assert.Equal(1, nothing.Writers);
        Assert.Contains("nothing in the plan is ready to be written.", nothing.Reason);
        var waiting = WriterMode.Choose(RunMode.Auto, [Task("b", waitsFor: ["a"]), Task("c", waitsFor: ["a"])], Roomy);
        Assert.Equal(1, waiting.Writers);
        Assert.Contains("what is left waits for work that isn't finished", waiting.Reason);
        var local = WriterMode.Choose(RunMode.Auto, [Task("fix")], Roomy);
        Assert.Equal(1, local.Writers);
        Assert.Contains("only \"Do fix\" is ready, so the work is in one place", local.Reason);
        var meeting = WriterMode.Choose(RunMode.Auto, [Task("a", ["src/"]), Task("b", ["src/app.cs"])], Roomy);
        Assert.Equal(1, meeting.Writers);
        Assert.Contains("may change the same files (\"Do a\" and \"Do b\")", meeting.Reason);
        var anywhere = WriterMode.Choose(RunMode.Auto, [Task("a"), new OpenTask("b", "Do b", [], [])], Roomy);
        Assert.Equal(1, anywhere.Writers);
        Assert.Contains("\"Do b\" may write anywhere", anywhere.Reason);
        // One that waits for another's unfinished work isn't ready, however far apart they write.
        var chained = WriterMode.Choose(RunMode.Auto, [Task("a"), Task("b", waitsFor: ["a"])], Roomy);
        Assert.Equal(1, chained.Writers);
        Assert.Contains("only \"Do a\" is ready", chained.Reason);
        // Never a measurement, and said so every time.
        foreach (var choice in new[] { nothing, waiting, local, meeting, anywhere, chained }) Assert.EndsWith(WriterMode.NotMeasured, choice.Reason);
    }

    /// <summary>A measured saving, as nothing in LlamaTree makes one yet: what the rule for adding a writer needs beside different files and free sessions.</summary>
    private static readonly MeasuredSaving Measured = new("Measured over this profile's earlier runs: a second writer saved more than it cost.");

    [Fact]
    public void Auto_without_a_measured_saving_stays_at_one_writer_though_tasks_are_apart_and_sessions_are_free_and_says_so()
    {
        // The plan (B5): a writer is added only where independent scopes, available capacity and measured savings
        // justify it. Two of the three are here; the third is not, and no run of this LlamaTree has it.
        var two = WriterMode.Choose(RunMode.Auto, [Task("a"), Task("b")], Roomy);
        Assert.Equal(1, two.Writers);
        Assert.Contains("one writer now, though 2 tasks that are ready change different files (\"Do a\", \"Do b\") and sessions are free for 2 writers, because nothing was measured that shows another writer saves more than it costs to start, to keep in step and to check.", two.Reason);
        Assert.Contains("To have them written at once, start the run as a Team.", two.Reason);
        Assert.EndsWith(WriterMode.NotMeasured, two.Reason);
        var three = WriterMode.Choose(RunMode.Auto, [Task("a"), Task("b"), Task("c")], new WriterCapacity(2, 4));
        Assert.Equal(1, three.Writers);
        Assert.Contains("though 3 tasks that are ready change different files (\"Do a\", \"Do b\", \"Do c\") and sessions are free for 2 writers", three.Reason);
        // Where a limit leaves one writer anyway, the limit is the reason, as before.
        var reserved = WriterMode.Choose(RunMode.Auto, [Task("a"), Task("b"), Task("c")], new WriterCapacity(3, 4, ProfileMax: 2, Reserve: 1));
        Assert.Equal(1, reserved.Writers);
        Assert.Contains("because this profile's runs share 2 sessions, and 1 is held back for this run's reviews", reserved.Reason);
        Assert.DoesNotContain("nothing was measured", reserved.Reason);
        // The controls: the same plan and sessions as a team write at once, and Auto with a measured saving does too.
        Assert.Equal(2, WriterMode.Choose(RunMode.Team, [Task("a"), Task("b")], Roomy with { WriterPool = 2 }).Writers);
        Assert.Equal(2, WriterMode.Choose(RunMode.Auto, [Task("a"), Task("b")], Roomy, Measured).Writers);
    }

    [Fact]
    public void Auto_with_a_measured_saving_adds_a_writer_only_for_ready_tasks_that_change_different_files_within_the_sessions_there_are()
    {
        var two = WriterMode.Choose(RunMode.Auto, [Task("a"), Task("b")], Roomy, Measured);
        Assert.Equal(2, two.Writers);
        Assert.Contains("2 writers now, because 2 tasks that are ready change different files and none waits for another's work (\"Do a\", \"Do b\")", two.Reason);
        // What it rests on is said in place of "not from measurements".
        Assert.EndsWith(Measured.Said, two.Reason);
        Assert.DoesNotContain("not from measurements", two.Reason);
        Assert.Equal(3, WriterMode.Choose(RunMode.Auto, [Task("a"), Task("b"), Task("c")], Roomy, Measured).Writers);
        // What is under way is counted first: a second writer for what is apart from it, none for what may meet it.
        Assert.Equal(2, WriterMode.Choose(RunMode.Auto, [Task("b", ["x/"]), Task("c", ["y/"]), Task("a", ["x/"], underWay: true)], Roomy, Measured).Writers);
        Assert.Equal(1, WriterMode.Choose(RunMode.Auto, [Task("b", ["x/y"]), Task("a", ["x/"], underWay: true)], Roomy, Measured).Writers);

        // Each limit holds it down, and is named: the writer pool, the run's own number, a reviewer at work, the profile's sessions.
        var three = new[] { Task("a"), Task("b"), Task("c") };
        var pool = WriterMode.Choose(RunMode.Auto, three, new WriterCapacity(2, 4), Measured);
        Assert.Equal(2, pool.Writers);
        Assert.Contains("2 writers now, though 3 tasks that are ready change different files, because the writer pool is 2", pool.Reason);
        var atOnce = WriterMode.Choose(RunMode.Auto, three, new WriterCapacity(3, 2), Measured);
        Assert.Equal(2, atOnce.Writers);
        Assert.Contains("because the run may have 2 sessions with a task at once", atOnce.Reason);
        var reviewing = WriterMode.Choose(RunMode.Auto, three, new WriterCapacity(3, 3, OthersBusy: 1), Measured);
        Assert.Equal(2, reviewing.Writers);
        Assert.Contains("and 1 that doesn't write has one", reviewing.Reason);
        var others = WriterMode.Choose(RunMode.Auto, three, new WriterCapacity(3, 4, ProfileMax: 4, ProfileBusy: 2), Measured);
        Assert.Equal(2, others.Writers);
        Assert.Contains("this profile's runs share 4 sessions, 2 of them have other work", others.Reason);
        // Held back for the reviews: one of two leaves one writer, and it is said; with room to spare it is still said.
        var reserved = WriterMode.Choose(RunMode.Auto, three, new WriterCapacity(3, 4, ProfileMax: 2, Reserve: 1), Measured);
        Assert.Equal(1, reserved.Writers);
        Assert.Contains("one writer now, though 3 tasks that are ready change different files, because this profile's runs share 2 sessions, and 1 is held back for this run's reviews", reserved.Reason);
        var spare = WriterMode.Choose(RunMode.Auto, [Task("a"), Task("b")], new WriterCapacity(3, 4, ProfileMax: 8, Reserve: 1), Measured);
        Assert.Equal(2, spare.Writers);
        Assert.Contains("1 of this profile's 8 sessions is held back for this run's reviews.", spare.Reason);
        Assert.Equal((0, 0, 1, 1), (WriterMode.ReserveFor(false, 4), WriterMode.ReserveFor(true, 1), WriterMode.ReserveFor(true, 2), WriterMode.ReserveFor(true, 16)));
        Assert.Equal(0, WriterMode.ReserveFor(true, null));
    }

    [Fact]
    public void Over_every_plan_shape_and_limit_the_number_is_within_the_limits_and_Auto_never_more_than_a_team()
    {
        // Every combination of: a mode, how many may write, how many at once, others busy, the profile's sessions and
        // what others have of them, a reserve, and a plan of each shape (apart, meeting, chained, anywhere, under way).
        OpenTask[][] plans =
        [
            [], [Task("a")], [Task("a"), Task("b")], [Task("a"), Task("b"), Task("c"), Task("d")], [Task("a", ["s/"]), Task("b", ["s/x"])],
            [Task("a"), Task("b", waitsFor: ["a"])], [Task("a"), new OpenTask("b", "Do b", [], [])], [Task("a", underWay: true), Task("b"), Task("c", ["a/x"])],
        ];
        var tried = 0;
        foreach (var plan in plans)
            for (var pool = 1; pool <= 3; pool++)
                for (var atOnce = 1; atOnce <= 4; atOnce++)
                    for (var othersBusy = 0; othersBusy <= 1; othersBusy++)
                        foreach (var (max, busy) in new (int?, int)[] { (null, 0), (1, 0), (2, 0), (2, 1), (4, 0), (4, 3), (4, 9) })
                            for (var reserve = 0; reserve <= 1; reserve++)
                            {
                                var capacity = new WriterCapacity(pool, atOnce, othersBusy, max, busy, reserve);
                                // Auto as every run has it (no measured saving: one writer, said not to be measured), and Auto as the rule has it with one, which is what the bounds below are of.
                                var unmeasured = WriterMode.Choose(RunMode.Auto, plan, capacity);
                                Assert.Equal(1, unmeasured.Writers);
                                Assert.EndsWith(WriterMode.NotMeasured, unmeasured.Reason);
                                var (auto, one, team) = (WriterMode.Choose(RunMode.Auto, plan, capacity, Measured), WriterMode.Choose(RunMode.One, plan, capacity), WriterMode.Choose(RunMode.Team, plan, capacity));
                                tried++;
                                Assert.Equal(1, one.Writers);
                                foreach (var choice in new[] { auto, team })
                                {
                                    Assert.InRange(choice.Writers, 1, Math.Min(pool, Math.Max(1, atOnce - othersBusy)));
                                    if (max is { } shared) Assert.InRange(choice.Writers, 1, Math.Max(1, shared - busy));   // never past what the profile has free
                                    Assert.False(string.IsNullOrWhiteSpace(choice.Reason));
                                }
                                Assert.True(auto.Writers <= team.Writers, $"Auto gave {auto.Writers} where a team has {team.Writers}");
                                // No more writers than tasks that are ready and apart; and one whenever fewer than two are.
                                var ready = plan.Where(t => t.WaitsFor.Count == 0).ToList();
                                var apart = ready.Count(t => ready.All(o => o == t || !PlanValidator.Overlap(t.WriteScopes, o.WriteScopes)));
                                Assert.True(auto.Writers <= Math.Max(1, ready.Count));
                                if (ready.Count < 2 || apart == 0) Assert.Equal(1, auto.Writers);
                                if (max is { } all && reserve > 0 && all > 1 && auto.Writers > 1) Assert.True(auto.Writers <= all - busy - reserve, "Auto wrote into what was held back for the reviews");
                                Assert.EndsWith(Measured.Said, auto.Reason);
                            }
        Assert.Equal(plans.Length * 3 * 4 * 2 * 7 * 2, tried);
    }

    // ---------------------------------------------------------------- the scheduler under it

    private static EngineeringScheduler Scheduler((int Busy, int Max)? shared = null)
    {
        var (n, h) = (0, 0);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h, shared is { } s ? _ => s : null);
    }

    private static EngineeringRun NewRun(string? mode, int writers = 3, int atOnce = 3, bool choose = false)
    {
        var run = new EngineeringRun
        {
            RunId = "run", LeadSessionId = "lead", BaseCommit = "base", AutoAssign = !choose,
            Limits = new EngineeringLimits { MaxActive = atOnce, FixRounds = 0 },
            Checks = [new CheckProfile { Id = "tests", Name = "Tests", Version = 2 }],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = writers }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true }],
        };
        if (mode != null) run.Limits.Mode = mode;
        return run;
    }

    private static PlannedTask Planned(string key, string[]? after = null, string[]? scopes = null) => new()
    {
        Key = key, Title = "Do " + key, AllowedRoleIds = ["writer"], DependsOn = [.. after ?? []], WriteScopes = [.. scopes ?? [key + "/"]], Acceptance = [key + " works"],
    };

    private static EngineeringTask Of(EngineeringRun run, string key) => run.Tasks.Single(t => t.Key == key);
    private static EngineeringAttempt Now(EngineeringRun run, string key) => run.Attempt(Of(run, key).CurrentAttemptId)!;
    private static int Writing(EngineeringRun run) => run.Tasks.Count(t => t.Kind == TaskKind.Implementation && WorkStatus.Held(t.Status));

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static int request;
    private static string Id() => "m" + Interlocked.Increment(ref request);

    private static void Plan(EngineeringScheduler s, EngineeringRun run, params PlannedTask[] tasks) => Ok(s.Apply(run, new SubmitPlan(Id(), 0, new PlanProposal { Tasks = [.. tasks] }), T0));

    /// <summary>The session of the go at <paramref name="key"/> is started, as the app does once it has made its folder.</summary>
    private static void Start(EngineeringScheduler s, EngineeringRun run, string key)
    {
        var a = Now(run, key);
        Ok(s.Apply(run, new OperationDone(run.Operations.Single(o => o.Kind == EngineeringOperation.Launch && o.AttemptId == a.AttemptId).OperationId, "session-" + a.WorkerId), T0));
    }

    private static void Finish(EngineeringScheduler s, EngineeringRun run, string key, string commit)
    {
        var a = Now(run, key);
        Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done"), T0));
        Ok(WriterHandIn.Record(s, run, a.AttemptId, commit, T0));
    }

    [Fact]
    public void Auto_gives_a_local_fix_to_one_writer_and_independent_changes_to_one_at_a_time_while_no_saving_is_measured_and_says_so_again_when_it_changes()
    {
        // One task: one writer, with why.
        var (s, local) = (Scheduler(), NewRun(RunMode.Auto));
        Plan(s, local, Planned("fix"));
        Assert.Equal((1, 1), (Writing(local), local.Workers.Count));
        Assert.Contains("only \"Do fix\" is ready, so the work is in one place", local.ModeChoices[^1].Reason);

        // Two that may change the same files: one writer, and the other waits for the first.
        var (s2, meeting) = (Scheduler(), NewRun(RunMode.Auto));
        Plan(s2, meeting, Planned("a", scopes: ["src/"]), Planned("b", scopes: ["src/app.cs"]));
        Assert.Equal((1, 1), (Writing(meeting), meeting.ModeChoices[^1].Writers));
        Assert.Contains("may change the same files", meeting.ModeChoices[^1].Reason);
        Assert.Equal(WorkStatus.Ready, Of(meeting, "b").Status);

        // Three apart, and one that builds on the first. Nothing was measured that a second writer saves anything, so
        // it is one writer, with what could have been written at once and how to have that (the plan, B5: a writer is
        // added only where independent scopes, available capacity and measured savings justify it). As they are
        // done, it is said again.
        var (s3, apart) = (Scheduler(), NewRun(RunMode.Auto));
        Plan(s3, apart, Planned("a"), Planned("b"), Planned("c"), Planned("d", after: ["a"]));
        Assert.Equal((1, 1, 1), (Writing(apart), apart.Workers.Count, apart.ModeChoices[^1].Writers));
        Assert.Contains("one writer now, though 3 tasks that are ready change different files", apart.ModeChoices[^1].Reason);
        Assert.Contains("nothing was measured that shows another writer saves more than it costs", apart.ModeChoices[^1].Reason);
        Assert.Contains("start the run as a Team", apart.ModeChoices[^1].Reason);
        Assert.StartsWith("Waiting for a writer to be free. Auto: one writer now, though 3 tasks", Of(apart, "b").Note);
        var said = apart.ModeChoices.Count;
        Start(s3, apart, "a");
        Assert.Equal(said, apart.ModeChoices.Count);   // nothing changed, so nothing is said again
        Finish(s3, apart, "a", "commit-a");
        Start(s3, apart, "b");
        Finish(s3, apart, "b", "commit-b");
        Assert.True(apart.ModeChoices.Count > said);
        Assert.Equal(1, Writing(apart));   // never two, to the end
        // The same plan as a team, beside it: three at once, as the test below has it.
        var (s4, team) = (Scheduler(), NewRun(RunMode.Team));
        Plan(s4, team, Planned("a"), Planned("b"), Planned("c"), Planned("d", after: ["a"]));
        Assert.Equal(3, Writing(team));
        Assert.Equal(apart.ModeChoices.Select(c => c.At).Order(), apart.ModeChoices.Select(c => c.At));
        Assert.All(apart.ModeChoices, c => Assert.EndsWith(WriterMode.NotMeasured, c.Reason));
    }

    [Fact]
    public void The_same_plan_has_one_writer_at_a_time_under_One_and_all_of_them_at_once_under_Team()
    {
        PlannedTask[] plan = [Planned("a"), Planned("b"), Planned("c")];

        var (s, one) = (Scheduler(), NewRun(RunMode.One));
        Plan(s, one, plan);
        Assert.Equal((1, 1), (Writing(one), one.Workers.Count));
        Assert.Equal((WorkStatus.Reserved, WorkStatus.Ready, WorkStatus.Ready), (Of(one, "a").Status, Of(one, "b").Status, Of(one, "c").Status));
        Assert.StartsWith("Waiting for a writer to be free. One writer: one writes at a time", Of(one, "b").Note);
        // Each in turn, never two: the next is given out when the one before is recorded.
        foreach (var key in new[] { "a", "b", "c" })
        {
            Assert.Equal((1, WorkStatus.Reserved), (Writing(one), Of(one, key).Status));
            Start(s, one, key);
            Finish(s, one, key, "commit-" + key);
        }
        Assert.Equal(0, Writing(one));
        Assert.Single(one.Workers, w => one.Role(w.RoleId)!.Writes);   // one place, kept from task to task
        Assert.Equal((1, "One writer: one writes at a time, whatever the plan, as you chose when the run started."), (one.ModeChoices[^1].Writers, Assert.Single(one.ModeChoices).Reason));

        // Beside it, a team: all three at once, as before there were modes; and so a run that says nothing of a mode.
        foreach (var mode in new[] { RunMode.Team, null })
        {
            var (s2, team) = (Scheduler(), NewRun(mode));
            Plan(s2, team, plan);
            Assert.Equal((3, 3), (Writing(team), team.Workers.Count));
            Assert.StartsWith("Team: up to 3 writers at once, as the limits allow", team.ModeChoices[^1].Reason);
        }
    }

    [Fact]
    public void A_writer_that_takes_its_own_task_is_held_to_the_modes_bound_too()
    {
        // Workers choose. a is done and its worker is free with its session; b and c build on a, and that worker takes b itself.
        (EngineeringScheduler, EngineeringRun) Taken(string mode)
        {
            var (s, run) = (Scheduler(), NewRun(mode, choose: true));
            Plan(s, run, Planned("a"), Planned("b", after: ["a"]), Planned("c", after: ["a"]));
            Start(s, run, "a");
            Finish(s, run, "a", "commit-a");
            Ok(s.Apply(run, new ClaimTask(Id(), Assert.Single(run.Workers).Id, Of(run, "b").Id), T0));
            return (s, run);
        }
        // With one writer, c waits though nobody is free to take it: no second writer is started for it, and it says why.
        var (_, one) = Taken(RunMode.One);
        Assert.Equal((1, 1, WorkStatus.Ready), (Writing(one), one.Workers.Count, Of(one, "c").Status));
        Assert.StartsWith("Waiting for a writer to be free. One writer", Of(one, "c").Note);
        // Beside it, a team: c is given to a second writer at once, as ever.
        var (_, team) = Taken(RunMode.Team);
        Assert.Equal((2, 2, WorkStatus.Reserved), (Writing(team), team.Workers.Count, Of(team, "c").Status));
        // And Auto: b and c are apart and wait for nobody now, which without a measured saving is still one writer, and it says why.
        var (_, auto) = Taken(RunMode.Auto);
        Assert.Equal((1, 1, WorkStatus.Ready), (Writing(auto), auto.ModeChoices[^1].Writers, Of(auto, "c").Status));
        Assert.Contains("nothing was measured", auto.ModeChoices[^1].Reason);
    }

    [Fact]
    public void A_hand_in_that_is_cancelled_records_nothing_and_no_second_writer_is_started_past_the_bound()
    {
        var (s, run) = (Scheduler(), NewRun(RunMode.One));
        Plan(s, run, Planned("a"), Planned("b"));
        Start(s, run, "a");
        var a = Now(run, "a");
        var hand = new SubmitResult("hand-a", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done");
        Ok(s.Apply(run, hand, T0));
        var capture = run.Operations.Single(o => o.Kind == EngineeringOperation.Capture && o.AttemptId == a.AttemptId);

        // Cut short before anything was frozen (what the folder held at the call isn't certain): put back as not handed in.
        Ok(s.Apply(run, new Finish(capture.OperationId, new HandInAgain(a.AttemptId, "The hand-in was cancelled before its folder was frozen.")), T0));
        Assert.Equal((AttemptStatus.Running, WorkStatus.Running), (Now(run, "a").Status, Of(run, "a").Status));
        Assert.Null(Now(run, "a").FrozenCommit ?? Now(run, "a").OutputCommit ?? Of(run, "a").OutputCommit ?? Now(run, "a").Summary);
        Assert.Equal((1, 1, WorkStatus.Ready), (Writing(run), run.Workers.Count, Of(run, "b").Status));   // b still waits: one writes at a time

        // Handed in again under the same id, it is a hand-in and not the old answer; and this time its session is gone
        // before anything is frozen, so the task is held for the person. Nothing is recorded, and still nobody else writes.
        var again = Ok(s.Apply(run, hand, T0));
        Assert.False(again.Replayed);
        var second = run.Operations.Single(o => o.Kind == EngineeringOperation.Capture && o.AttemptId == a.AttemptId && o.State == EngineeringOperation.PendingState);
        Ok(s.Apply(run, new Finish(second.OperationId, new Interrupt(a.AttemptId, "Its session is gone, so nobody can hand it in again.")), T0));
        Assert.Equal((WorkStatus.Interrupted, 0, 1), (Of(run, "a").Status, Writing(run), run.Workers.Count));
        Assert.Null(Of(run, "a").OutputCommit);
        Assert.Equal(WorkStatus.Ready, Of(run, "b").Status);
        Assert.StartsWith("Waiting for a writer to be free. One writer", Of(run, "b").Note);
        Assert.DoesNotContain(run.Attempts, x => x.TaskId == Of(run, "b").Id);

        // Looked into and let go, the task can be taken again: one go, by one writer.
        Ok(s.Apply(run, new Release(Of(run, "a").Id, DecisionBinding.Of(run, Of(run, "a"))), T0));
        Assert.Equal(1, Writing(run));
        Assert.Equal(2, run.Attempts.Count(x => x.TaskId == Of(run, "a").Id) + run.Attempts.Count(x => x.TaskId == Of(run, "b").Id));
        var taken = run.Tasks.Single(t => t.Kind == TaskKind.Implementation && WorkStatus.Held(t.Status));
        Start(s, run, taken.Key);
        Finish(s, run, taken.Key, "commit-" + taken.Key);
        var left = taken.Key == "a" ? "b" : "a";
        Assert.Equal((1, WorkStatus.Reserved), (Writing(run), Of(run, left).Status));

        // Beside it, a team: the same cut-short hand-in, and the other task had its own writer all along.
        var (s2, team) = (Scheduler(), NewRun(RunMode.Team));
        Plan(s2, team, Planned("a"), Planned("b"));
        Assert.Equal((2, 2), (Writing(team), team.Workers.Count));
    }

    // ---------------------------------------------------------------- how a run comes by its mode

    private static JsonElement Message(object message) => JsonDocument.Parse(JsonSerializer.Serialize(message)).RootElement;

    [Fact]
    public void A_start_that_says_nothing_of_a_mode_is_a_team_and_the_dialogs_own_message_is_Auto()
    {
        string[] installed = ["claude", "codex"];
        object Sent(string? mode) => mode == null ? new { goal = "Do it.", writer = "codex", checks = "dotnet build" } : new { goal = "Do it.", writer = "codex", checks = "dotnet build", mode };
        // A message built by a test or sent by a window from before there were modes; a start made in code; a run read from disk that says nothing.
        Assert.Equal(RunMode.Team, EngineeringBoard.Start(Message(Sent(null)), installed).Limits!.Mode);
        Assert.Equal(RunMode.Team, new EngineeringLimits().Mode);
        Assert.Equal(RunMode.Team, JsonSerializer.Deserialize<EngineeringRun>("""{ "runId": "old", "limits": { "maxActive": 3 } }""", EngineeringRun.Json)!.Limits.Mode);
        foreach (var mode in new[] { RunMode.Auto, RunMode.One, RunMode.Team }) Assert.Equal(mode, EngineeringBoard.Start(Message(Sent(mode)), installed).Limits!.Mode);
        Assert.Contains("mode is auto, one or team", Assert.Throws<ArgumentException>(() => EngineeringBoard.Start(Message(Sent("fast")), installed)).Message);
        // What the dialog sends with nothing picked: Auto (tests/web/engineering-start.fixture.json, which the dialog's own function is held to).
        var dialog = JsonDocument.Parse(Source("../web/engineering-start.fixture.json")).RootElement.GetProperty("message");
        Assert.Equal(RunMode.Auto, EngineeringBoard.Start(dialog, installed).Limits!.Mode);
        // And it is kept: a run saved in a mode is read back in it.
        var run = NewRun(RunMode.Auto);
        Assert.Equal(RunMode.Auto, run.Copy().Limits.Mode);
    }

    private static string Source(string path, [CallerFilePath] string here = "") => File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, path));

    [Fact]
    public void What_a_result_is_called_and_what_it_is_held_to_never_read_the_mode()
    {
        // The rules that judge a result, in their own files: none of them names the mode or what it came to.
        foreach (var file in new[] { "ResultDecision.cs", "CheckPolicy.cs", "Verifier.cs", "CheckRunner.cs", "DecisionBinding.cs", "FailureComparison.cs", "TestReports.cs", "EngineeringCombinedReview.cs", "EngineeringLanding.cs", "EngineeringBehaviour.cs", "AcceptanceExamples.cs" })
        {
            var source = Source("../../src/LlamaTree/Teams/Engineering/" + file);
            foreach (var word in new[] { "RunMode", "ModeChoice", "WriterMode", "Limits.Mode", "WriterChoice" }) Assert.DoesNotContain(word, source);
        }

        // And the same run, taken to its end under each mode, is called the same: one writer after another in every one, so the commits are the same too.
        string Ended(string? mode)
        {
            var (s, run) = (Scheduler(), NewRun(mode, writers: 1));
            Plan(s, run, Planned("a"), Planned("b"));
            foreach (var key in new[] { "a", "b" })
            {
                Start(s, run, key);
                Finish(s, run, key, "commit-" + key);
            }
            var combine = run.Attempt(run.Tasks.Single(t => t.Kind == TaskKind.Integration).CurrentAttemptId)!;
            Ok(s.Apply(run, new Capture(combine.AttemptId, "candidate", OutputTree: "tree"), T0));
            var checks = run.Attempt(run.Tasks.Single(t => t.Kind == TaskKind.Verification).CurrentAttemptId)!;
            Ok(s.Apply(run, new RecordChecks(checks.AttemptId, [new EngineeringEvidence
            {
                EvidenceId = "e-" + (mode ?? "none"), RunId = run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "tests", ProfileVersion = 2, CandidateCommit = "candidate", TreeId = "tree", PlanRevision = run.PlanRevision, EnvironmentId = "here", Outcome = CheckOutcome.Passed,
            }]), T0));
            var review = run.Tasks.Single(t => t.Kind == TaskKind.Review);
            var reading = run.Attempt(review.CurrentAttemptId)!;
            Ok(s.Apply(run, new SubmitResult(Id(), reading.WorkerId, review.Id, reading.AttemptId, reading.HandoffId, "Read it.", EngineeringScheduler.Clean), T0));
            Ok(s.Apply(run, new Capture(reading.AttemptId, null, Unchanged: true), T0));
            var decision = ResultDecision.Of(run).ToJson();
            // The ids differ from run to run and say nothing of the mode: left out of what is compared.
            (decision["evidence"], decision["review"]) = (null, new System.Text.Json.Nodes.JsonArray([.. decision["review"]!.AsArray().Select(r => (System.Text.Json.Nodes.JsonNode)$"{r!["role"]} {r["state"]} {r["reviewed"]}")]));
            return EngineeringScheduler.Status(run) + " " + decision.ToJsonString() + " tasks " + string.Join(",", run.Tasks.Select(t => $"{t.Kind}:{t.Status}"));
        }
        var team = Ended(RunMode.Team);
        Assert.Contains(RunStatus.Verified, team);
        Assert.Equal((team, team, team), (Ended(RunMode.Auto), Ended(RunMode.One), Ended(null)));
    }

    // ---------------------------------------------------------------- whole runs: the tools, real Git, played sessions

    private static Task<Bench> StartAsync(string mode, int writers = 3, int atOnce = 3) => Bench.StartAsync(new EngineeringStart("Change the library, and flag what was changed.",
        [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = writers }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
        [EngineeringReliabilityTests.Checks()], new EngineeringLimits { FixRounds = 0, MaxActive = atOnce, Mode = mode }), EngineeringReliabilityTests.Project);

    private static object Piece(string key, params string[] scopes) => new { key, title = "Change " + key, allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = scopes, acceptance = new[] { key + " is done" } };

    private static async Task PlanAsync(Bench b, params object[] tasks)
    {
        await b.OkAsync("lead", "engineering_plan", new { requestId = "plan-1", expectedPlanRevision = 0, tasks });
        await b.UntilAsync(() => b.Run.Tasks.Where(t => WorkStatus.Held(t.Status) && t.Kind == TaskKind.Implementation).All(t => b.Attempt(t) is { SessionId: not null, Worktree: not null }) && b.Dispatch.Idle, "the writers' sessions");
    }

    [Fact]
    public async Task In_Auto_a_local_fix_has_one_writer_and_overlapping_work_has_one_and_the_reason_is_shown_everywhere()
    {
        await using (var b = await StartAsync(RunMode.Auto))
        {
            await PlanAsync(b, Piece("a", "lib.py", "a.flag"));
            Assert.Single(b.Sessions.Started);
            var shown = await b.AgreeAsync("a local fix in Auto", RunStatus.Active);
            foreach (var said in new[] { shown.Page["mode"], shown.View["mode"], shown.Record["mode"] }) Assert.Contains("only \"Change a\" is ready, so the work is in one place", said!["reason"]!.GetValue<string>());
            Assert.Contains("only \"Change a\" is ready, so the work is in one place", shown.Text);
            Assert.Equal((RunMode.Auto, "Auto", 1), (shown.Page["mode"]!["mode"]!.GetValue<string>(), shown.View["mode"]!["name"]!.GetValue<string>(), shown.Record["mode"]!["writersNow"]!.GetValue<int>()));
            Assert.All(shown.All, t => Assert.Contains("not from measurements", t));
        }
        await using (var b = await StartAsync(RunMode.Auto))
        {
            await PlanAsync(b, Piece("a", "lib.py", "a.flag"), Piece("b", "lib.py"));
            Assert.Single(b.Sessions.Started);
            var shown = await b.AgreeAsync("overlapping work in Auto", RunStatus.Active);
            Assert.Equal(1, shown.Page["mode"]!["writersNow"]!.GetValue<int>());
            Assert.Contains("may change the same files", shown.Page["mode"]!["reason"]!.GetValue<string>());
            Assert.Equal(WorkStatus.Ready, b.Task("b").Status);
        }
    }

    [Fact]
    public async Task In_Auto_independent_changes_have_one_writer_while_no_saving_is_measured_and_the_same_plan_has_one_under_One_and_all_under_Team()
    {
        object[] Apart() => [Piece("a", "lib.py", "a.flag"), Piece("b", "b.note"), Piece("c", "c.txt")];

        // The plan (B5) adds a writer only where a saving was measured as well, and nothing is: one session, and every
        // place the run is shown says what could have been written at once, why it isn't, and to pick Team for that.
        await using (var b = await StartAsync(RunMode.Auto))
        {
            await PlanAsync(b, Apart());
            Assert.Single(b.Sessions.Started);
            var shown = await b.AgreeAsync("independent changes in Auto", RunStatus.Active);
            Assert.Equal(1, shown.Page["mode"]!["writersNow"]!.GetValue<int>());
            Assert.Contains("one writer now, though 3 tasks that are ready change different files", shown.View["mode"]!["reason"]!.GetValue<string>());
            Assert.All(shown.All, t => Assert.Contains("nothing was measured that shows another writer saves more than it costs to start, to keep in step and to check", t));
            Assert.All(shown.All, t => Assert.Contains("start the run as a Team", t));
            Assert.Equal(2, b.Run.Tasks.Count(t => t.Kind == TaskKind.Implementation && t.Status == WorkStatus.Ready));
        }
        await using (var b = await StartAsync(RunMode.Team))
        {
            await PlanAsync(b, Apart());
            Assert.Equal(3, b.Sessions.Started.Count);
            var shown = await b.AgreeAsync("the same plan as a team", RunStatus.Active);
            Assert.Equal((RunMode.Team, 3), (shown.Page["mode"]!["mode"]!.GetValue<string>(), shown.Page["mode"]!["writersNow"]!.GetValue<int>()));
        }
        await using (var b = await StartAsync(RunMode.One))
        {
            await PlanAsync(b, Apart());
            Assert.Single(b.Sessions.Started);
            var shown = await b.AgreeAsync("the same plan with one writer", RunStatus.Active);
            Assert.Equal((RunMode.One, "One writer", 1), (shown.Page["mode"]!["mode"]!.GetValue<string>(), shown.Page["mode"]!["name"]!.GetValue<string>(), shown.View["mode"]!["writersNow"]!.GetValue<int>()));
            Assert.Equal(2, b.Run.Tasks.Count(t => t.Kind == TaskKind.Implementation && t.Status == WorkStatus.Ready));
            // One after another in the one session, and the run comes to the same end as any: checked, reviewed, verified.
            foreach (var (key, file) in new[] { ("a", "a.flag"), ("b", "b.note"), ("c", "c.txt") })
            {
                await b.UntilAsync(() => b.Run.Tasks.Single(t => t.Key == key) is { Status: WorkStatus.Running } t && b.Attempt(t) is { Worktree: not null, SessionId: not null } && b.Dispatch.Idle, key + " to be under way");
                Assert.Equal(1, b.Run.Tasks.Count(t => t.Kind == TaskKind.Implementation && WorkStatus.Held(t.Status)));
                File.WriteAllText(Path.Combine(b.Attempt(key).Worktree!, file), "2\n");
                await b.HandInAsync(b.Task(key), "hand-" + key);
            }
            Assert.Single(b.Sessions.Started, x => x.Command.StartsWith("codex", StringComparison.Ordinal));
            await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the reviewer to start");
            await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
            await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
            var over = await b.AgreeAsync("one writer, reviewed clean", RunStatus.Verified);
            SeenStrictly.ShortByOriginOnly(over.Decision);   // the checks are a script; the mode changes nothing of what the result is called
        }
    }
}
