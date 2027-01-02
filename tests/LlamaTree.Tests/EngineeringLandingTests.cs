using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Teams.Engineering;
using Fixture = LlamaTree.Tests.EngineeringVerificationTests.Fixture;

namespace LlamaTree.Tests;

/// <summary>
/// What a run offers the person to take onto their branch is the command of the go at preparing it that is current,
/// and of no other: a go is noted as begun before any of its work, an earlier command is no longer offered from that
/// moment on (while the new go is under way, when it failed, and when what it came to couldn't be kept), a result that
/// comes in for a go that is no longer the current one is dropped, and after LlamaTree starts again nothing is offered
/// until the branch has been looked at again. Each case has the same course with a save that works beside it. Where
/// two things must happen in an order, a barrier holds one back: no test here waits for time to pass.
/// </summary>
public class EngineeringLandingTests
{
    private static readonly DateTime T0 = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private static EngineeringScheduler Scheduler()
    {
        var (n, h) = (0, 0);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
    }

    private static EngineeringResult Ok(EngineeringResult r)
    {
        Assert.True(r.Ok, r.Code + ": " + r.Message);
        return r;
    }

    private static EngineeringTask Kind(EngineeringRun run, string kind) => run.Tasks.Last(t => t.Kind == kind);
    private static EngineeringAttempt Now(EngineeringRun run, EngineeringTask task) => run.Attempt(task.CurrentAttemptId)!;

    private static int request;
    private static string Id() => "lr" + Interlocked.Increment(ref request);

    private static EngineeringRole Writer => new() { Id = "writer", Title = "Writer", Command = "codex", Writes = true };
    private static EngineeringRole Reviewer => new() { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true };

    private static void HandIn(EngineeringScheduler s, EngineeringRun run, EngineeringTask t, string commit)
    {
        var a = Now(run, t);
        Ok(s.Apply(run, new SubmitResult(Id(), a.WorkerId, t.Id, a.AttemptId, a.HandoffId, "done"), T0));
        Ok(WriterHandIn.Record(s, run, a.AttemptId, commit, T0));
    }

    private static void Review(EngineeringScheduler s, EngineeringRun run)
    {
        var (review, r) = (Kind(run, TaskKind.Review), Now(run, Kind(run, TaskKind.Review)));
        SeenStrictly.Held(r);
        Ok(s.Apply(run, new SubmitResult(Id(), r.WorkerId, review.Id, r.AttemptId, r.HandoffId, "Read it all.", EngineeringScheduler.Clean), T0));
        Ok(s.Apply(run, new Capture(r.AttemptId, null, Unchanged: true), T0));
    }

