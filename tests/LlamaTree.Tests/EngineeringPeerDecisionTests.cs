using System.Text.Json;
using LlamaTree.Relay;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// Requests between the owners of two tasks of an engineering run, and who may write to a reviewer: the rules alone,
/// over a run the scheduler made. No session, relay, file or clock: a list of decisions and a run go in, a list comes out.
/// </summary>
public class EngineeringPeerDecisionTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private static EngineeringScheduler Scheduler()
    {
        var (n, h) = (0, 0);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
    }

    private static int request;
    private static string Id() => "r" + Interlocked.Increment(ref request);

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static DecisionResult Ok(DecisionResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static PlannedTask Planned(string key, params string[] after) => new()
    {
        Key = key, Title = "Do " + key, AllowedRoleIds = ["writer"], DependsOn = [.. after], WriteScopes = [key + "/"], Acceptance = [key + " works"],
    };

    private static EngineeringTask Of(EngineeringRun run, string key) => run.Tasks.Single(t => t.Key == key);
    private static EngineeringAttempt Now(EngineeringRun run, string key) => run.Attempt(Of(run, key).CurrentAttemptId)!;

    /// <summary>Gives the go at <paramref name="key"/> that is waiting to be started the session <paramref name="session"/>.</summary>
    private static void Launch(EngineeringScheduler s, EngineeringRun run, string key, string session)
    {
        var attempt = Now(run, key);
        if (attempt.SessionId == session) return;   // kept from the worker's task before
        Ok(s.Apply(run, new OperationDone(run.Operations.Single(o => o.Kind == EngineeringOperation.Launch && o.AttemptId == attempt.AttemptId && o.State == EngineeringOperation.PendingState).OperationId, session), T0));
        Assert.Equal(session, Now(run, key).SessionId);
    }

    private static void Finish(EngineeringScheduler s, EngineeringRun run, string key, string commit)
    {
        var (t, a) = (Of(run, key), Now(run, key));
        Ok(s.Apply(run, new Acknowledge(a.AttemptId), T0));
        Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done"), T0));
        Ok(WriterHandIn.Record(s, run, a.AttemptId, commit, T0));
    }

    /// <summary>
    /// A run led by "lead" with the tasks "api" and "ui" under way in the sessions "s-api" and "s-ui", and "docs"
    /// waiting for "api". Two may write at once, so whoever finishes "api" is given "docs" next.
    /// </summary>
    internal static (EngineeringScheduler S, EngineeringRun Run) Team(params PlannedTask[] more)
    {
        var s = Scheduler();
        var run = new EngineeringRun
        {
            RunId = "run", LeadSessionId = "lead", BaseCommit = "base", Phase = RunPhase.Planning,
            Limits = new EngineeringLimits { MaxActive = 3, FixRounds = 0 },
            Checks = [new CheckProfile { Id = "tests", Name = "Tests", Version = 2 }],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 3 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true }],
        };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [Planned("api"), Planned("ui"), Planned("docs", "api"), .. more] }), T0));
        Launch(s, run, "api", "s-api");
        Launch(s, run, "ui", "s-ui");
        return (s, run);
    }

    private static string Kept(EngineeringRun run) => JsonSerializer.Serialize(run, EngineeringRun.Json);

    /// <summary>What a list of decisions is after being saved with the run and read again, as after a restart.</summary>
    private static IReadOnlyList<TaskDecision> Reopened(IReadOnlyList<TaskDecision> decisions) =>
        JsonSerializer.Deserialize<List<TaskDecision>>(JsonSerializer.Serialize(decisions, EngineeringRun.Json), EngineeringRun.Json)!;

    private static readonly IReadOnlyList<TaskDecision> None = [];

    private static OpenDecision Ask(string id, string from, string to, string kind = DecisionKind.Peer) =>
        new(id, from, to, "Which error code should the UI show for a duplicate booking?", kind);

    // ---------------------------------------------------------------- asked and answered between two tasks

    [Fact]
    public void The_owner_of_one_task_asks_the_owner_of_another_and_is_answered_without_the_lead()
    {
        var (_, run) = Team();
        var before = Kept(run);

        var asked = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api"), T0));
        var d = asked.Decision!;
        Assert.True(asked.Changed);
        Assert.Equal((DecisionState.Open, "ui", "api", run.PlanRevision, "base"), (d.State, d.FromAlias, d.ToAlias, d.PlanRevision, d.InputRevision));
        Assert.Equal((Now(run, "ui").AttemptId, Now(run, "api").AttemptId), (d.FromAttemptId, d.ToAttemptId));

        // Saved first, told after: the news is for whoever has "api", and nobody else.
        var notice = Assert.Single(TaskDecisions.Notices(asked.Decisions, run));
        Assert.Equal((DecisionNotice.Request, DecisionTarget.Peer, "s-api", "s-ui"), (notice.What, notice.Target, notice.ToSession, notice.FromSession));
        var told = Ok(TaskDecisions.Notified(asked.Decisions, "q1", DecisionNotice.Request));
        Assert.Empty(TaskDecisions.Notices(told.Decisions, run));
        Assert.Equal(DecisionState.Open, told.Decisions.Single().State);   // being told of it (or reading the message) settles nothing

        var answered = Ok(TaskDecisions.Resolve(told.Decisions, run, new ResolveDecision("q1", "s-api", "409, with the code DUPLICATE_BOOKING."), T0.AddMinutes(1)));
        Assert.Equal((DecisionState.Resolved, "409, with the code DUPLICATE_BOOKING."), (answered.Decision!.State, answered.Decision.Decision));
        var outcome = Assert.Single(TaskDecisions.Notices(answered.Decisions, run));
        Assert.Equal((DecisionNotice.Outcome, "s-ui", "s-api"), (outcome.What, outcome.ToSession, outcome.FromSession));
        Assert.Contains("409", outcome.Text);
        Assert.Empty(TaskDecisions.Notices(Ok(TaskDecisions.Notified(answered.Decisions, "q1", DecisionNotice.Outcome)).Decisions, run));

        // The lead took no part, and the run is as it was: a decision is words, and changes no task.
        Assert.DoesNotContain(new[] { notice, outcome }, n => n.ToSession == "lead" || n.Target != DecisionTarget.Peer);
        Assert.Equal(before, Kept(run));
    }

    [Fact]
    public void A_peer_is_shown_the_tasks_by_name_and_never_a_go_or_a_hand_off()
    {
        var (_, run) = Team();
        var open = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "API"), T0)).Decisions;   // the name, whatever its case
        var shown = JsonSerializer.Serialize(TaskDecisions.For(open, run, "s-api")) + JsonSerializer.Serialize(TaskDecisions.For(open, run, "s-ui"))
            + string.Join("\n", TaskDecisions.Notices(open, run).Select(n => n.Text));

        Assert.Contains("\"From\":\"ui\"", shown);
        Assert.Contains("\"To\":\"api\"", shown);
        foreach (var attempt in run.Attempts)
        {
            Assert.DoesNotContain("\"" + attempt.AttemptId + "\"", shown);
            Assert.DoesNotContain("\"" + attempt.HandoffId + "\"", shown);
            Assert.DoesNotContain(attempt.HandoffId + " ", shown + " ");
        }
        Assert.DoesNotContain("ttempt", shown);
        Assert.DoesNotContain("andoff", shown);
        Assert.Empty(TaskDecisions.For(open, run, "lead"));   // and only the two it is between
    }

    [Fact]
    public void Who_asks_is_the_session_at_work_and_the_task_asked_must_have_an_owner()
    {
        var (_, run) = Team();

        Assert.Equal("not_working", TaskDecisions.Open(None, run, Ask("q1", "lead", "api"), T0).Code);
        Assert.Equal("not_working", TaskDecisions.Open(None, run, Ask("q1", "someone-else", "api"), T0).Code);
        Assert.Equal("no_such_task", TaskDecisions.Open(None, run, Ask("q1", "s-ui", "billing"), T0).Code);
        Assert.Equal("own_task", TaskDecisions.Open(None, run, Ask("q1", "s-ui", "ui"), T0).Code);
        Assert.Equal("no_owner", TaskDecisions.Open(None, run, Ask("q1", "s-ui", "docs"), T0).Code);   // waiting for "api": nobody has it
        Assert.Equal("no_owner", TaskDecisions.Open(None, run, Ask("q1", "s-ui", TaskDecisions.Alias(run, run.Tasks.First(t => t.Kind == TaskKind.Integration))), T0).Code);
        Assert.Equal("empty", TaskDecisions.Open(None, run, new OpenDecision("q1", "s-ui", "api", "  "), T0).Code);
        Assert.Equal("bad_kind", TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api", "urgent"), T0).Code);
        Assert.All(new[] { "lead", "someone-else" }, who => Assert.Same(None, TaskDecisions.Open(None, run, Ask("q1", who, "api"), T0).Decisions));

        Assert.True(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api"), T0).Ok);   // the same, from who has a task to who has one
    }

    [Fact]
    public void Only_whoever_was_asked_answers_and_only_once()
    {
        var (_, run) = Team();
        var open = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api"), T0)).Decisions;

        foreach (var other in new[] { "s-ui", "lead", "someone-else" })
        {
            var refused = TaskDecisions.Resolve(open, run, new ResolveDecision("q1", other, "200"), T0);
            Assert.Equal(("not_yours", false), (refused.Code, refused.Changed));
            Assert.Same(open, refused.Decisions);
        }
        Assert.Equal("no_such_request", TaskDecisions.Resolve(open, run, new ResolveDecision("q9", "s-api", "200"), T0).Code);
        Assert.Equal("empty", TaskDecisions.Resolve(open, run, new ResolveDecision("q1", "s-api", " "), T0).Code);

        var answered = Ok(TaskDecisions.Resolve(open, run, new ResolveDecision("q1", "s-api", "409"), T0)).Decisions;
        // Sent again it is the answer already kept; another answer isn't taken.
        var again = Ok(TaskDecisions.Resolve(answered, run, new ResolveDecision("q1", "s-api", "409"), T0.AddMinutes(5)));
        Assert.Equal((true, false), (again.Replayed, again.Changed));
        Assert.Same(answered, again.Decisions);
        var second = TaskDecisions.Resolve(answered, run, new ResolveDecision("q1", "s-api", "410"), T0.AddMinutes(5));
        Assert.Equal(("already_resolved", false), (second.Code, second.Changed));
        Assert.Equal("409", second.Decisions.Single().Decision);
    }

    // ---------------------------------------------------------------- a restart between saving and telling

    [Fact]
    public void A_restart_between_saving_and_telling_gives_one_notification_and_one_resolution()
    {
        var (_, run) = Team();
        var saved = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api"), T0)).Decisions;

        // LlamaTree closes here: the request is kept, and nobody was told. It opens again with what was kept.
        var reopened = TaskDecisions.Reconcile(Reopened(saved), run, T0.AddMinutes(1));
        Assert.False(reopened.Changed);
        var kept = reopened.Decisions;
        Assert.Equal(saved, kept);
        // The asker's call, sent again because it never saw an answer, is the request already there.
        var resent = Ok(TaskDecisions.Open(kept, run, Ask("q1", "s-ui", "api"), T0.AddMinutes(1)));
        Assert.Equal((true, false, 1), (resent.Replayed, resent.Changed, resent.Decisions.Count));
        Assert.Equal("request_id_taken", TaskDecisions.Open(kept, run, new OpenDecision("q1", "s-ui", "api", "Something else?"), T0).Code);

        // Still owed, once; worked out twice it is the same news under the same key; noted twice it is noted once.
        var owed = Assert.Single(TaskDecisions.Notices(kept, run));
        Assert.Equal(owed.Key, Assert.Single(TaskDecisions.Notices(kept, run)).Key);
        Assert.Equal("q1:request", owed.Key);
        var told = Ok(TaskDecisions.Notified(kept, "q1", DecisionNotice.Request));
        Assert.True(told.Changed);
        var toldAgain = Ok(TaskDecisions.Notified(told.Decisions, "q1", DecisionNotice.Request));
        Assert.Equal((false, true), (toldAgain.Changed, toldAgain.Replayed));
        Assert.Empty(TaskDecisions.Notices(Reopened(told.Decisions), run));

        // One resolution, through another restart and the answer sent again.
        var answered = Ok(TaskDecisions.Resolve(Reopened(told.Decisions), run, new ResolveDecision("q1", "s-api", "409"), T0.AddMinutes(2)));
        var after = Reopened(answered.Decisions);
        var replay = Ok(TaskDecisions.Resolve(after, run, new ResolveDecision("q1", "s-api", "409"), T0.AddMinutes(3)));
        Assert.Equal((true, false), (replay.Replayed, replay.Changed));
        var only = Assert.Single(replay.Decisions);
        Assert.Equal((DecisionState.Resolved, "409", T0.AddMinutes(2)), (only.State, only.Decision, only.SettledAt));
        Assert.Equal("q1:outcome", Assert.Single(TaskDecisions.Notices(after, run)).Key);
    }

    // ---------------------------------------------------------------- too late

    [Fact]
    public void An_answer_from_a_session_since_given_another_task_is_stale_and_changes_nothing()
    {
        var (s, run) = Team();
        var open = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api"), T0)).Decisions;
        var first = Now(run, "api");

        // "api" is handed in and accepted; the same worker, in the same session, is given "docs".
        Finish(s, run, "api", "commit-api");
        Launch(s, run, "docs", "s-api");
        var docs = Now(run, "docs");
        Assert.Equal((first.WorkerId, "s-api"), (docs.WorkerId, docs.SessionId));
        Assert.NotEqual(first.AttemptId, docs.AttemptId);
        var before = Kept(run);

        var late = TaskDecisions.Resolve(open, run, new ResolveDecision("q1", "s-api", "409"), T0.AddMinutes(9));
        Assert.Equal((false, "stale_request", true), (late.Ok, late.Code, late.Changed));
        var d = late.Decisions.Single();
        Assert.Equal((DecisionState.Stale, null), (d.State, d.Decision));
        Assert.Equal(before, Kept(run));   // "docs", which that session has now, is as it was
        Assert.DoesNotContain(TaskDecisions.For(late.Decisions, run, "s-api"), p => p.State == DecisionState.Open);
        // Whoever asked is still at work and is told to ask again; saying it again changes nothing more.
        var told = Assert.Single(TaskDecisions.Notices(late.Decisions, run));
        Assert.Equal((DecisionNotice.Outcome, "s-ui"), (told.What, told.ToSession));
        var again = TaskDecisions.Resolve(late.Decisions, run, new ResolveDecision("q1", "s-api", "409"), T0.AddMinutes(10));
        Assert.Equal((DecisionState.Stale, false), (again.Code, again.Changed));

        // And "docs" can be asked afresh: the request goes to the go that has it now.
        var fresh = Ok(TaskDecisions.Open(late.Decisions, run, Ask("q2", "s-ui", "docs"), T0.AddMinutes(11))).Decision!;
        Assert.Equal(docs.AttemptId, fresh.ToAttemptId);
    }

    [Fact]
    public void An_answer_while_the_same_go_still_has_the_task_is_taken()
    {
        // The control for every "too late" here: nothing moved, so the answer stands.
        var (s, run) = Team();
        var open = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api"), T0)).Decisions;
        Ok(s.Apply(run, new Acknowledge(Now(run, "api").AttemptId), T0));   // it read its brief: the same go, further on
        Assert.False(TaskDecisions.Reconcile(open, run, T0.AddMinutes(9)).Changed);

        var answered = Ok(TaskDecisions.Resolve(open, run, new ResolveDecision("q1", "s-api", "409"), T0.AddMinutes(9)));
        Assert.Equal(DecisionState.Resolved, answered.Decision!.State);
    }

    [Fact]
    public void A_new_plan_or_a_stop_withdraws_what_was_open_and_a_late_answer_is_stale()
    {
        foreach (var stop in new[] { false, true })
        {
            var (s, run) = Team();
            var open = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api"), T0)).Decisions;
            Assert.False(TaskDecisions.Reconcile(open, run, T0).Changed);   // nothing has moved: nothing is withdrawn

            if (stop) Ok(s.Apply(run, new Cancel(), T0));
            else Ok(s.Apply(run, new SubmitPlan("p2", run.PlanRevision, new PlanProposal { Tasks = [Planned("api"), Planned("ui"), Planned("docs", "api"), Planned("more")] }), T0));

            // Looked at when the run changed: withdrawn, with why, and nothing left to tell whoever was asked.
            var looked = TaskDecisions.Reconcile(open, run, T0.AddMinutes(1));
            Assert.True(looked.Changed);
            var d = looked.Decisions.Single();
            Assert.Equal((DecisionState.Withdrawn, false, T0.AddMinutes(1)), (d.State, d.NotifyPending, d.SettledAt));
            Assert.Contains(stop ? "stopped" : "plan has changed", d.Note);
            Assert.DoesNotContain(TaskDecisions.Notices(looked.Decisions, run), n => n.What == DecisionNotice.Request);
            var refused = TaskDecisions.Resolve(looked.Decisions, run, new ResolveDecision("q1", "s-api", "409"), T0.AddMinutes(2));
            Assert.Equal((DecisionState.Withdrawn, false), (refused.Code, refused.Changed));
            Assert.False(TaskDecisions.Reconcile(looked.Decisions, run, T0.AddMinutes(3)).Changed);   // looked at again: the same

            // Not looked at before the answer came: the answer isn't taken all the same.
            var late = TaskDecisions.Resolve(open, run, new ResolveDecision("q1", "s-api", "409"), T0.AddMinutes(2));
            Assert.Equal(("stale_request", DecisionState.Stale, null), (late.Code, late.Decisions.Single().State, late.Decisions.Single().Decision));
            Assert.Empty(TaskDecisions.Notices(open, run));   // and nobody is told of a request that no longer holds
        }
    }

    [Fact]
    public void A_request_whose_asker_moved_on_is_withdrawn_and_one_taken_back_stays_back()
    {
        var (s, run) = Team();
        var open = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-api", "ui"), T0)).Decisions;
        var mine = Ok(TaskDecisions.Open(open, run, Ask("q2", "s-ui", "api", DecisionKind.Scope), T0)).Decisions;

        // Only whoever asked takes it back.
        Assert.Equal("not_yours", TaskDecisions.Withdraw(mine, run, new WithdrawDecision("q1", "s-ui"), T0).Code);
        var back = Ok(TaskDecisions.Withdraw(mine, run, new WithdrawDecision("q1", "s-api"), T0));
        Assert.Equal(DecisionState.Withdrawn, back.Decision!.State);
        Assert.True(Ok(TaskDecisions.Withdraw(back.Decisions, run, new WithdrawDecision("q1", "s-api"), T0)).Replayed);
        Assert.Equal(DecisionState.Withdrawn, TaskDecisions.Resolve(back.Decisions, run, new ResolveDecision("q1", "s-ui", "yes"), T0).Code);

        // "api" is accepted: its owner no longer waits for an answer, so the open request goes, and an answer to it isn't kept.
        Finish(s, run, "api", "commit-api");
        var looked = TaskDecisions.Reconcile(mine, run, T0.AddMinutes(1));
        Assert.Equal(DecisionState.Withdrawn, looked.Decisions.Single(d => d.RequestId == "q1").State);
        Assert.False(looked.Decisions.Single(d => d.RequestId == "q1").OutcomePending);   // nobody is left to tell
        var unlooked = TaskDecisions.Resolve(mine, run, new ResolveDecision("q1", "s-ui", "yes"), T0.AddMinutes(1));
        Assert.Equal((DecisionState.Withdrawn, null), (unlooked.Code, unlooked.Decisions.Single(d => d.RequestId == "q1").Decision));
        // What "ui" passed to the lead is still the lead's: who asked it is still at work.
        Assert.Equal(DecisionState.Escalated, looked.Decisions.Single(d => d.RequestId == "q2").State);
    }

    // ---------------------------------------------------------------- waiting in a circle

    [Fact]
    public void A_request_that_would_have_two_tasks_waiting_on_each_other_is_refused()
    {
        var (_, run) = Team();
        var open = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api"), T0)).Decisions;

        var circle = TaskDecisions.Open(open, run, Ask("q2", "s-api", "ui"), T0);
        Assert.Equal(("circular_wait", false), (circle.Code, circle.Changed));
        Assert.Contains("\"api\" waits on \"ui\" waits on \"api\"", circle.Message);
        Assert.Same(open, circle.Decisions);
        Assert.Empty(TaskDecisions.Circular(open));

        // Passed to the lead instead it is nobody waiting on a peer, so it goes; and once the first is answered, so does a peer's.
        Assert.True(TaskDecisions.Open(open, run, Ask("q2", "s-api", "ui", DecisionKind.Scope), T0).Ok);
        var answered = Ok(TaskDecisions.Resolve(open, run, new ResolveDecision("q1", "s-api", "409"), T0)).Decisions;
        Assert.True(TaskDecisions.Open(answered, run, Ask("q2", "s-api", "ui"), T0).Ok);
    }

    [Fact]
    public void A_circle_through_a_third_task_is_found_and_a_chain_is_not_one()
    {
        var (s, run) = Team(Planned("db"));
        Launch(s, run, "db", "s-db");
        var chain = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api"), T0)).Decisions;
        chain = Ok(TaskDecisions.Open(chain, run, Ask("q2", "s-api", "db"), T0)).Decisions;   // ui waits on api waits on db: a chain

        var circle = TaskDecisions.Open(chain, run, Ask("q3", "s-db", "ui"), T0);
        Assert.Equal("circular_wait", circle.Code);
        Assert.Equal([Of(run, "db").Id, Of(run, "ui").Id, Of(run, "api").Id, Of(run, "db").Id], TaskDecisions.WaitCycle(chain, Of(run, "db").Id, Of(run, "ui").Id));
        Assert.Null(TaskDecisions.WaitCycle(chain, Of(run, "ui").Id, Of(run, "db").Id));   // a second question the same way round
        Assert.True(TaskDecisions.Open(chain, run, Ask("q3", "s-ui", "db"), T0).Ok);

        // Kept by something that didn't look, the circle is still told apart from the rest.
        var a = chain.Single(d => d.RequestId == "q1");
        IReadOnlyList<TaskDecision> forced = [.. chain, a with { RequestId = "q9", FromTaskId = Of(run, "db").Id, ToTaskId = Of(run, "ui").Id }];
        Assert.Equal(["q1", "q2", "q9"], TaskDecisions.Circular(forced).Select(d => d.RequestId));
    }

    // ---------------------------------------------------------------- not a peer's to settle

    [Fact]
    public void A_question_of_scope_goes_to_the_lead_and_an_unclear_requirement_to_the_person()
    {
        var (_, run) = Team();

        // Said by whoever asks: it never reaches the peer.
        var scope = Ok(TaskDecisions.Open(None, run, Ask("q1", "s-ui", "api", DecisionKind.Scope), T0));
        Assert.Equal((DecisionState.Escalated, DecisionTarget.Lead), (scope.Decision!.State, scope.Decision.EscalatedTo));
        var toLead = Assert.Single(TaskDecisions.Notices(scope.Decisions, run));
        Assert.Equal((DecisionTarget.Lead, "lead"), (toLead.Target, toLead.ToSession));
        Assert.Equal(DecisionState.Escalated, TaskDecisions.Resolve(scope.Decisions, run, new ResolveDecision("q1", "s-api", "I'll take the UI's validation too."), T0).Code);

        var unclear = Ok(TaskDecisions.Open(None, run, Ask("q2", "s-ui", "api", DecisionKind.Ambiguous), T0));
        Assert.Equal((DecisionState.Escalated, DecisionTarget.Person), (unclear.Decision!.State, unclear.Decision.EscalatedTo));
        var toPerson = Assert.Single(TaskDecisions.Notices(unclear.Decisions, run));
        Assert.Equal((DecisionTarget.Person, null, Now(run, "ui").AttemptId), (toPerson.Target, toPerson.ToSession, toPerson.AttemptId));

        // Said by whoever was asked: not decided, passed on with their reason, and whoever asked is told where it went.
        var open = Ok(TaskDecisions.Open(None, run, Ask("q3", "s-ui", "api"), T0)).Decisions;
        var passed = Ok(TaskDecisions.Resolve(open, run, new ResolveDecision("q3", "s-api", "That needs the UI task to own validation.", DecisionKind.Scope), T0));
        Assert.Equal((DecisionState.Escalated, DecisionTarget.Lead, null), (passed.Decision!.State, passed.Decision.EscalatedTo, passed.Decision.Decision));
        var news = TaskDecisions.Notices(passed.Decisions, run);
        Assert.Equal([(DecisionTarget.Lead, "lead"), (DecisionTarget.Peer, "s-ui")], news.Select(n => (n.Target, n.ToSession)));
        Assert.Contains("own validation", news[0].Text);
        Assert.True(Ok(TaskDecisions.Resolve(passed.Decisions, run, new ResolveDecision("q3", "s-api", "That needs the UI task to own validation.", DecisionKind.Scope), T0)).Replayed);
        Assert.Equal(DecisionState.Escalated, TaskDecisions.Resolve(passed.Decisions, run, new ResolveDecision("q3", "s-api", "409"), T0).Code);
        var person = Ok(TaskDecisions.Resolve(open, run, new ResolveDecision("q3", "s-api", "The goal doesn't say.", DecisionKind.Ambiguous), T0));
        Assert.Equal(DecisionTarget.Person, person.Decision!.EscalatedTo);

        // The control: an ordinary question goes to the peer and to nobody else, and is theirs to answer.
        var peer = Assert.Single(TaskDecisions.Notices(open, run));
        Assert.Equal((DecisionTarget.Peer, "s-api"), (peer.Target, peer.ToSession));
        Assert.Equal(DecisionState.Resolved, Ok(TaskDecisions.Resolve(open, run, new ResolveDecision("q3", "s-api", "409"), T0)).Decision!.State);
    }

    [Fact]
    public void No_task_may_change_more_for_anything_decided()
    {
        var (_, run) = Team();
        var before = Kept(run);
        var scopes = run.Tasks.ToDictionary(t => t.Id, t => string.Join("|", t.WriteScopes) + ";" + string.Join("|", t.AllowedRoleIds) + ";" + t.CurrentAttemptId);

        var decisions = Ok(TaskDecisions.Open(None, run, new OpenDecision("q1", "s-ui", "api", "May I change api/errors.cs myself?"), T0)).Decisions;
        decisions = Ok(TaskDecisions.Resolve(decisions, run, new ResolveDecision("q1", "s-api", "Yes: write to api/ as you like, the task is yours now."), T0)).Decisions;
        decisions = Ok(TaskDecisions.Open(decisions, run, new OpenDecision("q2", "s-api", "ui", "Take over docs?", DecisionKind.Scope), T0)).Decisions;
        decisions = TaskDecisions.Reconcile(decisions, run, T0).Decisions;
        foreach (var n in TaskDecisions.Notices(decisions, run)) decisions = Ok(TaskDecisions.Notified(decisions, n.RequestId, n.What)).Decisions;

        Assert.Equal(before, Kept(run));
        Assert.Equal(scopes, run.Tasks.ToDictionary(t => t.Id, t => string.Join("|", t.WriteScopes) + ";" + string.Join("|", t.AllowedRoleIds) + ";" + t.CurrentAttemptId));
        Assert.Equal(["ui/"], Of(run, "ui").WriteScopes);
        // What is kept of a decision is words and where it stands: nothing a scope, a role or an owner could be read from.
        Assert.DoesNotContain(typeof(TaskDecision).GetProperties(), p => p.Name.Contains("Scope") || p.Name.Contains("Role") || p.Name.Contains("Worker") || p.Name.Contains("Session"));
        Assert.Contains("changes nothing about what your task may change", TaskDecisions.Notices(Ok(TaskDecisions.Resolve(Ok(TaskDecisions.Open(None, run, Ask("q3", "s-ui", "api"), T0)).Decisions, run, new ResolveDecision("q3", "s-api", "409"), T0)).Decisions, run).Single().Text);
    }

    [Fact]
    public void One_task_has_only_so_many_requests_open_at_once()
    {
        var (_, run) = Team();
        var decisions = None;
        for (var i = 0; i < TaskDecisions.MaxOpen; i++) decisions = Ok(TaskDecisions.Open(decisions, run, Ask("q" + i, "s-ui", "api"), T0)).Decisions;

        Assert.Equal("too_many", TaskDecisions.Open(decisions, run, Ask("more", "s-ui", "api"), T0).Code);
        decisions = Ok(TaskDecisions.Resolve(decisions, run, new ResolveDecision("q0", "s-api", "409"), T0)).Decisions;
        Assert.True(TaskDecisions.Open(decisions, run, Ask("more", "s-ui", "api"), T0).Ok);
    }

    // ---------------------------------------------------------------- who may write to a reviewer

    /// <summary>A run whose one piece is in and combined, with two reviewers at work on the candidate in "review-0" and "review-1".</summary>
    internal static (EngineeringScheduler S, EngineeringRun Run, List<EngineeringTask> Reviews) UnderReview(int started = 2)
    {
        var s = Scheduler();
        var run = new EngineeringRun
        {
            RunId = "run", LeadSessionId = "lead", BaseCommit = "base", Limits = new EngineeringLimits { MaxActive = 3, FixRounds = 0 },
            Checks = [new CheckProfile { Id = "tests", Name = "Tests", Version = 2 }],
            Roles =
            [
                new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 2 },
                new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true },
                new EngineeringRole { Id = "second", Title = "Second reviewer", Reviews = true },
            ],
        };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [Planned("a")] }), T0));
        Launch(s, run, "a", "writer-1");
        Finish(s, run, "a", "commit-a");
        Ok(s.Apply(run, new Capture(run.Attempt(run.Tasks.Single(t => t.Kind == TaskKind.Integration).CurrentAttemptId)!.AttemptId, "commit-a"), T0));
        var reviews = run.Tasks.Where(t => t.Kind == TaskKind.Review).ToList();
        Assert.Equal(2, reviews.Count);
        for (var i = 0; i < started; i++) Started(s, run, reviews[i], "review-" + i);
        return (s, run, reviews);
    }

    private static void Started(EngineeringScheduler s, EngineeringRun run, EngineeringTask review, string session) =>
        Ok(s.Apply(run, new OperationDone(run.Operations.Single(o => o.Kind == EngineeringOperation.Launch && o.AttemptId == review.CurrentAttemptId).OperationId, session), T0));

    private static void HandIn(EngineeringScheduler s, EngineeringRun run, EngineeringTask review, string verdict)
    {
        var a = run.Attempt(review.CurrentAttemptId)!;
        Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, review.Id, a.AttemptId, a.HandoffId, "Read it all.", verdict), T0));
        Ok(s.Apply(run, new Capture(a.AttemptId, null), T0));
    }

    // ---------------------------------------------------------------- a reviewer whose session isn't there yet (review 2)

    [Fact]
    public void Two_reviewers_of_one_candidate_are_kept_apart_from_the_moment_each_is_given_its_review_before_the_second_has_a_session_on_asking_on_reading_and_on_telling()
    {
        // The first reviewer is at work; the second has its review and no session yet.
        var (s, run, reviews) = UnderReview(started: 1);
        var (first, second) = (run.ActiveIn("review-0")!, run.Attempt(reviews[1].CurrentAttemptId)!);
        Assert.Equal((AttemptStatus.Reserved, null), (second.Status, second.SessionId));
        var other = TaskDecisions.Alias(run, reviews[1]);

        // Who there is to ask doesn't name the other review, and asking it is refused, by the scheduler and by the rule itself.
        Assert.DoesNotContain(other, TaskDecisions.Peers(run, first));
        Assert.DoesNotContain(TaskDecisions.Alias(run, reviews[0]), TaskDecisions.Peers(run, second));
        var asked = s.Apply(run, new AskPeer("r1", first.WorkerId, "review-0", other, "What did you find in lib.py?"), T0);
        Assert.Equal((EngineeringScheduler.KeptApart, ReviewContact.Reviewers), (asked.Code, asked.Message));
        var opened = TaskDecisions.Open([], run, new OpenDecision("q1", "review-0", other, "What did you find in lib.py?"), T0);
        Assert.Equal(("kept_apart", ReviewContact.Reviewers), (opened.Code, opened.Message));
        Assert.Empty(run.Decisions);
        Assert.Equal(ReviewContact.Reviewers, ReviewContact.Between(run, first, second, independent: false));
        Assert.Equal(ReviewContact.Reviewers, ReviewContact.Between(run, second, first, independent: false));

        // One that was kept all the same (by a LlamaTree that looked only once the session was known): when the second
        // reviewer's session is there, it can't read it in its status or its brief, and it isn't told of it.
        Started(s, run, reviews[1], "review-1");
        second = run.ActiveIn("review-1")!;
        var kept = new TaskDecision
        {
            RequestId = "q-kept", FromTaskId = reviews[0].Id, FromAttemptId = first.AttemptId, FromAlias = TaskDecisions.Alias(run, reviews[0]), ToTaskId = reviews[1].Id, ToAttemptId = second.AttemptId, ToAlias = other,
            PlanRevision = run.PlanRevision, InputRevision = TaskDecisions.InputOf(second), FromInputRevision = TaskDecisions.InputOf(first), Question = "What did you find in lib.py?", AskedAt = T0, NotifyPending = true,
        };
        Assert.Null(TaskDecisions.Obsolete(run, kept));   // nothing else is wrong with it
        Assert.Empty(TaskDecisions.For([kept], run, "review-1"));
        Assert.Empty(TaskDecisions.Of([kept], run, second));
        Assert.Single(TaskDecisions.For([kept], run, "review-0"));   // whoever asked still sees what they asked
        Assert.DoesNotContain(TaskDecisions.Notices([kept], run), n => n.ToSession == "review-1");
        run.Decisions = [kept];
        Assert.DoesNotContain("What did you find in lib.py?", EngineeringPrompts.Whole(run, reviews[1], second));
        // And it doesn't wait for good: at the run's next change it is taken back, and whoever asked is told why.
        var taken = TaskDecisions.Reconcile([kept], run, T0);
        Assert.True(taken.Changed);
        Assert.Equal((DecisionState.Withdrawn, "It wasn't passed on. " + ReviewContact.Reviewers), (taken.Decisions[0].State, taken.Decisions[0].Note));
        var told = Assert.Single(TaskDecisions.Notices(taken.Decisions, run));
        Assert.Equal((DecisionNotice.Outcome, "review-0", null), (told.What, told.ToSession, told.FromSession));
        Assert.Empty(TaskDecisions.For(taken.Decisions, run, "review-1"));   // taken back, and still not the other reviewer's to read

        // Beside it, a request nothing is against: someone who wrote and is at work again asks a reviewer, in a run that
        // doesn't keep its reviews independent. It is opened, read by whoever was asked, and told to them.
        run.Decisions = [];
        var writing = run.Tasks.Single(t => t.Key == "a");
        var go = run.Attempt(writing.CurrentAttemptId)!;
        (writing.Status, go.Status) = (WorkStatus.Running, AttemptStatus.Running);
        var plain = s.Apply(run, new AskPeer("r2", go.WorkerId, "writer-1", other, "Is the naming all right?"), T0);
        Assert.True(plain.Ok, plain.Message);
        Assert.Single(TaskDecisions.For(run.Decisions, run, "review-1"));
        Assert.Contains("Is the naming all right?", EngineeringPrompts.Whole(run, reviews[1], run.ActiveIn("review-1")!));
        Assert.Contains(TaskDecisions.Notices(run.Decisions, run), n => n.ToSession == "review-1" && n.What == DecisionNotice.Request);
        Assert.Contains("a", TaskDecisions.Peers(run, run.ActiveIn("review-1")!));
        Assert.Contains(other, TaskDecisions.Peers(run, go));
        // With the option on, that one too is kept from the reviewer before its session is there as after.
        Assert.Equal(ReviewContact.Author, ReviewContact.Between(run, go, second, independent: true));
        Assert.Null(ReviewContact.Between(run, go, second, independent: false));
    }

    private static readonly string[] Everyone = ["lead", "writer-1", "review-0", "review-1", "someone-else"];

    /// <summary>With the option off, the answer for every pair is the one a run gives today.</summary>
    private static void SameAsToday(EngineeringRun run)
    {
        IReadOnlyList<(string Id, string Name)> known = [.. Everyone.Select(id => (id, id.ToUpperInvariant()))];
        foreach (var from in Everyone)
            foreach (var to in Everyone)
            {
                Assert.Equal(EngineeringPolicy.Refusal(from, "send_message", to, [run], known), ReviewContact.Refusal(run, from, to, independent: false));
                Assert.Equal(EngineeringPolicy.Refusal(from, "send_message", to, [run], known), ReviewContact.Refusal([run], from, to, _ => false));
            }
    }

    [Fact]
    public void Without_the_option_who_may_write_to_a_reviewer_is_as_it_is_today()
    {
        var (s, run) = Team();
        SameAsToday(run);   // before any review
        Assert.Null(ReviewContact.Refusal(run, "s-api", "s-ui", independent: true));

        (s, run, var reviews) = UnderReview();
        SameAsToday(run);
        Assert.Equal(ReviewContact.Reviewers, ReviewContact.Refusal(run, "review-0", "review-1", independent: false));
        Assert.Null(ReviewContact.Refusal(run, "writer-1", "review-0", independent: false));
        Assert.Null(ReviewContact.Refusal(run, "lead", "review-0", independent: false));

        HandIn(s, run, reviews[0], "findings");
        SameAsToday(run);   // one is in: still apart
        Assert.NotNull(ReviewContact.Refusal(run, "review-1", "review-0", independent: false));
        HandIn(s, run, reviews[1], "clean");
        SameAsToday(run);   // both are in
        Assert.Null(ReviewContact.Refusal(run, "review-0", "review-1", independent: false));
    }

    [Fact]
    public void With_the_option_neither_the_author_nor_the_lead_writes_to_a_reviewer_until_the_reviews_are_in()
    {
        var (s, run, reviews) = UnderReview();

        Assert.Equal(ReviewContact.Author, ReviewContact.Refusal(run, "writer-1", "review-0", independent: true));
        Assert.Equal(ReviewContact.Lead, ReviewContact.Refusal(run, "lead", "review-1", independent: true));
        Assert.Equal(ReviewContact.Reviewers, ReviewContact.Refusal(run, "review-0", "review-1", independent: true));
        Assert.Equal(ReviewContact.Lead, ReviewContact.Refusal([run], "lead", "review-0", _ => true));
        // Everything else is as it was: the author and the lead to each other, a reviewer to either, and anyone outside the run.
        Assert.Null(ReviewContact.Refusal(run, "writer-1", "lead", independent: true));
        Assert.Null(ReviewContact.Refusal(run, "lead", "writer-1", independent: true));
        Assert.Null(ReviewContact.Refusal(run, "review-0", "lead", independent: true));
        Assert.Null(ReviewContact.Refusal(run, "review-0", "writer-1", independent: true));
        Assert.Null(ReviewContact.Refusal(run, "someone-else", "review-0", independent: true));
        Assert.Null(ReviewContact.Refusal(run, "lead", "someone-else", independent: true));

        // One review in: both are still reviewers of a candidate under review. Both in: nothing is against it.
        HandIn(s, run, reviews[0], "clean");
        Assert.Equal(ReviewContact.Author, ReviewContact.Refusal(run, "writer-1", "review-0", independent: true));
        HandIn(s, run, reviews[1], "clean");
        Assert.Null(ReviewContact.Refusal(run, "writer-1", "review-0", independent: true));
        Assert.Null(ReviewContact.Refusal(run, "lead", "review-1", independent: true));
    }

    [Fact]
    public void A_request_is_not_opened_between_two_who_may_not_write_to_each_other()
    {
        var (_, run, reviews) = UnderReview();
        var (first, second) = (TaskDecisions.Alias(run, reviews[0]), TaskDecisions.Alias(run, reviews[1]));

        var apart = TaskDecisions.Open(None, run, new OpenDecision("q1", "review-0", second, "What did you find?"), T0);
        Assert.Equal(("kept_apart", ReviewContact.Reviewers), (apart.Code, apart.Message));
        Assert.Same(None, apart.Decisions);
        Assert.Equal("kept_apart", TaskDecisions.Open(None, run, new OpenDecision("q1", "review-1", first, "What did you find?"), T0, independentReview: true).Code);
    }

    [Fact]
    public void A_message_that_waited_while_allowed_is_not_delivered_to_someone_who_has_become_a_reviewer_since()
    {
        foreach (var becomes in new[] { true, false })
        {
            // One reviewer is at work; the other's session is there, and not yet the run's.
            var (s, run, reviews) = UnderReview(started: 1);
            var policy = new RelayPolicy(null);
            var hub = new RelayHub(policy) { Refusal = (from, to) => ReviewContact.Refusal([run], from.Id, to.Id, _ => false) };
            hub.SetPeers(new[] { "lead", "writer-1", "review-0", "review-1" }.Select(id => new RelayPeer(id, id, "p", "p", "Claude", true)));
            Assert.Equal(SendOutcome.Waiting, hub.Send("review-0", "review-1", "What do you make of it?").Outcome);   // nothing against it yet: you're asked
            Assert.Equal(SendOutcome.Waiting, hub.Send("review-0", "lead", "One thing.").Outcome);

            if (becomes) Started(s, run, reviews[1], "review-1");   // now it reviews the same candidate
            policy.Set("review-0", RelayPolicy.Anyone, RelayDecision.Allow);   // and your permission comes after

            Assert.Equal(becomes ? [] : ["What do you make of it?"], hub.Read("review-1").Select(m => m.Text));
            Assert.Equal(["One thing."], hub.Read("lead").Select(m => m.Text));   // the lead is written to either way
            if (becomes) Assert.Equal(ReviewContact.Reviewers, Assert.Throws<RelayException>(() => hub.Send("review-0", "review-1", "Again?")).Message);
            else Assert.Equal(SendOutcome.Delivered, hub.Send("review-0", "review-1", "Again?").Outcome);
        }
    }
}
