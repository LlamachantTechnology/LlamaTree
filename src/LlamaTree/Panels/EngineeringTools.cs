using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Relay;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Panels;

/// <summary>
/// The tools of an engineering run, for the sessions in one: the lead reads where the run stands and gives it its plan;
/// a worker reads its task and the whole of its brief, asks the person a question, and hands in (in two calls, when it
/// changed files: the first has its folder frozen as a commit, the second confirms that commit as its result). Who is calling is the session the call came in
/// on, never anything the call says: a worker is the session the app started for an attempt and noted before it
/// existed. Every answer is a small JSON text with the run's version, so a caller can wait for what comes after it.
/// A run that is over has no claim on any session; the session that led it can still read what it came to
/// (engineering_status, engineering_read), by its id or as its latest run, and ask for a review of what would land
/// (engineering_review_landing); it can change nothing else about it.
/// </summary>
/// <remarks>
/// There's no tool here to answer a question, accept a failed check or change who takes part: those are the person's,
/// in the window. What a tool refuses changes nothing, and says what to do instead.
/// </remarks>
internal sealed class EngineeringTools(EngineeringRuns runs)
{
    public const int DefaultWait = 25, MaxWait = 50, PageSize = 6000, MaxSummary = 8000, MaxQuestion = 2000, MaxRequestId = 100;

    /// <summary>How long a first call to hand in waits for the folder to be frozen before it answers that it is still pending, and how many changed files an answer names.</summary>
    public const int DefaultCaptureWait = 20, MaxNamed = 50;

    /// <summary>How long a confirming call may spend looking for what was written to the folder since it was frozen; past that it says it didn't look.</summary>
    private static readonly TimeSpan LookFor = TimeSpan.FromSeconds(20);

    private readonly Teams.ITeamChanges changes = new Teams.TeamSnapshots();

    /// <summary>
    /// Whether the tools are listed: fixed when LlamaTree starts, since an agent reads its tools once. Started with the
    /// preview off they aren't listed; turning it off or on later changes nothing here until LlamaTree starts again.
    /// A call is answered the same either way (<see cref="CallAsync"/> doesn't ask whether the preview is on): for a
    /// session in a run, or one that led a run that is over, as usual, since runs that are already there go on with
    /// the preview off; for any other session, "not_in_run". Only starting a run asks (<see cref="EngineeringRuns.StartAsync"/>).
    /// </summary>
    public bool Listed { get; } = runs.Enabled;

    public static bool Mine(string tool) => tool.StartsWith("engineering_", StringComparison.Ordinal);

    private static ControlException No(string code, string message) => new($"{code}: {message}");