    /// <summary>A run that is over and verified, by the rules alone: its result is the commit "candidate", and no Git is behind it.</summary>
    internal static (EngineeringScheduler S, EngineeringRun Run) Verified()
    {
        var s = Scheduler();
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Goal = "Do a.", Limits = new EngineeringLimits { FixRounds = 0 },
            Checks = [new CheckProfile { Id = "checks", Name = "Checks", Steps = [new CheckStep { Id = "c1", Executable = "dotnet", Arguments = ["test"], Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/*.trx" }] }],
            Roles = [Writer, Reviewer],
            Preflight = new EngineeringPreflight { Id = "pre1", Checks = [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Passed }] },
        };
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Do a", AllowedRoleIds = ["writer"], Acceptance = ["a works"] }] }), T0));
        HandIn(s, run, run.Tasks.Single(t => t.Key == "a"), "piece");
        Ok(s.Apply(run, new Capture(Now(run, Kind(run, TaskKind.Integration)).AttemptId, "candidate"), T0));
        var go = Now(run, Kind(run, TaskKind.Verification));
        Ok(s.Apply(run, new RecordChecks(go.AttemptId, [new EngineeringEvidence
        {
            EvidenceId = "e1", RunId = run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "candidate", TreeId = "tree-candidate", PlanRevision = run.PlanRevision, Outcome = CheckOutcome.Passed, BaselineId = "pre1", At = T0,
            Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 3, Passed = 3, Failed = 0, Counted = Counting.Report, NamesRef = "names-e1", Outcome = StepOutcome.Passed, Origin = SeenStrictly.Origin() }],
        }]), T0));
        Review(s, run);
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(run).Label);
        return (s, run);
    }

    /// <summary>What a go at preparing came to, as it is sent to be kept: the result combined with a branch at <paramref name="tip"/>, checked and passing.</summary>
    internal static EngineeringLanding Made(string id, string tip, string? branch = "main") => new()
    {
        Id = id, Tip = tip, Branch = branch, Result = "candidate", ResultTree = "tree-candidate", Commit = "landed-" + id, Tree = "tree-landed-" + id, Outcome = LandingOutcome.Passed,
        Note = "The result combined with your branch passes the run's checks.", At = T0, Reviewed = false, Reviews = ReviewFact.Pending, Checks = CheckFact.Passed,
    };

    internal static EngineeringEvidence Checked(string id) => new()
    {
        EvidenceId = "e-" + id, RunId = "run1", Purpose = CheckPurpose.Landing, ProfileId = "checks", ProfileVersion = 1, CandidateCommit = "landed-" + id, TreeId = "tree-landed-" + id, PlanRevision = 1, Outcome = CheckOutcome.Passed, At = T0,
        Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 3, Passed = 3, Failed = 0, Counted = Counting.Report, NamesRef = "names-" + id, Outcome = StepOutcome.Passed, Origin = SeenStrictly.Origin() }],
    };

    /// <summary>Everything a run is shown as: the window's page, the lead's panel, what the lead's own tool answers, and the record as data and as text.</summary>
    private sealed record Shown(JsonObject Page, JsonObject Panel, JsonNode View, JsonObject Record, string Text)
    {
        public string[] All => [Page.ToJsonString(), Panel.ToJsonString(), View.ToJsonString(), Record.ToJsonString(), Text];
        public string? Withheld => Page["take"]?["withheld"]?.GetValue<string>();
    }

    private static int calls;

    /// <summary>The run as the app shows it now, each surface made the way the app makes it; the lead's view by a call of its tool.</summary>
    private static async Task<Shown> ShownAsync(EngineeringRuns runs, string dataFolder)
    {
        var run = runs.Of("run1")!.Run;
        var mcp = new PanelMcp(new PanelStore(Path.Combine(dataFolder, "panels-" + Guid.NewGuid().ToString("N")[..8] + ".json")), engineering: runs);
        var message = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref calls), ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "engineering_status", ["arguments"] = new JsonObject() },
        };
        var reply = (await mcp.HandleAsync("lead", JsonDocument.Parse(message.ToJsonString()).RootElement, default))!;
        var text = reply["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.False(reply["result"]!["isError"]!.GetValue<bool>(), text);
        var record = runs.RecordOf(run, T0);
        return new Shown(runs.PageOf(run), runs.PanelOf(run), JsonNode.Parse(text)!, record, EngineeringRecord.Text(record));
    }

    private static void Offers(Shown shown, string command) => Assert.All(shown.All, t => Assert.Contains(command, t));
    private static void DoesntOffer(Shown shown, string command) => Assert.All(shown.All, t => Assert.DoesNotContain(command, t));

    private static TaskCompletionSource Barrier() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // ---------------------------------------------------------------- real Git, real checks: moved, refused, reloaded, tried again

    private static (string, string)[] Project =>
    [
        ("tests/A.t", "ok\n"), ("tests/B.t", "ok\n"), ("lib.py", "x = 1\n"), .. Fixture.Suite,
        .. Fixture.Reads,
    ];

    /// <summary>A run that went as a run goes, with the real checks, and is over and verified, kept on disk. Its result, a commit off the branch.</summary>
    private static async Task<string> OverAsync(Fixture f)
    {
        f.Start(Project);
        File.WriteAllText(f.Data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        var step = Fixture.Step("reads");
        (step.CountPattern, step.NamePattern) = (null, @"^ran (\S+)");
        var profile = Fixture.Profile(step);
        var candidate = f.Branch("work", ("tests/C.t", "ok\n"), ("lib.py", "x = 2\n"));
        var (s, run) = (Scheduler(), f.Run);
        (run.LeadSessionId, run.Goal, run.PlanRevision, run.Checks, run.Limits, run.Roles) = ("lead", "Add C.", 0, [profile], new EngineeringLimits { FixRounds = 0 }, [Writer, Reviewer]);
        Ok(s.Apply(run, new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Add C", AllowedRoleIds = ["writer"], Acceptance = ["C runs"] }] }), T0));
        var verifier = new Verifier(f.Runner);
        var before = await verifier.BaselineAsync(run, profile, [], null, default);
        Ok(s.Apply(run, new RecordPreflight(new EngineeringPreflight { Id = "pre1", PlanRevision = 1, At = T0, Checks = [before] }), T0));
        HandIn(s, run, run.Tasks.Single(t => t.Key == "a"), candidate);
        Ok(s.Apply(run, new Capture(Now(run, Kind(run, TaskKind.Integration)).AttemptId, candidate, OutputTree: f.Repo.Git("rev-parse", candidate + "^{tree}").Trim()), T0));
        EngineeringEvidence e;
        // As the run asks for them: whoever asks for the checks says what the go is for, and the result carries it.
        using (CheckRunner.Begin(CheckPurpose.Candidate)) e = await verifier.CandidateAsync(run, profile, candidate, before, null, [], default);
        e.BaselineId = "pre1";
        Assert.True(e.Outcome == CheckOutcome.Passed, e.Note);
        Ok(s.Apply(run, new RecordChecks(Now(run, Kind(run, TaskKind.Verification)).AttemptId, [e]), T0));
        Review(s, run);
        // Checked and reviewed clean, and not verified: its checks are a script, and nothing watched which code its tests loaded.
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.Clean, OriginGrade.Noticed), (ResultDecision.Of(run).Label, ResultDecision.Of(run).Reviews, ResultDecision.Of(run).Origin));
        f.Store.Save(run);
        return candidate;
    }

    /// <summary>
    /// A landing was prepared and kept; the branch moves; the next go at it can't be saved (or, beside it, can);
    /// LlamaTree starts again; the person tries once more. The command of the first go is on no surface as the one
    /// to take from the moment the second go is asked for.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_go_that_cant_be_saved_never_leaves_the_command_before_it_as_the_one_to_take(bool saved)
    {
        using var f = new Fixture();
        await OverAsync(f);
        var refuse = false;
        var (entered, release) = (Barrier(), Barrier());
        async Task HoldAsync()
        {
            entered.TrySetResult();
            await release.Task;
        }
        async Task SaveAsync(EngineeringRun r)
        {
            if (!refuse) { await f.Store.SaveAsync(r); return; }
            await HoldAsync();   // the save is under way, and will not work
            throw new IOException("There is not enough space on the disk.");
        }
        var runs = new EngineeringRuns(f.Data.Path, save: SaveAsync);
        Assert.Empty(await runs.OpenAsync());

        // The branch has moved since the run began. What would land is prepared, and kept: its command is the one to take.
        f.Repo.Commit(("tests/D.t", "ok\n"));
        await runs.Land("run1", f.Repo.Root, f.Runner);
        var first = Assert.Single(runs.Of("run1")!.Run.Landings);
        Assert.True(first.Outcome == LandingOutcome.Passed, first.Note);
        var old = EngineeringBoard.Take(first.Commit!);
        Offers(await ShownAsync(runs, f.Data.Path), old);

        // The branch moves again, and the person asks again. Held at a barrier while it is under way (the working one
        // while it is being prepared, the other while its first save is being refused): the earlier command is gone already.
        f.Repo.Commit(("tests/E.t", "ok\n"));
        refuse = !saved;
        var going = runs.Land("run1", f.Repo.Root, f.Runner, async (r, candidate, id, ct) =>
        {
            await HoldAsync();
            return await EngineeringLandings.PrepareAsync(r, candidate, f.Repo.Root, f.Runner, id, DateTime.UtcNow, ct);
        });
        await entered.Task;
        var during = await ShownAsync(runs, f.Data.Path);
        DoesntOffer(during, old);
        Assert.NotNull(during.Withheld);
        Assert.Null(during.Page["take"]!["command"]);
        release.SetResult();
        await going;

        var after = await ShownAsync(runs, f.Data.Path);
        DoesntOffer(after, old);
        if (!saved)
        {
            // Nothing of the new go could be kept, and the person is told so where they were looking, with what to do.
            Assert.Single(runs.Of("run1")!.Run.Landings);
            Assert.Contains("not enough space on the disk", after.Withheld);
            Assert.Null(after.Page["take"]!["command"]);
            Assert.Contains("not enough space on the disk", after.Panel.ToJsonString());
            Assert.Contains("not enough space on the disk", after.View["landingWithheld"]!.GetValue<string>());
            Assert.Null(after.Record["result"]!["take"]);
            Assert.Contains("not enough space on the disk", after.Record["result"]!["takeWithheld"]!.GetValue<string>());
            Assert.Contains("not enough space on the disk", after.Text);

            // LlamaTree starts again, the disk well by now. All that is kept is the first go, made against a branch that
            // has moved since: it is not the command to take, before the branch is looked at again or after.
            refuse = false;
            runs = new EngineeringRuns(f.Data.Path, save: SaveAsync);
            Assert.Empty(await runs.OpenAsync());
            DoesntOffer(await ShownAsync(runs, f.Data.Path), old);
            await runs.RevalidateAsync("run1", f.Repo.Root);
            DoesntOffer(await ShownAsync(runs, f.Data.Path), old);

            // Tried again, it is prepared and kept.
            await runs.Land("run1", f.Repo.Root, f.Runner);
        }

        var last = runs.Of("run1")!.Run.Landings[^1];
        Assert.True(last.Outcome == LandingOutcome.Passed, last.Note);
        Assert.Equal((EngineeringLanding.Done, f.Head(), 2), (last.State, last.Tip, runs.Of("run1")!.Run.Landings.Count));
        Assert.NotEqual(first.Commit, last.Commit);
        var now = await ShownAsync(runs, f.Data.Path);
        Offers(now, EngineeringBoard.Take(last.Commit!));
        DoesntOffer(now, old);
        Assert.Null(now.Withheld);
        // What must be true once it is taken is still said with it: the commit, and the files that were checked.
        Assert.Contains("git rev-parse HEAD", now.Page["take"]!["landing"]!["confirm"]!.GetValue<string>());
        Assert.Equal(last.Tree, now.Page["take"]!["landing"]!["tree"]!.GetValue<string>());
        // The first go is still there to be read, as what it was: an earlier one, with no command.
        var earlier = Assert.Single(now.Page["take"]!["earlier"]!.AsArray())!;
        Assert.Equal((first.Commit, false, true), (earlier["commit"]!.GetValue<string>(), earlier["current"]!.GetValue<bool>(), earlier["historical"]!.GetValue<bool>()));
        Assert.Null(earlier["command"]);
        Assert.Contains(first.Commit!, now.Text);
        Assert.Contains(now.Record["landings"]!.AsArray(), l => l!["commit"]?.GetValue<string>() == first.Commit && l["take"] == null && !l["current"]!.GetValue<bool>());

        if (saved)
        {
            // Started again: the command kept is offered once the branch is seen to be where it was checked, not before,
            // and not once the branch has moved on from there.
            runs = new EngineeringRuns(f.Data.Path, save: SaveAsync);
            Assert.Empty(await runs.OpenAsync());
            DoesntOffer(await ShownAsync(runs, f.Data.Path), EngineeringBoard.Take(last.Commit!));
            await runs.RevalidateAsync("run1", f.Repo.Root);
            Offers(await ShownAsync(runs, f.Data.Path), EngineeringBoard.Take(last.Commit!));
            f.Repo.Commit(("tests/F.t", "ok\n"));
            await runs.RevalidateAsync("run1", f.Repo.Root);
            var moved = await ShownAsync(runs, f.Data.Path);
            DoesntOffer(moved, EngineeringBoard.Take(last.Commit!));
            DoesntOffer(moved, old);
        }
    }

    // ---------------------------------------------------------------- one command or none, and only for a branch seen after the last save

    /// <summary>Every command to take something with that <paramref name="text"/> holds, each once.</summary>
    private static string[] Commands(string text) => [.. System.Text.RegularExpressions.Regex.Matches(text, "git merge --ff-only [0-9a-f]{40}").Select(m => m.Value).Distinct()];

    private static void NoCommand(Shown shown, string after)
    {
        var where = new[] { "the page", "the Run panel", "the lead's tool", "the record", "the record's text" };
        var found = shown.All.Select((t, i) => (Where: where[i], Commands: Commands(t))).Where(s => s.Commands.Length > 0).ToList();
        Assert.True(found.Count == 0, $"{after}, a command is still given to take something with: " + string.Join("; ", found.Select(s => $"{s.Where} has {string.Join(" and ", s.Commands)}")));
        // And each says that nothing is offered, and why, in the same words.
        var why = shown.Page["take"]!["withheld"]?.GetValue<string>();
        Assert.False(string.IsNullOrWhiteSpace(why), after + ", the page gives no command and no reason.");
        Assert.Equal((why, why), (shown.View["landingWithheld"]?.GetValue<string>(), shown.Record["result"]!["takeWithheld"]?.GetValue<string>()));
        Assert.Contains("Nothing is offered to take now", shown.Panel.ToJsonString());
        Assert.Null(shown.Page["take"]!["command"]);
    }

    private static void OneCommand(Shown shown, string command, string after)
    {
        var where = new[] { "the page", "the Run panel", "the lead's tool", "the record", "the record's text" };
        var seen = shown.All.Select((t, i) => where[i] + ": " + (Commands(t) is { Length: > 0 } c ? string.Join(" and ", c) : "none")).ToList();
        Assert.True(shown.All.All(t => Commands(t) is [var only] && only == command), $"{after}, each place should give exactly {command}, and nothing else to take with. " + string.Join("; ", seen));
        Assert.Null(shown.Withheld);
    }

    /// <summary>
    /// The branch moves while what a go at landing came to is being saved: the last look at the branch was before
    /// the save, so the command would be for a branch that is no longer there. Beside it, the same with a branch that
    /// stays: one command, the same in every place.
    /// </summary>
    [Theory]
    [InlineData("moves")]
    [InlineData("stays")]
    [InlineData("stays where the run began")]
    public async Task A_command_is_given_only_for_a_branch_seen_where_it_was_checked_after_the_last_save(string branch)
    {
        using var f = new Fixture();
        var candidate = await OverAsync(f);
        var hold = false;
        var (entered, release) = (Barrier(), Barrier());
        var runs = new EngineeringRuns(f.Data.Path, save: async r =>
        {
            // The last save of a go: the one that keeps what it came to.
            if (hold && r.Landings.LastOrDefault() is { State: EngineeringLanding.Done })
            {
                entered.TrySetResult();
                await release.Task;
            }
            await f.Store.SaveAsync(r);
        });
        Assert.Empty(await runs.OpenAsync());
        // Before any go at landing: the result's own command, and no other.
        OneCommand(await ShownAsync(runs, f.Data.Path), EngineeringBoard.Take(candidate), "Before the result was ever checked against the branch");

        if (branch != "stays where the run began") f.Repo.Commit(("tests/D.t", "ok\n"));   // moved since the run began: what would land is a combination
        hold = true;
        var going = runs.Land("run1", f.Repo.Root, f.Runner);
        await entered.Task.WaitAsync(TimeSpan.FromMinutes(2));
        if (branch == "moves") f.Repo.Commit(("tests/E.t", "ok\n"));
        hold = false;
        release.SetResult();
        await going;

        var last = runs.Of("run1")!.Run.Landings[^1];
        Assert.True(last is { State: EngineeringLanding.Done, Takeable: true }, last.Note);
        // The window and the Run panel first, as the go itself left them: nobody has asked for the branch to be looked at since.
        var (page, panel) = (runs.PageOf(runs.Of("run1")!.Run), runs.PanelOf(runs.Of("run1")!.Run).ToJsonString());
        Assert.Equal(branch == "moves" ? null : EngineeringBoard.Take(last.Commit!), page["take"]!["command"]?.GetValue<string>());
        Assert.Equal(branch == "moves" ? [] : new[] { EngineeringBoard.Take(last.Commit!) }, Commands(page.ToJsonString()));
        Assert.Equal(branch == "moves" ? [] : new[] { EngineeringBoard.Take(last.Commit!) }, Commands(panel));
        var shown = await ShownAsync(runs, f.Data.Path);
        if (branch == "moves")
        {
            NoCommand(shown, "The branch moved while what the check against it came to was being saved");
            Assert.Contains("moved", shown.Withheld);
            return;
        }
        // One command: what was checked for the branch as it is (the result itself where the branch never moved), and not the result's own beside it.
        Assert.Equal(branch == "stays" ? LandingOutcome.Passed : LandingOutcome.AsItIs, last.Outcome);
        OneCommand(shown, EngineeringBoard.Take(last.Commit!), "With the branch where it was checked");
        Assert.Equal(EngineeringBoard.Take(last.Commit!), shown.Page["take"]!["command"]!.GetValue<string>());
    }

    /// <summary>
    /// Once the result was checked against the branch, what that came to decides what there is to take: the result's
    /// own command is the very thing just ruled out when the branch already holds the result, when the two change
    /// the same lines, when the branch has moved on from where a command was checked for it, and when the branch
    /// couldn't be read. And the lead's status and the record look at the branch themselves, not at what was last seen.
    /// </summary>
    [Theory]
    [InlineData("already there")]
    [InlineData("conflict")]
    [InlineData("moved, and the lead asks")]
    [InlineData("moved, and the record is written")]
    [InlineData("can't be read")]
    public async Task After_a_check_against_the_branch_the_results_own_command_is_not_left_standing_and_each_place_looks_at_the_branch_itself(string what)
    {
        using var f = new Fixture();
        var candidate = await OverAsync(f);
        var runs = new EngineeringRuns(f.Data.Path, save: f.Store.SaveAsync);
        Assert.Empty(await runs.OpenAsync());
        if (what == "already there") f.Repo.Git("merge", "-q", "--ff-only", candidate);
        if (what == "conflict") f.Repo.Commit(("lib.py", "x = 3\n"));
        await runs.Land("run1", f.Repo.Root, f.Runner);
        var last = runs.Of("run1")!.Run.Landings[^1];

        if (what is "already there" or "conflict")
        {
            Assert.Equal(what == "conflict" ? LandingOutcome.Conflict : LandingOutcome.Taken, last.Outcome);
            NoCommand(await ShownAsync(runs, f.Data.Path), $"The check against the branch came to \"{last.Outcome}\"");
            return;
        }
        Assert.Equal(LandingOutcome.AsItIs, last.Outcome);
        var command = EngineeringBoard.Take(last.Commit!);
        OneCommand(await ShownAsync(runs, f.Data.Path), command, "With the branch where it was checked");

        if (what == "can't be read")
        {
            // The branch can't be looked at (its folder is gone): what was seen before is not left as the offer.
            await runs.RevalidateAsync("run1", Path.Combine(f.Data.Path, "no-such-folder"));
            NoCommand(await ShownAsync(runs, f.Data.Path), "The branch couldn't be read");
            // Seen again where it was checked, the command is back.
            await runs.RevalidateAsync("run1", f.Repo.Root);
            OneCommand(await ShownAsync(runs, f.Data.Path), command, "With the branch read again, where it was checked");
            return;
        }

        // The branch moves, and nobody opens the window. Whoever asks next is told nothing of the old command.
        f.Repo.Commit(("tests/D.t", "ok\n"));
        if (what == "moved, and the lead asks")
        {
            var mcp = new PanelMcp(new PanelStore(Path.Combine(f.Data.Path, "panels-lead.json")), engineering: runs);
            var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "engineering_status", ["arguments"] = new JsonObject() } };
            var told = (await mcp.HandleAsync("lead", JsonDocument.Parse(message.ToJsonString()).RootElement, default))!["result"]!["content"]![0]!["text"]!.GetValue<string>();
            Assert.True(Commands(told).Length == 0, "The lead asked after the branch had moved, and was still given: " + string.Join(" and ", Commands(told)));
            Assert.Contains("moved", JsonNode.Parse(told)!["landingWithheld"]!.GetValue<string>());
        }
        else
        {
            var record = await runs.RecordAsync("run1", T0);
            Assert.True(Commands(record.ToJsonString()).Length == 0 && Commands(EngineeringRecord.Text(record)).Length == 0,
                "The record was written after the branch had moved, and still gives: " + string.Join(" and ", Commands(record.ToJsonString())));
            Assert.Contains("moved", record["result"]!["takeWithheld"]!.GetValue<string>());
        }
        NoCommand(await ShownAsync(runs, f.Data.Path), "The branch moved after a command was checked for it");
    }

    // ---------------------------------------------------------------- results that come in for a go that isn't the current one

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Of_two_goes_whose_results_come_in_out_of_order_only_the_current_ones_is_kept(bool earlierFirst)
    {
        var (s, run) = Verified();
        await using var c = new EngineeringCoordinator(run, s);
        Ok(await c.SendAsync(new OfferLanding("l1", "candidate", "main", "tip1")));
        // A second go is begun while the first is still out (LlamaTree was started again meanwhile, say): it is the current one.
        Ok(await c.SendAsync(new OfferLanding("l2", "candidate", "main", "tip2")));
        var (first, second) = (Barrier(), Barrier());
        Task<EngineeringResult> Arrives(string id, string tip, TaskCompletionSource when) => Task.Run(async () =>
        {
            await when.Task;
            return await c.SendAsync(new RecordLanding(Made(id, tip), [Checked(id)]));
        });
        var (one, two) = (Arrives("l1", "tip1", first), Arrives("l2", "tip2", second));

        EngineeringResult r1, r2;
        if (earlierFirst)
        {
            first.SetResult();
            r1 = await one;
            // The current go is still out: what the earlier one came to is not put in its place.
            var waiting = EngineeringBoard.Page(c.Run);
            Assert.NotNull(waiting["take"]!["withheld"]);
            Assert.DoesNotContain("landed-l1", waiting.ToJsonString());
            second.SetResult();
            r2 = await two;
        }
        else
        {
            second.SetResult();
            r2 = await two;
            first.SetResult();
            r1 = await one;
        }

        Assert.Equal((false, "late_landing"), (r1.Ok, r1.Code));
        Ok(r2);
        var now = c.Run;
        var record = EngineeringRecord.Build(now, _ => null, T0);
        var surfaces = new[] { EngineeringBoard.Page(now).ToJsonString(), EngineeringBoard.Panel(now).ToJsonString(), EngineeringTools.View(now, "lead").ToJsonString(), record.ToJsonString(), EngineeringRecord.Text(record) };
        Assert.All(surfaces, t => Assert.Contains(EngineeringBoard.Take("landed-l2"), t));
        Assert.All(surfaces, t => Assert.DoesNotContain("landed-l1", t));
        Assert.Equal("l2", EngineeringBoard.Page(now)["take"]!["landing"]!["id"]!.GetValue<string>());
        // Nothing of the late result is kept, its checks' evidence included; the go it was for stays, as one that came to nothing.
        Assert.Equal(["landing:l2"], now.Evidence.Where(e => e.AttemptId?.StartsWith("landing:") == true).Select(e => e.AttemptId!));
        var dropped = now.Landings.Single(l => l.Id == "l1");
        Assert.Equal((EngineeringLanding.Failed, null), (dropped.State, dropped.Commit));
        Assert.Equal((EngineeringLanding.Done, "landed-l2"), (now.Landings.Single(l => l.Id == "l2").State, now.Landings.Single(l => l.Id == "l2").Commit));
    }

    [Fact]
    public void What_a_go_came_to_is_kept_only_for_the_go_the_result_the_plan_and_the_checks_it_was_begun_for()
    {
        // Nothing was begun: nothing is kept.
        var (s, run) = Verified();
        Assert.Equal("late_landing", s.Apply(run.Copy(), new RecordLanding(Made("l1", "tip1"), []), T0).Code);
        // A go is begun for the run's result as it is, and for no other commit.
        Assert.Equal("stale_landing", s.Apply(run.Copy(), new OfferLanding("l1", "another", "main", "tip1"), T0).Code);
        Ok(s.Apply(run, new OfferLanding("l1", "candidate", "main", "tip1"), T0));
        var begun = Assert.Single(run.Landings);
        Assert.Equal((EngineeringLanding.Pending, "candidate", run.PlanRevision, "main", "tip1"), (begun.State, begun.Result, begun.PlanRevision, begun.Branch, begun.Tip));
        Assert.Equal(["checks@1"], begun.Profiles);
        // While it is out, nothing is offered: not the result's own command either.
        var page = EngineeringBoard.Page(run);
        Assert.Null(page["take"]!["command"]);
        Assert.NotNull(page["take"]!["withheld"]);

        // Prepared for another result than the go was begun for.
        var other = Made("l1", "tip1");
        other.Result = "another";
        Assert.Equal("stale_landing", s.Apply(run.Copy(), new RecordLanding(other, []), T0).Code);
        // The plan changed, or the checks did, while it was out.
        var replanned = run.Copy();
        replanned.PlanRevision++;
        Assert.Equal("stale_landing", s.Apply(replanned, new RecordLanding(Made("l1", "tip1"), []), T0).Code);
        var rechecked = run.Copy();
        rechecked.Checks[0].Version++;
        Assert.Equal("stale_landing", s.Apply(rechecked, new RecordLanding(Made("l1", "tip1"), []), T0).Code);
        // Under another go's id.
        Assert.Equal("late_landing", s.Apply(run.Copy(), new RecordLanding(Made("l9", "tip1"), []), T0).Code);

        // That it failed is always kept for the go it was: that only closes it, and offers nothing.
        Ok(s.Apply(replanned, new RecordLanding(new EngineeringLanding { Id = "l1", State = EngineeringLanding.Failed, Note = "The run changed while this was prepared." }, [Checked("l1")]), T0));
        Assert.Equal((EngineeringLanding.Failed, "candidate", "tip1", null), (replanned.Landings[0].State, replanned.Landings[0].Result, replanned.Landings[0].Tip, replanned.Landings[0].Commit));
        Assert.DoesNotContain(replanned.Evidence, e => e.AttemptId == "landing:l1");

        // And as it was begun, it is kept as done, in the place of the go that was out, with its evidence.
        Ok(s.Apply(run, new RecordLanding(Made("l1", "tip1"), [Checked("l1")]), T0));
        var kept = Assert.Single(run.Landings);
        Assert.Equal((EngineeringLanding.Done, "landed-l1", run.PlanRevision), (kept.State, kept.Commit, kept.PlanRevision));
        Assert.Single(run.Evidence, e => e.AttemptId == "landing:l1");
        Assert.Equal(EngineeringBoard.Take("landed-l1"), EngineeringBoard.Page(run)["take"]!["landing"]!["command"]!.GetValue<string>());
        // Sent a second time, it is late: the go is over.
        Assert.Equal("late_landing", s.Apply(run.Copy(), new RecordLanding(Made("l1", "tip1"), []), T0).Code);
    }

    // ---------------------------------------------------------------- what goes wrong while it is prepared

    /// <summary>A verified run kept on disk, in a repository whose branch is at a commit of its own: the result is a name only, and what would land is made up by the test.</summary>
    private sealed class Kept : IDisposable
    {
        public readonly TempRepo Repo = new();
        public readonly TempFolder Data = new();
        public readonly EngineeringStore Store;
        public volatile bool Refuse;
        public int Refused;

        public Kept()
        {
            Repo.Commit(("a.txt", "1\n"));
            File.WriteAllText(Data.File(EngineeringFeature.FileName), """{ "preview": true }""");
            Store = new EngineeringStore(Data.Path);
            var (_, run) = Verified();
            run.RepoIdentity = Repo.Root;
            Store.Save(run);
        }

        public string Head => Repo.Git("rev-parse", "HEAD").Trim();
        public string Branch => Repo.Git("symbolic-ref", "--short", "HEAD").Trim();

        public Task SaveAsync(EngineeringRun run)
        {
            if (!Refuse) return Store.SaveAsync(run);
            Interlocked.Increment(ref Refused);
            return Task.FromException(new IOException("The disk is full."));
        }

        public async Task<EngineeringRuns> OpenAsync()
        {
            var runs = new EngineeringRuns(Data.Path, save: SaveAsync);
            Assert.Empty(await runs.OpenAsync());
            return runs;
        }

        /// <summary>What would land, made up: the result combined with the branch as it is now, passing.</summary>
        public LandingWork Passing => (_, _, id, _) => Task.FromResult((Made(id, Head, Branch), new List<EngineeringEvidence> { Checked(id) }));

        public void Dispose()
        {
            Repo.Dispose();
            Data.Dispose();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_go_that_goes_wrong_is_said_to_have_and_the_command_before_it_isnt_offered_whether_or_not_that_can_be_kept(bool saved)
    {
        using var k = new Kept();
        var runs = await k.OpenAsync();
        await runs.Land("run1", k.Repo.Root, new CheckRunner(k.Store), k.Passing);
        var old = EngineeringBoard.Take(runs.Of("run1")!.Run.Landings.Single().Commit!);
        Offers(await ShownAsync(runs, k.Data.Path), old);

        // The next go fails outright; its failure is to be kept, and can be or can't.
        var begun = Barrier();
        var going = runs.Land("run1", k.Repo.Root, new CheckRunner(k.Store), async (_, _, _, _) =>
        {
            k.Refuse = !saved;   // the go was noted as begun; from here on nothing can be saved
            await begun.Task;
            throw new InvalidOperationException("Git answered nothing.");
        });
        begun.SetResult();
        await going;

        var after = await ShownAsync(runs, k.Data.Path);
        DoesntOffer(after, old);
        Assert.Null(after.Page["take"]!["command"]);
        Assert.Contains("Git answered nothing.", string.Join(" ", after.All));
        var landings = runs.Of("run1")!.Run.Landings;
        Assert.Equal(2, landings.Count);
        if (saved)
        {
            Assert.Equal(EngineeringLanding.Failed, landings[^1].State);
            Assert.Contains("Git answered nothing.", landings[^1].Note);
            Assert.Equal(EngineeringLanding.Failed, after.Page["take"]!["landing"]!["state"]!.GetValue<string>());
        }
        else
        {
            // Kept as begun and no further: said to have failed all the same, with why it couldn't be kept.
            Assert.Equal(EngineeringLanding.Pending, landings[^1].State);
            Assert.True(k.Refused > 0);
            Assert.Contains("The disk is full.", after.Withheld);
            Assert.Contains("The disk is full.", after.View["landingWithheld"]!.GetValue<string>());
        }
        Assert.False(runs.Landing("run1"));   // and it can be asked for again

        // Asked for again with the disk well, it is prepared, kept and offered: the trouble is no longer said.
        k.Refuse = false;
        await runs.Land("run1", k.Repo.Root, new CheckRunner(k.Store), k.Passing);
        var now = await ShownAsync(runs, k.Data.Path);
        var last = runs.Of("run1")!.Run.Landings[^1];
        Assert.Equal(EngineeringLanding.Done, last.State);
        Offers(now, EngineeringBoard.Take(last.Commit!));
        DoesntOffer(now, old);
        Assert.Null(now.Withheld);
        Assert.DoesNotContain(runs.Of("run1")!.Run.Landings, l => l.State == EngineeringLanding.Pending);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_was_prepared_is_offered_only_if_the_branch_is_still_where_it_was_prepared_for(bool moves)
    {
        using var k = new Kept();
        var runs = await k.OpenAsync();
        var made = "";
        await runs.Land("run1", k.Repo.Root, new CheckRunner(k.Store), async (run, candidate, id, ct) =>
        {
            var prepared = await k.Passing(run, candidate, id, ct);
            made = prepared.Landing.Commit!;
            // Prepared and checked for the branch as it was; the person commits before it is shown.
            if (moves) k.Repo.Commit(("b.txt", "2\n"));
            return prepared;
        });
        var shown = await ShownAsync(runs, k.Data.Path);
        var kept = Assert.Single(runs.Of("run1")!.Run.Landings);
        if (!moves)
        {
            Assert.Equal((EngineeringLanding.Done, made), (kept.State, kept.Commit));
            Offers(shown, EngineeringBoard.Take(made));
            return;
        }
        Assert.Equal((EngineeringLanding.Failed, null), (kept.State, kept.Commit));
        Assert.Contains("moved", kept.Note);
        DoesntOffer(shown, EngineeringBoard.Take(made));
        Assert.NotNull(shown.Withheld);
        Assert.DoesNotContain(runs.Of("run1")!.Run.Evidence, e => e.AttemptId?.StartsWith("landing:") == true);
    }

    [Fact]
    public async Task A_go_is_noted_as_begun_before_any_of_its_work_and_there_is_one_at_a_time()
    {
        using var k = new Kept();
        var runs = await k.OpenAsync();
        var (entered, release) = (Barrier(), Barrier());
        var going = runs.Land("run1", k.Repo.Root, new CheckRunner(k.Store), async (run, candidate, id, ct) =>
        {
            entered.SetResult();
            await release.Task;
            return await k.Passing(run, candidate, id, ct);
        });
        await entered.Task;
        // Noted as begun, on disk, before any of its work: for this result, under this plan, with the branch as it was seen.
        var begun = Assert.Single(k.Store.Load().Runs.Single().Landings);
        Assert.Equal((EngineeringLanding.Pending, "candidate", k.Head, k.Branch), (begun.State, begun.Result, begun.Tip, begun.Branch));
        Assert.True(runs.Landing("run1"));
        Assert.Contains("already being prepared", Assert.Throws<ArgumentException>(() => { _ = runs.Land("run1", k.Repo.Root, new CheckRunner(k.Store), k.Passing); }).Message);
        release.SetResult();
        await going;
        Assert.Equal(begun.Id, Assert.Single(runs.Of("run1")!.Run.Landings).Id);
    }
}