    /// <summary>Answers a call to one of the tools. Throws <see cref="ControlException"/> ("code: what to do") when it's refused.</summary>
    public async Task<string> CallAsync(string session, string tool, JsonElement args, CancellationToken cancel)
    {
        string? Text(string name) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int? Number(string name) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
        string Needed(string name, int max)
        {
            var value = (Text(name) ?? "").Trim();
            if (value.Length == 0) throw No("missing", $"Give {name}.");
            return value.Length <= max ? value : throw No("too_long", $"{name} can be up to {max} characters; this is {value.Length}.");
        }

        // The run it is in now; or, for the session that led it, a run that is over: the one it names, or its latest
        // when it is in none. That one is only read. Its workers' sessions were released when it ended, and aren't
        // taken back by being asked about: nobody but its lead reads it.
        var found = runs.RunOf(session);
        var named = Text("runId");
        var over = false;
        if (found == null || (named != null && named != found.RunId))
        {
            var led = EngineeringFeature.LedAndOver(session, runs.All);
            if ((named == null ? led.FirstOrDefault() : led.FirstOrDefault(r => r.RunId == named)) is { } finished) (found, over) = (finished, true);
            else if (found != null) throw No("wrong_run", $"This session is in the run {found.RunId}, not {named}.");
            else if (led.Count > 0) throw No("wrong_run", $"This session led the run {led[0].RunId}, which is over, not {named}.");
            else throw No("not_in_run", "This session isn't in an engineering run. The person starts one from the session's menu.");
        }
        // Only what reads: anything else, and whatever is added later, is refused for a run that is over.
        if (over && tool is not ("engineering_status" or "engineering_read" or "engineering_review_landing"))
            throw No("run_over", $"The run {found.RunId} is over: what it came to can be read (engineering_status, and engineering_read for what its checks and the evaluator of the person's examples printed), and a review of what would land on the person's branch can be asked for (engineering_review_landing). Nothing else about it can be changed. The person can start another run.");
        var coordinator = runs.Of(found.RunId) ?? throw No("not_in_run", "That run isn't open.");
        var run = over ? coordinator.Run : found;
        var lead = run.LeadSessionId == session;
        var worker = lead ? null : run.Workers.FirstOrDefault(w => w.SessionId == session);
        // A run that is held takes nothing, and is said to be held before anything is done for the call: no folder is
        // read, nothing is looked up in the repository and nothing is waited for. What only reads the run stays.
        if (runs.HeldOf(run.RunId) is { } heldBecause && tool is not ("engineering_status" or "engineering_wait" or "engineering_read" or "engineering_brief"))
            throw No(EngineeringCoordinator.Quarantined, heldBecause);

        Task<JsonObject> Taken(EngineeringCommand command) => Answered(coordinator.SendAsync(command));
        async Task<JsonObject> Answered(Task<EngineeringResult> sent)
        {
            var r = await sent;
            if (!r.Ok) throw No(r.Code ?? "refused", r.Message ?? "That wasn't taken.");
            var answer = new JsonObject { ["ok"] = true, ["version"] = r.Version };
            if (r.TaskId != null) answer["taskId"] = r.TaskId;
            if (r.AttemptId != null) answer["attemptId"] = r.AttemptId;
            if (r.QuestionId != null) answer["questionId"] = r.QuestionId;
            if (r.TaskIds != null) answer["taskIds"] = new JsonObject(r.TaskIds.Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value)));
            return answer;
        }
        async Task<string> Send(EngineeringCommand command) => (await Taken(command)).ToJsonString();

        switch (tool)
        {
            case "engineering_status":
                // The lead is about to be told what there is to take, and may pass it on: the branch is looked at first,
                // so it is never told of a command for a branch as it was some time ago.
                if (lead) await runs.RevalidateAsync(run.RunId);
                return View(coordinator.Run, session, runs.Sight(run.RunId)).ToJsonString();

            case "engineering_wait":
            {
                var after = Number("afterVersion") ?? throw No("missing", "Give afterVersion: the version your last answer carried.");
                var seconds = Math.Clamp(Number("timeoutSeconds") ?? DefaultWait, 1, MaxWait);
                var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void On(EngineeringRun r) { if (r.RunId == run.RunId && r.Version > after) changed.TrySetResult(); }
                runs.Changed += On;
                try
                {
                    if (coordinator.Run.Version <= after)
                        await Task.WhenAny(changed.Task, Task.Delay(TimeSpan.FromSeconds(seconds), cancel));
                    cancel.ThrowIfCancellationRequested();   // the wait was given up: the run goes on
                }
                finally { runs.Changed -= On; }
                if (lead) await runs.RevalidateAsync(run.RunId);
                var now = coordinator.Run;
                return now.Version > after ? View(now, session, runs.Sight(run.RunId)).ToJsonString()
                    : new JsonObject { ["timedOut"] = true, ["version"] = now.Version, ["next"] = "Nothing has changed. Wait again, or go back to the person: the run carries on without you." }.ToJsonString();
            }

            case "engineering_plan":
            {
                if (!lead) throw No("not_lead", "Only the run's lead gives it its plan. If your task needs more work than you were given, say so in your result.");
                var request = Needed("requestId", MaxRequestId);
                var expected = Number("expectedPlanRevision") ?? throw No("missing", "Give expectedPlanRevision: the planRevision engineering_status shows.");
                PlanProposal? plan;
                try { plan = args.Deserialize<PlanProposal>(EngineeringRun.Json); }
                catch (JsonException ex) { throw No("invalid_plan", "The plan isn't in the shape the tool describes: " + ex.Message); }
                return await Send(new SubmitPlan(request, expected, plan ?? new PlanProposal()));
            }

            case "engineering_submit":
            {
                if (worker == null) throw No("not_worker", "Only a worker hands in a task. As the lead you plan, and LlamaTree records the results.");
                var (request, taskId, attemptId, handoff) = (Needed("requestId", MaxRequestId), Needed("taskId", 64), Needed("attemptId", 64), Needed("handoffId", 64));

                // The second step: the worker sends back the token it was given for what was frozen, and that commit
                // and tree, and nothing else, become its result.
                if (Text("captureToken")?.Trim() is { Length: > 0 } token)
                {
                    if (token.Length > 128) throw No("wrong_token", "That isn't a captureToken LlamaTree gave: send it exactly as it was given to you.");
                    string[]? late = null;
                    // Outside the run's own queue, and only for the caller's own frozen hand-in with the right token:
                    // the commit must still be the one the run keeps for the attempt, and what the folder holds beyond
                    // it by now is looked for, so the worker is told that it is not part of the result.
                    if (coordinator.Run.Attempt(attemptId) is { } mine && mine.WorkerId == worker.Id && AttemptStatus.Frozen(mine) && EngineeringScheduler.CaptureToken(mine) == token)
                    {
                        string? pinned;
                        try { pinned = await CandidateBuilder.RetainedAsync(run.RepoIdentity, run.RunId, mine.AttemptId); }
                        catch (ArgumentException) { pinned = null; }
                        if (pinned != mine.FrozenCommit)
                            throw No("capture_uncertain", $"LlamaTree froze this hand-in as commit {mine.FrozenCommit}, and the run no longer keeps that commit for it ({(pinned == null ? "it keeps none" : "it keeps " + pinned)}). What would be recorded isn't certain, so nothing was. Tell the person: the task can be given out again.");
                        late = await WrittenSinceAsync(run.RepoIdentity, mine, cancel);
                    }
                    // Under the id the worker gave, as it gave it: a confirmation's answer is kept apart from the answers
                    // to everything else the worker asks (EngineeringScheduler.Actor), so both calls of a hand-in can
                    // carry the same id and no other id of the worker's is taken up.
                    var confirmed = await Taken(new ConfirmResult(request, worker.Id, taskId, attemptId, handoff, token));
                    return (await HandInAsync(confirmed, coordinator.Run, attemptId, late)).ToJsonString();
                }

                // The first step. Where something carries out the run's work, the folder of someone who writes is read
                // inside this call, before the hand-in is noted and before anything is answered: what is frozen for
                // the hand-in is the folder as it was read then, and nothing written after this call is answered.
                var hand = new SubmitResult(request, worker.Id, taskId, attemptId, handoff, Needed("summary", MaxSummary), Text("verdict"));
                var handed = await Answered(coordinator.HandIn is { } read ? read(hand) : coordinator.SendAsync(hand));
                // A review changes no files: it is handed in with its verdict, in this one call.
                if (coordinator.Run.TaskOf(coordinator.Run.Attempt(attemptId)?.TaskId)?.Kind is TaskKind.Review or TaskKind.CombinedReview) return handed.ToJsonString();
                // What was read is then checked and frozen beside this call. Waited for a while, so that the answer
                // can say what was frozen; the hand-in stands whether or not it is.
                await FrozenAsync(coordinator, attemptId, Math.Clamp(Number("waitSeconds") ?? DefaultCaptureWait, 0, MaxWait), cancel);
                return (await HandInAsync(handed, coordinator.Run, attemptId)).ToJsonString();
            }

            case "engineering_claim":
            {
                if (worker == null) throw No("not_worker", "Only a worker of the run takes a task. As the lead you plan, and LlamaTree hands the tasks out.");
                // Only what the caller sent, and who it is: nothing of the task as it is now goes into the request, so
                // the same claim sent again after a lost answer is the same request, though the task has been taken
                // since (by this very claim). Against which state of the task it's made is the caller's to say, and
                // is decided with every other claim, in turn.
                if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("expectedTaskVersion", out var stated) && stated.ValueKind != JsonValueKind.Null && Number("expectedTaskVersion") == null)
                    throw No("invalid", "expectedTaskVersion is the whole number engineering_status shows as the task's taskVersion.");
                return await Send(new ClaimTask(Needed("requestId", MaxRequestId), worker.Id, Needed("taskId", 64), Number("expectedTaskVersion")));
            }

            case "engineering_brief":
            {
                if (worker == null) throw No("not_worker", "A brief is a worker's, for the task it has. As the lead, engineering_status shows you the goal, the constraints and every task.");
                // Its own go, by the session it was started for, in the run as it is now: a task taken back or given
                // to someone else is no longer this session's to read, and the one who has it now reads its own.
                var now = coordinator.Run;
                var mine = now.ActiveIn(session);
                if (Text("attemptId") is { Length: > 0 } other && other != mine?.AttemptId)
                    throw No("not_yours", "That brief isn't this session's to read: a brief is read by the session its task was given to, while it has it.");
                if (mine == null || now.TaskOf(mine.TaskId) is not { } task) throw No("no_task", "You have no task now, so there's no brief to read. Call engineering_status.");
                var text = EngineeringPrompts.Whole(now, task, mine);
                var version = EngineeringPrompts.VersionOf(text);
                if (Text("briefVersion") is { Length: > 0 } read && read != version)
                    throw No("brief_changed", $"The brief is now {version}, not the {read} you were reading: read it again from the start (leave out cursor and briefVersion).");
                var from = Math.Clamp(Number("cursor") ?? 0, 0, text.Length);
                var page = text.Substring(from, Math.Min(PageSize, text.Length - from));
                var answer = new JsonObject { ["taskId"] = task.Id, ["attemptId"] = mine.AttemptId, ["briefVersion"] = version, ["characters"] = text.Length, ["text"] = page, ["version"] = now.Version };
                if (from + page.Length < text.Length) answer["nextCursor"] = from + page.Length;
                return answer.ToJsonString();
            }

            case "engineering_question":
            {
                if (worker == null) throw No("not_worker", "A worker's question goes to the person through here. As the lead, ask the person in your own conversation.");
                if (args.TryGetProperty("proposeScenario", out var proposal))
                {
                    if (!runs.Enabled || run.Repair != null || run.Demo != null || !EngineeringApplications.Configured(run) ||
                        run.ActiveOf(worker.Id)?.AttemptId != Needed("attemptId", 64) || proposal.GetRawText().Length > 64000 ||
                        !new WorkflowOptions(runs.Store, run.RepoIdentity).Get().Applications ||
                        await Git.RepoTrust.RefusalAsync(run.RepoIdentity, "propose an application scenario") != null)
                        throw No("not_allowed", "Propose a change only in your active task on this trusted run.");
                    try
                    {
                        var id = new Teams.Engineering.ApplicationTests.ApplicationEditor(runs.Store, coordinator)
                            .Propose("worker:" + worker.Id, proposal.GetRawText(), Needed("text", MaxQuestion));
                        return new JsonObject { ["proposal"] = id, ["approved"] = false }.ToJsonString();
                    }
                    catch (ArgumentException e) { throw No("proposal_refused", e.Message); }
                }
                return await Send(new AskQuestion(Needed("requestId", MaxRequestId), worker.Id, Needed("attemptId", 64), Needed("text", MaxQuestion)));
            }

            case "engineering_ask_peer":
            {
                if (worker == null) throw No("not_worker", "A request between tasks is put by whoever has one task to whoever has another. As the lead you can message a worker (send_message), or change the plan.");
                var kind = Text("kind")?.Trim() is { Length: > 0 } said ? said : DecisionKind.Peer;
                // Who asks is this session and the worker it is, as LlamaTree knows them; the task asked is named as the run names it.
                return Requested(await coordinator.SendAsync(new AskPeer(Needed("requestId", MaxRequestId), worker.Id, session, Needed("task", 200), Needed("question", TaskDecisions.MaxQuestion), kind)), coordinator.Run, tool);
            }

            case "engineering_decide":
            {
                if (worker == null) throw No("not_worker", "A request between tasks is answered by whoever has the task it was put to. What is passed to you as the lead you settle through the plan (engineering_plan).");
                var kind = Text("kind")?.Trim() is { Length: > 0 } said ? said : DecisionKind.Peer;
                return Requested(await coordinator.SendAsync(new AnswerPeer(session, Text("requestId")?.Trim() is { Length: > 0 } id ? id : Needed("request_id", 64), Needed("decision", TaskDecisions.MaxDecision), kind)), coordinator.Run, tool);
            }

            case "engineering_withdraw":
            {
                if (worker == null) throw No("not_worker", "A request between tasks is taken back by whoever put it.");
                return Requested(await coordinator.SendAsync(new WithdrawPeer(session, Text("requestId")?.Trim() is { Length: > 0 } id ? id : Needed("request_id", 64))), coordinator.Run, tool);
            }

            case "engineering_review_landing":
            {
                // For the person, through the lead: a review of exactly what the latest check against the branch combined.
                // The branch is looked at first, so one isn't asked for of something that no longer would land.
                if (!lead) throw No("not_lead", "Only the run's lead asks for a review of what would land, and only when the person wants one.");
                await runs.RevalidateAsync(run.RunId);
                if (EngineeringCombined.WhyNot(coordinator.Run, Text("landingId")?.Trim() is { Length: > 0 } named0 ? named0 : null, sight: runs.Sight(run.RunId)) is var (code, why)) throw No(code, why);
                var landing = coordinator.Run.Landings[^1];
                var asked = await Taken(new RequestLandingReview(landing.Id));
                (asked["landingId"], asked["commit"]) = (landing.Id, landing.Commit);
                asked["next"] = "Asked for. A reviewer of this run is given the combined result in a session of its own that changes no files. engineering_status shows where it stands under landing (combinedReview, reviewsText). The command to take the result is as it was: what the review comes to changes what the landing is called, not whether the person may take it.";
                return asked.ToJsonString();
            }

            case "engineering_read":
            {
                var id = Needed("artifactId", 64);
                // The lead's own scope, narrower than the window's (EngineeringLogs.ForLead): what the checks printed on
                // a result or on what would land, there with a file broken on purpose, and what the evaluator of the
                // person's examples printed (a block's action tells the lead to read that). Looked up in this run alone.
                // Workers are given what they need in their folder and their task, and read nothing here.
                if (!lead || EngineeringLogs.Read(run, runs.Store, id, Number("cursor") ?? 0, PageSize, leadOnly: true) is not { } page)
                    throw No("not_yours", "There's nothing by that id for this session to read.");
                // Gone is said as gone, by what it was: no other go's output is given for it.
                if (page.State == EngineeringLogs.Expired) throw No("gone", page.Note ?? "That output is no longer kept.");
                var answer = new JsonObject { ["text"] = page.Text, ["what"] = page.Log.What, ["characters"] = page.Characters, ["version"] = run.Version };
                if (page.Next is { } next) answer["nextCursor"] = next;
                if (page.Cut) (answer["cut"], answer["note"]) = (true, page.Note);
                return answer.ToJsonString();
            }
        }
        throw No("unknown_tool", $"There's no tool {tool}.");
    }

    /// <summary>
    /// What a worker is told of a request between tasks once its call was applied: the request as a peer may see it
    /// (<see cref="TaskDecisions.View"/>: the two tasks by name, and no id of a go at either), and what happens next.
    /// A refusal is thrown with its code, also one that left the request changed (an answer that came too late).
    /// </summary>
    private static string Requested(EngineeringResult r, EngineeringRun run, string tool)
    {
        if (!r.Ok) throw No(r.Code ?? "refused", r.Message ?? "That wasn't taken.");
        var answer = new JsonObject { ["ok"] = true, ["version"] = r.Version };
        if (run.Decisions.FirstOrDefault(d => d.RequestId == r.DecisionId) is not { } kept) return answer.ToJsonString();
        var shown = TaskDecisions.View(kept);
        (answer["requestId"], answer["request"]) = (shown.RequestId, EngineeringBoard.Requests([shown])[0]!.DeepClone());
        var passed = shown.EscalatedTo == DecisionTarget.Lead
            ? "the lead, who settles it through the plan: nothing about either task changes until the plan does"
            : "the person, as a question of the task that asked: that task's time stops until they answer in LlamaTree's window, and the answer appears under questions in engineering_status";
        answer["next"] = (tool, shown.State) switch
        {
            ("engineering_ask_peer", DecisionState.Open) => $"Asked, as request {shown.RequestId}. Whoever has \"{shown.To}\" is told. Their answer is sent to you as a message and appears under requests in engineering_status: wait with engineering_wait (afterVersion: this version), or carry on with what doesn't depend on it. It changes nothing about what either task may change. To take it back, call engineering_withdraw (requestId {shown.RequestId}).",
            ("engineering_ask_peer", DecisionState.Escalated) => $"Kept as request {shown.RequestId}. It isn't one for whoever has \"{shown.To}\" to settle, so it goes to {passed}.",
            ("engineering_decide", DecisionState.Resolved) => "Kept as your answer, once: whoever asked is told. It changes nothing about what either task may change; that stays what the plan says.",
            ("engineering_decide", DecisionState.Escalated) => $"Not settled, as you said it isn't yours to settle: it goes to {passed}. Whoever asked is told.",
            ("engineering_withdraw", _) => "Taken back. Whoever was asked no longer has it to answer.",
            _ => "Kept.",
        };
        return answer.ToJsonString();
    }

    /// <summary>Waits until the folder of <paramref name="attemptId"/>'s hand-in is frozen, or the hand-in is over some other way, for at most <paramref name="seconds"/>.</summary>
    private async Task FrozenAsync(EngineeringCoordinator coordinator, string attemptId, int seconds, CancellationToken cancel)
    {
        static bool Pending(EngineeringRun r, string id) => r.Attempt(id) is { } a && AttemptStatus.CapturePending(a);
        var runId = coordinator.Run.RunId;
        if (seconds <= 0 || !Pending(coordinator.Run, attemptId)) return;
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void On(EngineeringRun r) { if (r.RunId == runId && !Pending(r, attemptId)) settled.TrySetResult(); }
        runs.Changed += On;
        try
        {
            if (Pending(coordinator.Run, attemptId)) await Task.WhenAny(settled.Task, Task.Delay(TimeSpan.FromSeconds(seconds), cancel));
            cancel.ThrowIfCancellationRequested();   // the wait was given up: the hand-in stands, and is asked about again
        }
        finally { runs.Changed -= On; }
    }

    /// <summary>
    /// The files in the folder of <paramref name="attempt"/> that differ now from what was frozen for it: written
    /// since, and so no part of what is about to be confirmed. Looked for before the confirmation is sent, while the
    /// folder is still the attempt's own. Null when that couldn't be told in time.
    /// </summary>
    private async Task<string[]?> WrittenSinceAsync(string repo, EngineeringAttempt attempt, CancellationToken cancel)
    {
        if (attempt.Worktree == null || !Directory.Exists(attempt.Worktree)) return null;
        try
        {
            if (await changes.SnapshotAsync(attempt.Worktree).WaitAsync(LookFor, cancel) is not { } now) return null;
            var differ = await Git.GitService.RunAsync(repo, ["diff", "--no-ext-diff", "--no-textconv", "--no-renames", "--name-only", "-z", attempt.FrozenCommit!, now, "--"], ct: cancel, maxOutputBytes: 1 << 20, timeout: LookFor);
            return differ.Ok && !differ.Truncated ? differ.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries) : null;
        }
        catch (TimeoutException) { return null; }
    }

    /// <summary>
    /// What a worker is told of its hand-in as it stands in <paramref name="run"/>, added to <paramref name="answer"/>:
    /// still to be frozen; frozen, with the commit, the tree and the token to confirm them with, said plainly not to
    /// be a recorded result; or recorded, with the commit and tree that are the result. Always read from the run, so
    /// the same call sent again is told of the very commit that was frozen the first time. Throws when the hand-in was
    /// refused or is over, with why.
    /// </summary>
    /// <param name="late">For a confirmation: the files that differ in the folder from what was frozen, when that was looked for.</param>
    private static async Task<JsonObject> HandInAsync(JsonObject answer, EngineeringRun run, string attemptId, string[]? late = null)
    {
        if (run.Attempt(attemptId) is not { } a) throw No("unknown_attempt", "There's no such attempt in this run.");
        if (a.Status == AttemptStatus.Accepted && a.OutputCommit != null)
        {
            (answer["recorded"], answer["state"], answer["outputCommit"], answer["outputTree"]) = (true, "recorded", a.OutputCommit, a.OutputTree);
            var beyond = late is { Length: > 0 } ? $" Your folder has changed since it was frozen ({Named(late)}): that is not part of your result. It is left in your folder, and kept as a commit of its own before the folder is used again or removed." : "";
            if (late != null) answer["writtenSinceFrozen"] = new JsonArray([.. late.Take(MaxNamed).Select(p => (JsonNode)p)]);
            answer["next"] = $"Recorded. Your task's result is commit {a.OutputCommit} (tree {a.OutputTree ?? "not noted"}), exactly as your folder was frozen, and nothing else.{beyond}";
            return answer;
        }
        if (AttemptStatus.Frozen(a))
        {
            (answer["recorded"], answer["state"], answer["frozenCommit"], answer["frozenTree"], answer["captureToken"]) = (false, "frozen", a.FrozenCommit, a.FrozenTree, EngineeringScheduler.CaptureToken(a));
            if (a.FrozenChanged != null) (answer["changed"], answer["changedCount"]) = (new JsonArray([.. a.FrozenChanged.Take(MaxNamed).Select(p => (JsonNode)p)]), a.FrozenChangedCount ?? a.FrozenChanged.Count);
            else if (a.StartCommit != null && await Git.GitService.RunAsync(run.RepoIdentity, ["diff", "--no-ext-diff", "--no-textconv", "--no-renames", "--name-only", "-z", a.StartCommit, a.FrozenCommit!, "--"], maxOutputBytes: 1 << 20) is { Ok: true, Truncated: false } diff)
            {
                var files = diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
                (answer["changed"], answer["changedCount"]) = (new JsonArray([.. files.Take(MaxNamed).Select(p => (JsonNode)p)]), files.Length);
            }
            answer["next"] = $"PROVISIONAL: this is a receipt for what was frozen, not a recorded result. LlamaTree froze your folder as commit {a.FrozenCommit} (tree {a.FrozenTree})"
                + (a.PreparedCommit != null ? ", as it read it during your first call to hand in, before that call was answered" : "") + "; changed lists the files that differ in it from where your task started. "
                + $"If that is what you mean to hand in, call engineering_submit again with the same taskId, attemptId and handoffId and captureToken set to the one given here: only then is that commit recorded as your result. You have {run.Limits.LaunchMinutes} minutes to do so; after that the task is held for the person, with nothing recorded. "
                + "Anything written to your folder after it was read is not in that commit and will not be part of your result, also where it changes a file that changed lists. Handing in again without the token offers this same commit again; it never reads the folder anew.";
            return answer;
        }
        if (AttemptStatus.CapturePending(a))
        {
            (answer["recorded"], answer["state"]) = (false, "capturePending");
            answer["next"] = "PROVISIONAL: your hand-in is noted and nothing is recorded yet. "
                + (a.PreparedCommit != null ? $"LlamaTree read your folder during this call, as commit {a.PreparedCommit}, and is still checking it: what you write to the folder now is not part of your hand-in. " : "LlamaTree has not frozen your folder yet; write nothing to it. ")
                + "Call engineering_submit again exactly as you just did (or engineering_status) for the commit it was frozen as and the captureToken, then confirm with that token.";
            return answer;
        }
        // Put back as not handed in: what the folder held at the call wasn't certain, and nothing was read in its place.
        if (a.Status is AttemptStatus.Running or AttemptStatus.Reserved or AttemptStatus.Blocked)
            throw No("capture_uncertain", (run.TaskOf(a.TaskId)?.Note ?? "LlamaTree can't be certain what your folder held at the call that handed it in, so nothing was frozen and nothing is recorded.") + " Check that your folder holds what you mean to hand in, and call engineering_submit again as for a first hand-in.");
        throw a.Status == AttemptStatus.Failed
            ? No("capture_refused", $"Your hand-in wasn't taken, and nothing is recorded as this task's result: {a.Error ?? "LlamaTree couldn't freeze your folder."}")
            : No("superseded", "That attempt is over: the task was taken back or given out again. Nothing was recorded for it. Stop work on it.");
    }

    private static string Named(string[] files) => string.Join(", ", files.Take(5)) + (files.Length > 5 ? $", and {files.Length - 5} more" : "");

    /// <summary>
    /// What <paramref name="session"/> may see of <paramref name="run"/>: the lead the whole board, with what its result
    /// is said to be (<see cref="ResultDecision"/>, the same decision the window and the record carry); a worker its own
    /// task and nothing of anyone else's.
    /// </summary>
    /// <param name="sight">What is known of the run where it is shown and isn't in the run itself (see <see cref="RunSight"/>). Null: nothing.</param>
    internal static JsonObject View(EngineeringRun run, string session, RunSight? sight = null)
    {
        if (sight?.Held is not { } held) return Seen(run, session, sight);
        // Held: nothing is given out, taken or decided until the run can be saved, and its agents are told so in place of
        // what to do next. The lead still sees the board, as it was kept. A worker is shown that the run is held and
        // nothing else: no task to take, no ids or token to hand in with, since none of them would be taken.
        var view = run.LeadSessionId == session ? Seen(run, session, sight)
            : new JsonObject { ["runId"] = run.RunId, ["version"] = run.Version, ["planRevision"] = run.PlanRevision, ["status"] = RunStatus.Shown(EngineeringScheduler.Status(run), ResultDecision.Of(run).Label), ["you"] = "worker" };
        view["held"] = held;
        view["next"] = "This run is held: LlamaTree couldn't save it when it opened it again, so no task is given out, nothing handed in is taken and nothing about it can be changed until it can be saved. "
            + (run.LeadSessionId == session ? "Tell the person, who can have it tried again in LlamaTree's window: " : "Leave your folder as it is and wait; the person has been told: ") + held;
        return view;
    }

    private static JsonObject Seen(EngineeringRun run, string session, RunSight? sight)
    {
        var status = EngineeringScheduler.Status(run);
        var view = new JsonObject { ["runId"] = run.RunId, ["version"] = run.Version, ["planRevision"] = run.PlanRevision, ["status"] = RunStatus.Shown(status, ResultDecision.Of(run).Label) };
        // A demonstration's run says so to everyone in it, before anything else it says.
        if (run.Demo != null) view["demo"] = run.Demo;
        if (run.LeadSessionId == session)
        {
            view["you"] = "lead";
            view["goal"] = run.Goal;
            if (run.Constraints.Count > 0) view["constraints"] = new JsonArray([.. run.Constraints.Select(c => (JsonNode)c)]);
            view["roles"] = new JsonArray([.. run.Roles.Select(r => (JsonNode)new JsonObject { ["id"] = r.Id, ["title"] = r.Title, ["writes"] = r.Writes, ["reviews"] = r.Reviews })]);
            view["limits"] = new JsonObject
            {
                ["maxTasks"] = run.Limits.MaxTasks, ["sessionsAtOnce"] = run.Limits.MaxActive, ["minutesPerTask"] = run.Limits.TaskMinutes,
                // How many may write, and how many of them at once: the lower of that and sessionsAtOnce.
                ["writerPool"] = EngineeringBoard.Concurrency(run).WriterPool, ["writersAtOnce"] = EngineeringBoard.Concurrency(run).Effective,
                ["planChangesLeft"] = Math.Max(0, run.Limits.Replans - Math.Max(0, run.PlanRevision - 1)),
            };
            // The mode the person chose, how many writers may work now under it and why: it bounds who is given work, and nothing about what the result is held to.
            view["mode"] = EngineeringBoard.Mode(run);
            view["launches"] = EngineeringBoard.Launches(run);
            // The budget the person chose, what is counted against it and what can't be, and, when it is reached, what was in hand and where it is kept.
            if (RunBudget.Json(run) is { } budget) view["budget"] = budget;
            view["checks"] = new JsonArray([.. run.Checks.Select(c => (JsonNode)c.Name)]);
            view["tasks"] = new JsonArray([.. run.Tasks.Select(t =>
            {
                var o = new JsonObject { ["id"] = t.Id, ["kind"] = t.Kind, ["title"] = t.Title, ["status"] = t.Status };
                if (t.Key.Length > 0) o["key"] = t.Key;
                if (t.DependsOn.Count > 0) o["dependsOn"] = new JsonArray([.. t.DependsOn.Select(d => (JsonNode)d)]);
                if (t.Note != null) o["note"] = t.Note;
                if (t.Exception != null) o["acceptedAsItIsBecause"] = t.Exception;
                if (t.ExceptionFor != null) o["acceptedFor"] = t.ExceptionFor.ToJson();
                if (run.Attempt(t.CurrentAttemptId) is { } a)
                {
                    // Handed in by someone who writes, and not yet the task's result: which of the two steps it waits for.
                    if (!TaskKind.Reads(t.Kind) && a.Status == AttemptStatus.Submitted)
                        o["handIn"] = AttemptStatus.Frozen(a) ? $"frozen as commit {a.FrozenCommit}, waiting for its worker to confirm it: not recorded yet" : "capture pending: LlamaTree is freezing its folder, and nothing is recorded yet";
                    if (a.Summary != null) o["summary"] = a.Summary;
                    if (a.Verdict != null) o["verdict"] = a.Verdict;
                }
                return (JsonNode)o;
            })]);
            view["evidence"] = new JsonArray([.. run.Evidence.Select(e => (JsonNode)new JsonObject
            {
                ["id"] = e.EvidenceId, ["checks"] = run.Checks.FirstOrDefault(c => c.Id == e.ProfileId)?.Name ?? e.ProfileId, ["outcome"] = e.Outcome, ["note"] = e.Note, ["candidate"] = e.CandidateCommit, ["output"] = e.LogRef,
                ["for"] = e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) == true ? "landing" : "result",
                // Each step for itself: what it came to, the exit code it ended with, and where the two disagree.
                ["steps"] = EngineeringBoard.Steps(e),
                // Each time a file was broken on purpose for this go, with the id its own output is read by (engineering_read).
                ["probes"] = EngineeringBoard.Probes(EngineeringLogs.Probes(e)),
                // What the work changed of its own tests, as far as its diff shows: for the person and the reviewer to look at.
                ["flags"] = EngineeringBehaviour.Flags(e),
            })]);
            // The examples the person gave for the run, as they are kept, and what they show of the result: the result is
            // held to them besides its own tests, and you can't change them.
            if (EngineeringBehaviour.Json(run) is { } acceptance) view["acceptance"] = acceptance;
            // What LlamaTree found of where a failed go comes from: a diagnosis for whoever mends it, and never a result.
            if (EngineeringIsolation.Json(run) is { } diagnoses) view["diagnoses"] = diagnoses;
            // What the result is said to be, worked out in one place: report it in these terms and no others.
            var decision = ResultDecision.Of(run);
            view["decision"] = decision.ToJson();
            WorkflowDisplay.Add(view, run);
            // What would land on the person's branch: the latest go at it, with a command only when it is the one to take
            // now. While nothing is offered, landingWithheld says why, and no command from before is to be passed on.
            if (EngineeringBoard.Offer(run, sight) is { } offer)
            {
                // The one command there is to take the result with, as every other place has it; none while landingWithheld says why.
                if (offer.Command != null) view["take"] = new JsonObject { ["command"] = offer.Command, ["commit"] = offer.Commit, ["confirm"] = offer.Confirm, ["combinedWithTheBranch"] = offer.Combined };
                if (EngineeringBoard.Latest(offer) is { } landing) view["landing"] = landing;
                if (offer.Withheld != null) view["landingWithheld"] = offer.Withheld;
                if (offer.Earlier.Count > 0) view["earlierLandings"] = EngineeringBoard.EarlierGoes(offer);
                // Whether a review of what would land can be asked for (engineering_review_landing), and why not when it can't.
                if (EngineeringBoard.ReviewCombined(run, sight) is { } reviewCombined) view["reviewCombined"] = reviewCombined;
            }
            // What stands between the result and its being verified and offered, each with why and what the person can do about it: tell them in these words.
            view["blocks"] = RepositoryProfiles.Blocks(run, sight);
            if (RunStatus.Over(status)) view["readOnly"] = true;
            // Every request between tasks, as a peer may see it. One passed to the lead is the lead's to settle, through the plan.
            if (run.Decisions.Count > 0) view["requests"] = EngineeringBoard.Requests(run.Decisions.Select(TaskDecisions.View));
            if (run.Limits.IndependentReview) view["independentReview"] = "On: while a review of the candidate is still to come in, nothing goes from you or from anyone who wrote to a reviewer.";
            // The run in numbers, the same as the window and the record give them: sessions and goes apart, the waits, each kind of go at the checks, and what was used.
            view["numbers"] = EngineeringBoard.Summary(run, DateTime.UtcNow);
            var open = run.Questions.Where(q => q.Status == EngineeringQuestion.Open).ToList();
            if (open.Count > 0) view["waitingForThePerson"] = new JsonArray([.. open.Select(q => (JsonNode)q.Text)]);
            view["next"] = status switch
            {
                RunStatus.Planning => "Give the run its plan with engineering_plan: implementation tasks only, each with what it's accepted by, who may take it and where it may write. LlamaTree adds the combining, the checks and the reviews, starts the sessions, and records the results.",
                RunStatus.Active or RunStatus.Verifying => "The run is under way; LlamaTree hands out the tasks and checks the result. Wait with engineering_wait (afterVersion: this version), or go back to the person. If the plan turns out wrong, give the whole plan again with engineering_plan (expectedPlanRevision: this planRevision).",
                RunStatus.WaitingForUser => "Nothing can go on until the person answers what's listed under waitingForThePerson, in LlamaTree's window. Tell them.",
                RunStatus.NeedsDecision when RunBudget.Stopped(run) is { } atBudget => "The run reached its budget, which is neither a failure nor a pass: " + atBudget.Why + " No new work is given out. What was in hand is listed under budget.stop.recoverable, with the commit each is kept as. Tell the person: raising the budget and carrying on, accepting what there is, or stopping the run is theirs to decide in LlamaTree's window, and not yours.",
                RunStatus.NeedsDecision => "Something failed or was found that the run can't settle: see the tasks' notes. Tell the person what and why; what happens next is theirs to decide in LlamaTree's window. A task that failed because the plan was wrong you can put right yourself: give the whole plan again with that task changed (engineering_plan, expectedPlanRevision: this planRevision).",
                RunStatus.Paused => "The person paused the run.",
                // Over, with a result. What it is called is the decision's label, never the run's state: a run nobody was
                // asked to review ends too, and its result is not verified and has no clean review.
                RunStatus.Verified or RunStatus.AcceptedWithException =>
                    $"{decision.Text}. This run is over. Checks: {decision.ChecksText}. Reviews: {decision.ReviewsText}."
                    + string.Concat(decision.Notes.Select(n => " " + n))
                    + " Report it to the person in exactly these terms, adding nothing the decision doesn't say. The result isn't on any branch of theirs until they put it there."
                    + (EngineeringBoard.Offer(run, sight) is { Withheld: { } withheld } ? " Give them no command to take it with for now: " + withheld
                        : EngineeringBoard.Offer(run, sight) is { Command: { } command } ? $" The one command to take it with is under take ({command}): give them that one and no other, and ask again (engineering_status) before you repeat it later, since it stands only while their branch stays where it was looked at." : ""),
                _ => "The run was stopped.",
            };
            return view;
        }

        view["you"] = "worker";
        // Its own go, by the session it was started for: not whatever its place in the run has been given since.
        if (run.ActiveIn(session) is not { } attempt || run.TaskOf(attempt.TaskId) is not { } task)
        {
            // Where workers take their own: what's ready for this one's role, if its place in the run is still its own.
            var me = run.Workers.FirstOrDefault(w => w.SessionId == session);
            var ready = me == null || run.AutoAssign || run.Phase != RunPhase.Active || run.ActiveOf(me.Id) != null ? []
                : run.Tasks.Where(t => t.Status == WorkStatus.Ready && !TaskKind.ByHost(t.Kind) && !TaskKind.Reads(t.Kind) && t.AllowedRoleIds.Contains(me.RoleId)).ToList();
            if (ready.Count > 0)
            {
                view["ready"] = new JsonArray([.. ready.Select(t => (JsonNode)new JsonObject
                {
                    // The task as this worker read it: a claim says so (expectedTaskVersion), and one made against an earlier state loses.
                    ["taskId"] = t.Id, ["taskVersion"] = t.TaskVersion, ["title"] = t.Title, ["acceptance"] = new JsonArray([.. t.Acceptance.Select(a => (JsonNode)a)]),
                    ["mayChange"] = t.WriteScopes.Count > 0 ? string.Join(", ", t.WriteScopes) : "anywhere in the repository",
                })]);
                if (run.Constraints.Count > 0) view["constraints"] = new JsonArray([.. run.Constraints.Select(c => (JsonNode)c)]);
                view["next"] = "You have no task now, and these are ready for you to take: pick one with engineering_claim (taskId, and expectedTaskVersion: its taskVersion here). You're then given it here, in this session. One nobody takes is given out by LlamaTree after a while.";
                return view;
            }
            view["next"] = RunStatus.Over(status) ? "You have no task now, and the run is over. There's nothing more to do here."
                : "You have no task now: what you were given is handed in, or was taken back. If the run has another task for you, it's given to you here; until then there's nothing to do.";
            return view;
        }
        view["task"] = new JsonObject
        {
            ["taskId"] = task.Id, ["attemptId"] = attempt.AttemptId, ["handoffId"] = attempt.HandoffId, ["kind"] = task.Kind, ["title"] = task.Title, ["status"] = attempt.Status,
            ["acceptance"] = new JsonArray([.. task.Acceptance.Select(a => (JsonNode)a)]),
            ["mayChange"] = TaskKind.Reads(task.Kind) ? "nothing" : task.WriteScopes.Count > 0 ? string.Join(", ", task.WriteScopes) : "anywhere in the repository",
            ["folder"] = attempt.Worktree, ["startsFrom"] = attempt.StartCommit,
        };
        // For a review: what the work changed of its own tests, as far as its diff shows, once the checks on what it reviews are in.
        if (task.Kind == TaskKind.Review && attempt.InputCommits.Count == 1 && EngineeringBehaviour.FlagsOn(run, attempt.InputCommits[0]) is { Count: > 0 } flagged)
            view["task"]!["flags"] = new JsonArray([.. flagged.Take(MaxNamed).Select(f => (JsonNode)EngineeringBehaviour.FlagText(f))]);
        // The whole of what it was given, by the name of its exact text: read a page at a time with engineering_brief.
        var brief = EngineeringPrompts.Whole(run, task, attempt);
        view["task"]!["brief"] = new JsonObject { ["briefVersion"] = EngineeringPrompts.VersionOf(brief), ["characters"] = brief.Length, ["pages"] = (brief.Length + PageSize - 1) / PageSize };
        // Its hand-in, while that isn't yet its result: what was frozen and the token to confirm it with, or that the folder is still to be frozen.
        if (!TaskKind.Reads(task.Kind) && attempt.Status == AttemptStatus.Submitted)
            view["task"]!["handIn"] = AttemptStatus.Frozen(attempt)
                ? new JsonObject { ["recorded"] = false, ["state"] = "frozen", ["frozenCommit"] = attempt.FrozenCommit, ["frozenTree"] = attempt.FrozenTree, ["captureToken"] = EngineeringScheduler.CaptureToken(attempt) }
                : new JsonObject { ["recorded"] = false, ["state"] = "capturePending" };
        // With the token, always what it is a token for: the files that differ in what was frozen from where the task started.
        if (view["task"]!["handIn"] is JsonObject shown && AttemptStatus.Frozen(attempt) && attempt.FrozenChanged != null)
            (shown["changed"], shown["changedCount"]) = (new JsonArray([.. attempt.FrozenChanged.Take(MaxNamed).Select(p => (JsonNode)p)]), attempt.FrozenChangedCount ?? attempt.FrozenChanged.Count);
        view["goal"] = run.Goal;
        // What the person ruled in or out for the whole run binds whoever does a part of it: all of it, as the lead sees it.
        if (run.Constraints.Count > 0) view["constraints"] = new JsonArray([.. run.Constraints.Select(c => (JsonNode)c)]);
        var asked = run.Questions.Where(q => q.AttemptId == attempt.AttemptId).ToList();
        if (asked.Count > 0)
            view["questions"] = new JsonArray([.. asked.Select(q => (JsonNode)new JsonObject { ["text"] = q.Text, ["status"] = q.Status, ["answer"] = q.Answer })]);
        // The requests its task put to another task or was put by one, as a peer may see them: the tasks by their names
        // in the run. And the other tasks someone has now, by those names and nothing else of them, which is who there is to ask.
        if (TaskDecisions.For(run.Decisions, run, session) is { Count: > 0 } requests)
        {
            view["requests"] = EngineeringBoard.Requests(requests);
            if (requests.Any(r => r.State == DecisionState.Open && r.To == TaskDecisions.Alias(run, task)))
                view["requestsNext"] = "A request under requests waits for your answer: answer it with engineering_decide (requestId, decision). A message in reply doesn't settle it.";
        }
        // Not a task whose owner this one is kept apart from (another reviewer of the same candidate, with a session yet or not).
        if (TaskDecisions.Peers(run, attempt) is { Count: > 0 } peers)
            view["peers"] = new JsonArray([.. peers.Select(alias => (JsonNode)alias)]);
        view["next"] = attempt.Status switch
        {
            AttemptStatus.Blocked => "You're waiting for the person's answer. Wait with engineering_wait (afterVersion: this version); the answer appears under questions.",
            AttemptStatus.Submitted when TaskKind.Reads(task.Kind) => "Handed in. LlamaTree checks that your folder is as it was given to you; there's nothing more to do.",
            AttemptStatus.Submitted when AttemptStatus.Frozen(attempt) => $"Not recorded yet. LlamaTree froze your folder as commit {attempt.FrozenCommit} (tree {attempt.FrozenTree}), as it read it during your first call to hand in; task.handIn lists the files that differ in it from where your task started. To make that your result, call engineering_submit with taskId, attemptId, handoffId and the captureToken under task.handIn. What you write to the folder now is not part of it.",
            AttemptStatus.Submitted => "Not recorded yet. LlamaTree is checking what it read of your folder during your call to hand in: what you write to it now is not part of your hand-in. Wait with engineering_wait (afterVersion: this version); task.handIn then carries the commit it was frozen as and the captureToken to confirm it with through engineering_submit.",
            _ => TaskKind.Reads(task.Kind)
                ? "Read the candidate in your folder, change nothing, and hand in with engineering_submit: a summary, and verdict \"clean\" or \"findings\"."
                : "Do the task in your folder and hand in with engineering_submit, in two calls: the first (with a summary) freezes your folder and answers with a captureToken, the second (with that captureToken) records what was frozen as your result. You needn't commit. If you can't go on without a decision, ask with engineering_question. The whole brief of the task, if what you were sent was shortened, is read with engineering_brief.",
        };
        return view;
    }

    public const string ToolsJson = """
          {
            "name": "engineering_status",
            "description": "For a session in a LlamaTree engineering run (it's told so by a [LlamaTree engineering run] message). The lead sees the goal, who takes part, the tasks and where each stands, what the checks came to, what the result is said to be (decision: say verified only when its label is verified, and give each review as the state it has there) and what to do next. A worker sees its own task: what it's accepted by, where it may write, and the ids to hand in with. Call it first, and whenever unsure. The session that led a run can still read it once it is over (readOnly true), and change nothing: its latest run when it is in none, or the one runId names.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "runId": { "type": "string", "description": "For the lead: a run of its own that is over, to read what it came to. Leave out for the run you are in, or your latest when you are in none." }
              }
            }
          },
          {
            "name": "engineering_plan",
            "description": "For the lead of an engineering run: gives the run its plan, as tasks that change files. LlamaTree checks it whole and either takes it or says everything wrong with it. It then starts a session for each task in a worktree of its own, as their dependencies allow, records what each produced, combines the pieces, runs the checks the person approved and has the candidate reviewed: none of that goes in the plan. To change a plan under way, give the whole plan again (every task that should exist, not only the new ones) with the planRevision the run is at: a task given exactly as before (same key, title, acceptance, roles, scopes and dependencies) keeps its work and its result; any other is a new task, and whoever was at work on a task you changed or left out is stopped. The combining, the checks and the reviews are then done afresh. A run allows a few changes only (limits.planChangesLeft).",
            "inputSchema": {
              "type": "object",
              "properties": {
                "requestId": { "type": "string", "description": "An id of your own for this request. Sent again with the same plan (after a dropped connection), it gets the same answer." },
                "expectedPlanRevision": { "type": "integer", "description": "The planRevision engineering_status shows: 0 for the first plan, the current one to change it." },
                "tasks": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "key": { "type": "string", "description": "A short label of your own for the task (letters, digits, - and _), which other tasks' dependsOn use." },
                      "title": { "type": "string" },
                      "allowedRoleIds": { "type": "array", "items": { "type": "string" }, "description": "The roles that may take it, by id (engineering_status lists them). Only roles that write." },
                      "dependsOn": { "type": "array", "items": { "type": "string" }, "description": "Keys of tasks whose accepted result this one starts from." },
                      "writeScopes": { "type": "array", "items": { "type": "string" }, "description": "Where it may change files: paths from the repository's top, a folder ending in /. Tasks whose scopes overlap don't run at the same time; none means anywhere." },
                      "acceptance": { "type": "array", "items": { "type": "string" }, "description": "What must be true for it to be done." },
                      "priority": { "type": "integer", "description": "Higher goes first when there's a choice. Default 0." }
                    },
                    "required": ["key", "title", "allowedRoleIds", "acceptance"]
                  }
                }
              },
              "required": ["requestId", "expectedPlanRevision", "tasks"]
            }
          },
          {
            "name": "engineering_wait",
            "description": "For a session in an engineering run: waits until the run has changed since the version you last saw, then answers as engineering_status does. Answers timedOut when nothing changed in time; the run carries on either way.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "afterVersion": { "type": "integer", "description": "The version your last answer carried." },
                "timeoutSeconds": { "type": "number", "description": "How long to wait, up to 50 seconds. Default 25." }
              },
              "required": ["afterVersion"]
            }
          },
          {
            "name": "engineering_submit",
            "description": "For a worker in an engineering run: hands in your task. A review is handed in with one call (summary and verdict). Work that changes files takes two calls, and only the second records anything. First call (summary, no captureToken): LlamaTree reads your folder once during this call, before it answers (you needn't commit), into a commit it keeps, and answers with recorded false, the frozenCommit and frozenTree, the files changed, and a captureToken. What is frozen is the folder as it was read during the call: something written while the call is under way may or may not be in it, and the answer says exactly what is. That answer is a provisional receipt, not a recorded result. Second call (same taskId, attemptId and handoffId, and that captureToken): exactly that commit and tree are recorded as your result, and the answer says recorded true with outputCommit and outputTree. Finish writing before the first call: what is written to the folder after the first call answered is never part of the result, and a first call sent again offers the same frozen commit, it never reads the folder again. If LlamaTree can't be certain what the folder held at the call (capture_uncertain), nothing is frozen or recorded and you hand in again. Only a recorded result counts as done: what you say in the conversation doesn't.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "requestId": { "type": "string", "description": "An id of your own for this hand-in; both of its calls may carry the same one. A call sent again unchanged gets the same answer." },
                "taskId": { "type": "string" },
                "attemptId": { "type": "string" },
                "handoffId": { "type": "string", "description": "The id your task was handed to you with." },
                "summary": { "type": "string", "description": "What you did, or for a review what you found and where, written for whoever acts next. Required in the first call; the second needs none." },
                "verdict": { "type": "string", "enum": ["clean", "findings"], "description": "For a review only, and required there: clean when nothing needs fixing." },
                "captureToken": { "type": "string", "description": "For the second call only: the captureToken the first call answered with, exactly as given. It stands for one frozen commit and tree; with it, that commit is recorded as your result." },
                "waitSeconds": { "type": "integer", "description": "For the first call: how long to wait for the folder to be frozen before answering that it is still pending, up to 50 seconds. Default 20." }
              },
              "required": ["requestId", "taskId", "attemptId", "handoffId"]
            }
          },
          {
            "name": "engineering_claim",
            "description": "For a worker in an engineering run that has handed its task in and has none: takes a task that is ready, in a run where workers take their own (engineering_status lists them under ready). If two ask for one task, one has it and the other is told who. You're then given the task in this session.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "requestId": { "type": "string", "description": "An id of your own for this request. Sent again unchanged (after a dropped connection), it gets the same answer: the task you took, and the same attempt." },
                "taskId": { "type": "string" },
                "expectedTaskVersion": { "type": "integer", "description": "The taskVersion engineering_status shows for the task under ready. If the task has changed since, the claim is refused and you read again. Left out, the claim is for the task as it is now." }
              },
              "required": ["requestId", "taskId"]
            }
          },
          {
            "name": "engineering_brief",
            "description": "For a worker in an engineering run: reads the whole brief of the task you have now, a page at a time. What was typed into your session is shortened when the goal, the constraints, what the task is accepted by or where it may write don't fit one message, and says so: then read all of this before you start. Only the session a task was given to can read its brief, while it has the task.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "cursor": { "type": "integer", "description": "Where to read from: the nextCursor of the page before. Leave out for the start." },
                "briefVersion": { "type": "string", "description": "The briefVersion of the page before, so the pages are known to be of one brief. Leave out for the start." },
                "attemptId": { "type": "string", "description": "Your attemptId, to be sure which task's brief you read. Left out, it's the task you have now." }
              }
            }
          },
          {
            "name": "engineering_question",
            "description": "For a worker in an engineering run: asks the person something you can't go on without (what the product should do, whether a wider change is wanted). Your task stays yours and its time stops while you wait; the answer appears in engineering_status. Not for permission to run something: the person answers those prompts in your session.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "requestId": { "type": "string", "description": "An id of your own for this request." },
                "attemptId": { "type": "string" },
                "proposeScenario": { "type": "object", "description": "Optional disclosed application scenario. Supply its next version and give the reason in text. This only proposes it for inspection in the window and does not ask a blocking question." },
                "text": { "type": "string", "description": "The question, written to make sense on its own." }
              },
              "required": ["requestId", "attemptId", "text"]
            }
          },
          {
            "name": "engineering_ask_peer",
            "description": "For a worker in an engineering run: asks whoever has another task of the run something the two of you can settle between you, each inside what its own task may already change (\"which error code does the API return for a duplicate?\"), without the lead taking part. The other task is named as engineering_status lists it under peers. The request is kept by the run, the other worker is told, and its answer comes back to you as a message and under requests in engineering_status; your task and its time go on meanwhile. A request and its answer are words: they never change what a task covers, where it may write or who has it. If settling it would change that, say kind \"scope\" and it goes to the lead instead; if what is wanted isn't clear from the goal and the plan, say kind \"ambiguous\" and it goes to the person as a question of your task. Refused when nobody has that task now, when the two of you are kept apart while the candidate is reviewed, and when you would each be waiting on the other.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "requestId": { "type": "string", "description": "An id of your own for this call. Sent again unchanged (after a dropped connection), it is the same request and gets the same answer. The answer carries the run's id for the request, which is what engineering_decide and engineering_withdraw take." },
                "task": { "type": "string", "description": "The task you ask the owner of, by its name under peers in engineering_status." },
                "question": { "type": "string", "description": "What needs deciding, written to make sense on its own. Up to 4,000 characters." },
                "kind": { "type": "string", "enum": ["peer", "scope", "ambiguous"], "description": "peer (the default): the two of you can settle it. scope: it would change what a task covers or who has it, so it is the lead's. ambiguous: what is wanted isn't clear, so it is the person's." }
              },
              "required": ["requestId", "task", "question"]
            }
          },
          {
            "name": "engineering_decide",
            "description": "For a worker in an engineering run: answers a request another task's owner put to your task (you are told of it by a message, and it is under requests in engineering_status). Only this settles it: a message in reply doesn't. It is answered once, and only while you still have the task it was put to, as it was when it was asked: an answer after your task was handed in and accepted, after the plan changed or after the run was stopped is refused, and changes nothing. Decide only what your own task may already change. If answering would change what a task covers or who has it, say kind \"scope\" with why, and it goes to the lead; if what is wanted isn't clear, say kind \"ambiguous\" with why, and it goes to the person.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "requestId": { "type": "string", "description": "The request's id, as the message about it and engineering_status give it." },
                "decision": { "type": "string", "description": "What you decided, written to make sense on its own; or, with kind scope or ambiguous, why it isn't yours to settle. Up to 4,000 characters." },
                "kind": { "type": "string", "enum": ["peer", "scope", "ambiguous"], "description": "peer (the default): this is your answer. scope or ambiguous: it isn't yours to settle, and is passed on." }
              },
              "required": ["requestId", "decision"]
            }
          },
          {
            "name": "engineering_withdraw",
            "description": "For a worker in an engineering run: takes back a request you put to another task's owner that hasn't been answered, because you no longer need it. LlamaTree withdraws a request by itself when the plan changes or either task changes hands or ends.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "requestId": { "type": "string", "description": "The request's id, as engineering_ask_peer answered it and engineering_status lists it." }
              },
              "required": ["requestId"]
            }
          },
          {
            "name": "engineering_review_landing",
            "description": "For the lead of an engineering run, when the person asks for it: asks for a review of what would land on their branch after it moved, which is the run's result combined with the branch (the commit engineering_status shows under landing), and which the run's own reviews never read. A reviewer of this run reads exactly that commit in a new session that can't change files, and its verdict is kept with that check against the branch. It works for a run that is over. It is refused, with why, when the branch hadn't moved (the result itself would land), when the combination didn't pass the checks, when the run has nobody who reviews, when the branch has moved again, or when one is asked for already (reviewCombined in engineering_status says which). It doesn't change the command to take the result.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "landingId": { "type": "string", "description": "The id of the check against the branch, as engineering_status shows it under landing. Leave out for the latest." },
                "runId": { "type": "string", "description": "A run of your own that is over, when it isn't your latest." }
              }
            }
          },
          {
            "name": "engineering_read",
            "description": "For the lead of an engineering run: reads what the run's checks printed, a page at a time (up to 6,000 characters; nextCursor is where the next page starts). It reads exactly these logs, each by the id engineering_status shows for it under evidence: an entry's output (what the checks printed on the result, or for an entry marked for landing on what would land on the person's branch), and the output of each of that entry's probes (the same checks run on a copy with a file broken on purpose, one log for each try). It also reads what the evaluator of the person's own examples printed, by the id a block's action gives as its output where engineering_status says to read what the evaluator printed. Not what the checks printed on the commit the run started from, not the lists of tests by name, not another run's logs, and nothing of a worker's: those ids are refused (not_yours), as is any call from a worker. A log that is no longer kept is refused as gone, naming which it was; one that was cut short when it was kept says so (cut, note). Also for a run of its own that is over.",
            "inputSchema": {
              "type": "object",
              "properties": {
                "artifactId": { "type": "string", "description": "The id of the log: an evidence entry's output, the output of one of its probes, or the output a block's action names for what the evaluator printed." },
                "runId": { "type": "string", "description": "A run of your own that is over, when it isn't the run you are in or your latest." },
                "cursor": { "type": "integer", "description": "Where to read from: the nextCursor of the page before. Leave out for the start." }
              },
              "required": ["artifactId"]
            }
          }
        """;
}
