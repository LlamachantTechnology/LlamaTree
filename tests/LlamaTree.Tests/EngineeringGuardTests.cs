using System.Text.Json;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;
using Bench = LlamaTree.Tests.EngineeringReliabilityTests.Bench;

namespace LlamaTree.Tests;

/// <summary>
/// Who fills a role, by what the role needs: the rule that picks among the run's own AIs (tried by itself over every
/// case), what each AI can and can't be held to, and whole runs with real Git, the tools and played sessions: a
/// reviewer held to reading by its own AI; by another of the run's when its own can't be or isn't there, with the
/// fallback kept and shown; and by none, where the missing guard is said everywhere, the review isn't counted as
/// clean, and the result isn't called verified. Beside each, the run where the guard is had.
/// </summary>
public class EngineeringGuardTests
{
    // ---------------------------------------------------------------- what each AI can be held to

    [Theory]
    // Claude: its file tools off, for its interactive interface, unless the command picks its tools itself.
    [InlineData("claude", "--disallowedTools Edit,Write,NotebookEdit", null)]
    [InlineData("claude --model opus", "--disallowedTools Edit,Write,NotebookEdit", null)]
    [InlineData("claude --disallowedTools Bash", null, "picks Claude's tools itself")]
    [InlineData("claude --tools Read", null, "picks Claude's tools itself")]
    [InlineData("claude -p", null, "isn't Claude's interactive interface")]
    // Codex: its read-only sandbox, unless the command is a subcommand or sets the sandbox, approvals or profile itself.
    [InlineData("codex", "--sandbox read-only", null)]
    [InlineData("codex --model gpt-5", "--sandbox read-only", null)]
    [InlineData("codex --sandbox workspace-write", null, "sets Codex's sandbox, approvals or profile itself")]
    [InlineData("codex -p work", null, "sets Codex's sandbox, approvals or profile itself")]
    [InlineData("codex --dangerously-bypass-approvals-and-sandbox", null, "sets Codex's sandbox, approvals or profile itself")]
    [InlineData("codex exec", null, "runs a Codex subcommand")]
    // The others: no way LlamaTree has seen work.
    [InlineData("grok", null, "no way of starting Grok")]
    [InlineData("opencode", null, "no way of starting OpenCode")]
    [InlineData("some-other-tool", null, "no way of starting")]
    public void Each_AI_says_what_a_reviewer_of_it_can_be_held_to_and_why_not_when_it_cant(string command, string? adds, string? whyNot)
    {
        var agent = LlamaTree.Sessions.Agents.For(command);
        if (agent == null) { Assert.Equal("some-other-tool", command); return; }   // not a command of any agent here: nothing to hold
        Assert.Equal(adds == null ? null : command + " " + adds, agent.ReadOnlyCommand(command));
        if (whyNot == null) Assert.Null(agent.ReadOnlyWhyNot(command));
        else Assert.Contains(whyNot, agent.ReadOnlyWhyNot(command));
        // Whichever it is, the command itself is never changed by being asked: what a session is started with for ordinary work is as it was.
        Assert.Equal(agent, LlamaTree.Sessions.Agents.For(command));
    }

    [Theory]
    [InlineData("claude", null)]
    [InlineData("claude --permission-mode acceptEdits", null)]
    [InlineData("claude --permission-mode plan", "plan mode")]
    [InlineData("claude --permission-mode=plan", "plan mode")]
    [InlineData("codex", null)]
    [InlineData("codex --sandbox workspace-write", null)]
    [InlineData("codex --sandbox read-only", "read-only sandbox")]
    [InlineData("codex -s read-only", "read-only sandbox")]
    [InlineData("codex --sandbox=read-only", "read-only sandbox")]
    [InlineData("grok", null)]
    [InlineData("opencode", null)]
    public void A_command_that_itself_keeps_its_session_from_changing_files_isnt_one_for_someone_who_writes(string command, string? why)
    {
        var said = LlamaTree.Sessions.Agents.For(command)!.CannotEditWhy(command);
        if (why == null) Assert.Null(said);
        else Assert.Contains(why, said);
    }

    // ---------------------------------------------------------------- the rule that picks

    private static EngineeringRun Run(string writer, string reviewer, string? second = null)
    {
        var run = new EngineeringRun
        {
            RunId = "run", LeadSessionId = "lead", BaseCommit = "base",
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Command = writer, Writes = true }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = reviewer, Reviews = true }],
        };
        if (second != null) run.Roles.Add(new EngineeringRole { Id = "reviewer2", Title = "Second reviewer", Command = second, Reviews = true });
        return run;
    }

    private static ProviderPick? Pick(EngineeringRun run, string role, bool reads, params string[] gone) =>
        ProviderChoice.Pick(run, run.Role(role)!, reads, c => !gone.Any(g => c.StartsWith(g, StringComparison.Ordinal)));

    [Fact]
    public void A_reviewer_is_its_roles_own_AI_when_that_can_be_held_to_reading_with_what_was_asked_and_given_kept()
    {
        var claude = Pick(Run("codex", "claude"), "reviewer", reads: true)!;
        Assert.Equal("claude --disallowedTools Edit,Write,NotebookEdit", claude.Launch);
        Assert.Equal((RoleNeed.ReadOnly, "Claude", "claude", "--disallowedTools Edit,Write,NotebookEdit", false), (claude.Record.Required, claude.Record.Provider, claude.Record.Command, claude.Record.Asked, claude.Record.Missing));
        Assert.Equal(LlamaTree.Sessions.Agents.For("claude")!.ReadOnlyWords, claude.Record.Given);
        Assert.Null(claude.Record.FallbackTo ?? claude.Record.FallbackText);
        // As picked, nothing has been seen of a session yet, so the guard isn't counted on the pick's word (it read "nothing
        // missing" here before the third review, when a launch nobody had seen still counted). In a run it is kept as
        // not seen yet from before the session starts, in those words, and counted once the launch is seen.
        Assert.True(claude.Record is { NeverSeen: true, Unguarded: true, Confirmed: null });
        var before = ProviderChoice.BeforeLaunch(Pick(Run("codex", "claude"), "reviewer", reads: true)!.Record);
        Assert.Equal((true, false, false, LaunchRecord.NotSeenYet("Claude", "--disallowedTools Edit,Write,NotebookEdit")), (before.Missing, before.Confirmed, before.NeverSeen, before.MissingWhy));

        var codex = Pick(Run("claude", "codex --model gpt-5"), "reviewer", reads: true)!;
        Assert.Equal(("codex --model gpt-5 --sandbox read-only", "--sandbox read-only", false), (codex.Launch, codex.Record.Asked, codex.Record.Missing));
        Assert.Equal(LlamaTree.Sessions.Agents.For("codex")!.ReadOnlyWords, codex.Record.Given);
    }

    [Fact]
    public void A_reviewer_whose_own_AI_cant_be_held_to_reading_or_isnt_there_is_another_of_the_runs_that_can_and_the_fallback_is_kept()
    {
        // Its own can't (the command picks its own tools); the writer's AI can.
        var cant = Pick(Run("codex", "claude --disallowedTools Bash"), "reviewer", reads: true)!;
        Assert.Equal("codex --sandbox read-only", cant.Launch);
        Assert.Equal(("Codex", "codex", "--sandbox read-only", false, "Claude", "Codex"), (cant.Record.Provider, cant.Record.Command, cant.Record.Asked, cant.Record.Missing, cant.Record.FallbackFrom, cant.Record.FallbackTo));
        Assert.Contains("picks Claude's tools itself", cant.Record.FallbackWhy);
        Assert.Equal($"Codex was started in place of Claude: {cant.Record.FallbackWhy}", cant.Record.FallbackText);
        Assert.NotNull(cant.Record.Given);

        // Its own could, and isn't there to be started.
        var gone = Pick(Run("codex", "claude"), "reviewer", reads: true, "claude")!;
        Assert.Equal(("codex --sandbox read-only", "Claude", "Codex", "it can't be started here now."), (gone.Launch, gone.Record.FallbackFrom, gone.Record.FallbackTo, gone.Record.FallbackWhy));

        // Another reviewer's AI is asked before a writer's; and one that can't is passed over for one that can.
        var second = Pick(Run("codex", "grok", second: "claude"), "reviewer", reads: true)!;
        Assert.Equal(("claude --disallowedTools Edit,Write,NotebookEdit", "Grok", "Claude"), (second.Launch, second.Record.FallbackFrom, second.Record.FallbackTo));
        var passed = Pick(Run("codex", "grok", second: "opencode"), "reviewer", reads: true)!;
        Assert.Equal(("codex --sandbox read-only", "Codex"), (passed.Launch, passed.Record.FallbackTo));
        // Only the run's own AIs: Claude is installed in none of these, and is never brought in.
        Assert.DoesNotContain("claude", passed.Launch);
    }

    [Fact]
    public void When_none_of_the_runs_AIs_can_be_held_to_reading_the_roles_own_is_started_and_the_guard_is_kept_as_missing()
    {
        var none = Pick(Run("opencode", "grok"), "reviewer", reads: true)!;
        Assert.Equal("grok", none.Launch);
        Assert.Equal((RoleNeed.ReadOnly, "Grok", true), (none.Record.Required, none.Record.Provider, none.Record.Missing));
        Assert.Null(none.Record.Asked ?? none.Record.Given ?? none.Record.FallbackTo);
        Assert.Contains("Grok (`grok`): LlamaTree has seen no way of starting Grok so that it can't change files.", none.Record.MissingWhy);
        Assert.Contains("OpenCode (`opencode`): LlamaTree has seen no way of starting OpenCode so that it can't change files.", none.Record.MissingWhy);
        Assert.StartsWith("The guard its role requires is missing:", none.Record.MissingText);
        Assert.Contains("nothing in how it was started keeps it from doing so", none.Record.MissingText);

        // The one AI of a run, with a command that sets its own sandbox: missing, and said to be the only one.
        var alone = Pick(Run("codex --sandbox workspace-write", "codex --sandbox workspace-write"), "reviewer", reads: true)!;
        Assert.Equal(("codex --sandbox workspace-write", true), (alone.Launch, alone.Record.Missing));
        Assert.EndsWith("No other AI was chosen for this run.", alone.Record.MissingWhy);

        // Its own isn't there, and the one that is can't be held either: that one is started, the guard missing, the fallback kept.
        var both = Pick(Run("opencode", "claude"), "reviewer", reads: true, "claude")!;
        Assert.Equal(("opencode", true, "Claude", "OpenCode"), (both.Launch, both.Record.Missing, both.Record.FallbackFrom, both.Record.FallbackTo));
        // Nothing of the run's can be started at all: nobody to give it to.
        Assert.Null(Pick(Run("codex", "claude"), "reviewer", reads: true, "claude", "codex"));
    }

    [Fact]
    public void Someone_who_writes_is_its_roles_own_AI_as_ever_and_another_only_when_its_command_cant_change_files_or_it_isnt_there()
    {
        // Every AI there is, as a writer with its plain command: itself, the command untouched, nothing asked, nothing missing.
        foreach (var command in LlamaTree.Sessions.Agents.All.Select(a => a.Programs[0]).Append("claude --model opus").Append("codex --sandbox workspace-write").Append("codex --dangerously-bypass-approvals-and-sandbox"))
        {
            var own = Pick(Run(command, "claude"), "writer", reads: false)!;
            Assert.Equal((command, RoleNeed.Edit, false), (own.Launch, own.Record.Required, own.Record.Missing));
            Assert.Null(own.Record.Asked ?? own.Record.Given ?? own.Record.FallbackTo);
        }
        // A command that can't change files isn't a writer's: the run's other AI is, and it is kept.
        var sandboxed = Pick(Run("codex --sandbox read-only", "claude"), "writer", reads: false)!;
        Assert.Equal(("claude", "Codex", "Claude"), (sandboxed.Launch, sandboxed.Record.FallbackFrom, sandboxed.Record.FallbackTo));
        Assert.Contains("read-only sandbox", sandboxed.Record.FallbackWhy);
        var gone = Pick(Run("codex", "claude"), "writer", reads: false, "codex")!;
        Assert.Equal(("claude", "it can't be started here now."), (gone.Launch, gone.Record.FallbackWhy));
        // With nothing else to turn to it is started as before, and what its role requires is kept as missing.
        var alone = Pick(Run("codex --sandbox read-only", "codex --sandbox read-only"), "writer", reads: false)!;
        Assert.Equal(("codex --sandbox read-only", true), (alone.Launch, alone.Record.Missing));
        Assert.StartsWith("What its role requires is missing:", alone.Record.MissingText);
    }

    // ---------------------------------------------------------------- whole runs

    private static Task<Bench> StartAsync(string writer, string reviewer) => Bench.StartAsync(new EngineeringStart("Change the library, and flag what was changed.",
        [new EngineeringRole { Id = "writer", Title = "Writer", Command = writer, Writes = true, Max = 2 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = reviewer, Reviews = true }],
        [EngineeringReliabilityTests.Checks()], new EngineeringLimits { FixRounds = 0, MaxActive = 3 }), EngineeringReliabilityTests.Project);

    /// <summary>One task, written and handed in, the checks passed, and the reviewer's session started: the run as it stands then.</summary>
    private static async Task ToReviewAsync(Bench b)
    {
        await b.OkAsync("lead", "engineering_plan", new
        {
            requestId = "plan-1", expectedPlanRevision = 0,
            tasks = new[] { new { key = "a", title = "Change a", allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = new[] { "lib.py", "a.flag" }, acceptance = new[] { "a is done" } } },
        });
        await b.UntilAsync(() => b.Run.Tasks.SingleOrDefault(t => t.Key == "a") is { Status: WorkStatus.Running } t && b.Attempt(t) is { Worktree: not null, SessionId: not null } && b.Dispatch.Idle, "the writer's session");
        File.WriteAllText(Path.Combine(b.Attempt("a").Worktree!, "a.flag"), "2\n");
        await b.HandInAsync(b.Task("a"), "hand-a");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the reviewer to start");
    }

    private static (string Command, string Brief) Reviewer(Bench b) => b.Sessions.Started.Single(s => s.Id == b.Attempt(b.Kind(TaskKind.Review)).SessionId) is var s ? (s.Command, s.Brief) : default;

    [Fact]
    public async Task A_reviewer_held_to_reading_by_its_own_AI_is_recorded_as_asked_and_given_and_its_clean_review_counts()
    {
        await using var b = await StartAsync("codex", "claude");
        await ToReviewAsync(b);
        var (command, brief) = Reviewer(b);
        Assert.Equal("claude --disallowedTools Edit,Write,NotebookEdit", command);
        Assert.Contains("started so that it can't change files", brief);
        var launch = b.Attempt(b.Kind(TaskKind.Review)).Launch!;
        Assert.Equal((RoleNeed.ReadOnly, "Claude", "--disallowedTools Edit,Write,NotebookEdit", false, null), (launch.Required, launch.Provider, launch.Asked, launch.Missing, launch.FallbackTo));
        Assert.Equal(b.Attempt(b.Kind(TaskKind.Review)).Guard, launch.Given);
        // The writer: its own AI, its command as it is, and nothing to say of it.
        Assert.Equal("codex", b.Sessions.Started.Single(s => s.Id == b.Attempt("a").SessionId).Command);
        Assert.Equal((RoleNeed.Edit, false, null), (b.Attempt("a").Launch!.Required, b.Attempt("a").Launch!.Missing, b.Attempt("a").Launch!.FallbackTo));

        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var done = await b.AgreeAsync("a guarded review, clean", RunStatus.Verified);
        // The review counts as clean. (The run's checks are a script, which alone keeps the result from verified.)
        SeenStrictly.ShortByOriginOnly(done.Decision);
        Assert.True(b.Attempt(b.Kind(TaskKind.Review)).FolderUnchanged);   // the folder comparison afterwards, as ever
        var shown = Assert.Single(done.Page["launches"]!.AsArray())!;
        Assert.Equal((false, "--disallowedTools Edit,Write,NotebookEdit"), (shown["missing"]!.GetValue<bool>(), shown["asked"]!.GetValue<string>()));
        Assert.All(done.All, t => Assert.DoesNotContain("guard missing", t, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Fallback:", done.Text);
    }

    [Fact]
    public async Task A_reviewer_whose_own_AI_cant_give_the_guard_is_another_of_the_runs_that_can_and_the_fallback_is_shown_everywhere()
    {
        // Claude with a command that picks its own tools can't be given LlamaTree's; Codex, which writes in this run, has its read-only sandbox.
        await using var b = await StartAsync("codex", "claude --disallowedTools Bash");
        await ToReviewAsync(b);
        var (command, brief) = Reviewer(b);
        Assert.Equal("codex --sandbox read-only", command);
        Assert.Contains("started so that it can't change files (it runs in its read-only sandbox", brief);
        var launch = b.Attempt(b.Kind(TaskKind.Review)).Launch!;
        Assert.Equal(("Codex", "--sandbox read-only", false, "Claude", "Codex"), (launch.Provider, launch.Asked, launch.Missing, launch.FallbackFrom, launch.FallbackTo));

        var under = await b.AgreeAsync("a review given to another AI", RunStatus.Verifying);
        Assert.All(under.All, t => Assert.Contains("Codex was started in place of Claude", t));
        Assert.Equal("Reviewer (can't change files) (Codex in place of Claude)", under.Page["tasks"]!.AsArray().Single(t => t!["kind"]!.GetValue<string>() == TaskKind.Review)!["who"]!.GetValue<string>());

        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        // Guarded, so it counts as a clean review, and the fallback stays said. (The run's checks are a script, which alone keeps the result from verified.)
        var done = await b.AgreeAsync("a review by another AI, clean", RunStatus.Verified);
        SeenStrictly.ShortByOriginOnly(done.Decision);
        Assert.All(done.All, t => Assert.Contains("Codex was started in place of Claude", t));
        Assert.Contains("Fallback: Codex was started in place of Claude: this command picks Claude's tools itself", done.Text);
    }

    [Fact]
    public async Task A_reviewer_whose_own_AI_isnt_there_is_another_of_the_runs_and_so_is_a_writer()
    {
        await using var b = await StartAsync("codex", "claude");
        b.Dispatch.Available = command => !command.StartsWith("claude", StringComparison.Ordinal);
        await ToReviewAsync(b);
        Assert.Equal("codex --sandbox read-only", Reviewer(b).Command);
        var launch = b.Attempt(b.Kind(TaskKind.Review)).Launch!;
        Assert.Equal(("Claude", "Codex", "it can't be started here now.", false), (launch.FallbackFrom, launch.FallbackTo, launch.FallbackWhy, launch.Missing));
        await b.AgreeAsync("a review given to the AI that is there", RunStatus.Verifying);

        // And a writer whose AI isn't there: the run's other AI writes, and it is kept and shown.
        await using var w = await StartAsync("codex", "claude");
        w.Dispatch.Available = command => !command.StartsWith("codex", StringComparison.Ordinal);
        await w.OkAsync("lead", "engineering_plan", new
        {
            requestId = "plan-1", expectedPlanRevision = 0,
            tasks = new[] { new { key = "a", title = "Change a", allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = new[] { "lib.py", "a.flag" }, acceptance = new[] { "a is done" } } },
        });
        await w.UntilAsync(() => w.Run.Tasks.SingleOrDefault(t => t.Key == "a") is { Status: WorkStatus.Running } t && w.Attempt(t) is { SessionId: not null } && w.Dispatch.Idle, "the writer's session");
        Assert.Equal("claude", Assert.Single(w.Sessions.Started).Command);   // as a writer: its command as it is, nothing taken from it
        Assert.Equal((RoleNeed.Edit, "Codex", "Claude", false), (w.Attempt("a").Launch!.Required, w.Attempt("a").Launch!.FallbackFrom, w.Attempt("a").Launch!.FallbackTo, w.Attempt("a").Launch!.Missing));
        var shown = await w.AgreeAsync("a writer's task given to the AI that is there", RunStatus.Active);
        Assert.All(shown.All, t => Assert.Contains("Claude was started in place of Codex", t));
    }

    [Fact]
    public async Task With_no_AI_that_can_give_the_guard_the_review_is_made_and_said_to_lack_it_everywhere_and_the_result_is_not_verified()
    {
        // Neither of the run's AIs has a way of being held to reading.
        await using var b = await StartAsync("opencode", "grok");
        await ToReviewAsync(b);
        var (command, brief) = Reviewer(b);
        Assert.Equal("grok", command);
        Assert.Contains("change no files", brief);
        Assert.DoesNotContain("started so that it can't change files", brief);   // it isn't told it is held when it isn't
        var a = b.Attempt(b.Kind(TaskKind.Review));
        Assert.Equal((RoleNeed.ReadOnly, true, null, null), (a.Launch!.Required, a.Launch.Missing, a.Launch.Asked, a.Guard));

        // Before it is in: missing, and said in every place.
        var under = await b.AgreeAsync("a review without its required guard, under way", RunStatus.Verifying);
        Assert.All(under.All, t => Assert.Contains("The guard its role requires is missing", t));
        Assert.Equal("Reviewer (required guard missing)", under.Page["tasks"]!.AsArray().Single(t => t!["kind"]!.GetValue<string>() == TaskKind.Review)!["who"]!.GetValue<string>());
        Assert.Contains("REQUIRED GUARD MISSING", under.Text);

        // It finds nothing. Not skipped (it was made, and its folder compared afterwards as ever), not a pass: its own
        // state, the result "checks passed, not verified", and why.
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var done = await b.AgreeAsync("a review without its required guard, clean", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing, "Checks passed, not verified"), (done.Decision.Label, done.Decision.Reviews, done.Decision.Text));
        Assert.Equal(ReviewFact.GuardMissing, Assert.Single(done.Decision.Review).State);
        Assert.True(b.Attempt(b.Kind(TaskKind.Review)).FolderUnchanged);
        Assert.Contains(done.Decision.Notes, n => n.Contains("isn't counted as clean") && n.Contains("The guard its role requires is missing") && n.Contains("Its folder was compared with what it was given afterwards and found the same"));
        Assert.All(done.All, t => Assert.Contains("required guard missing", t, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("run and compared afterwards, not held to reading", done.Text);
        var review = b.Kind(TaskKind.Review);
        var row = done.Page["tasks"]!.AsArray().Single(t => t!["id"]!.GetValue<string>() == review.Id)!;
        Assert.Equal((true, true, false), (row["guardMissing"]!.GetValue<bool>(), row["canAccept"]!.GetValue<bool>(), done.Page["needsYou"]!.GetValue<bool>()));

        // The person can accept it as it is, with a reason, as they accept a finding: then it is that, and still not verified.
        var accepted = await b.Coordinator.SendAsync(b.Decision("accept", review, done.Seen(review), "Grok has no read-only mode; I read the diff myself."));
        Assert.True(accepted.Ok, accepted.Message);
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var after = await b.AgreeAsync("a review without its required guard, accepted", RunStatus.AcceptedWithException);
        Assert.Equal((ResultLabel.Accepted, ReviewFact.GuardWaived), (after.Decision.Label, after.Decision.Reviews));
        Assert.Contains("required guard missing, accepted by you as it is, because: Grok has no read-only mode; I read the diff myself.", after.Text);
    }

    [Fact]
    public async Task A_session_found_started_without_what_was_asked_of_it_has_no_guard_and_its_review_is_not_counted()
    {
        // The launch is asked for Claude with its file tools off; the session is found to have been started with the plain command.
        await using var b = await StartAsync("codex", "claude");
        b.Sessions.Ran = command => command.StartsWith("claude", StringComparison.Ordinal) ? "claude" : command;
        await ToReviewAsync(b);
        var a = b.Attempt(b.Kind(TaskKind.Review));
        Assert.Equal("claude --disallowedTools Edit,Write,NotebookEdit", Reviewer(b).Command);
        Assert.Equal(("--disallowedTools Edit,Write,NotebookEdit", null, true, null), (a.Launch!.Asked, a.Launch.Given, a.Launch.Missing, a.Guard));
        // (The words were "…, without it" until the fourth review; why it isn't counted is said now, since a command can have the option and still not count.)
        Assert.Contains("was to be started with `--disallowedTools Edit,Write,NotebookEdit`, and its session was started as `claude`, which LlamaTree doesn't count as started with it: `--disallowedTools` isn't among its options.", a.Launch.MissingWhy);
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var done = await b.AgreeAsync("a review whose launch didn't give what was asked", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (done.Decision.Label, done.Decision.Reviews));

        // Beside it: found started with what was asked, nothing is noted and the review counts.
        await using var ok = await StartAsync("codex", "claude");
        ok.Sessions.Ran = command => command;
        await ToReviewAsync(ok);
        Assert.Equal((false, ok.Attempt(ok.Kind(TaskKind.Review)).Guard), (ok.Attempt(ok.Kind(TaskKind.Review)).Launch!.Missing, ok.Attempt(ok.Kind(TaskKind.Review)).Launch!.Given));
        Assert.NotNull(ok.Attempt(ok.Kind(TaskKind.Review)).Guard);
    }

    // ---------------------------------------------------------------- the guard is credited when the launch is seen, and not before (review 2)

    [Theory]
    [InlineData("never")]     // what the session was started with can't be read, however often it is looked at
    [InlineData("second")]    // not the first time, and then it is
    [InlineData("at once")]
    public async Task A_reviewers_guard_is_counted_only_once_its_session_is_seen_started_with_what_was_asked_and_a_launch_that_cant_be_read_gives_none(string seen)
    {
        await using var b = await StartAsync("codex", "claude");
        var looks = 0;
        b.Sessions.Ran = command => !command.StartsWith("claude", StringComparison.Ordinal) ? command : seen == "never" ? null : seen == "second" && Interlocked.Increment(ref looks) == 1 ? null : command;
        b.Dispatch.LookAgainAfter = TimeSpan.FromMilliseconds(1);
        await ToReviewAsync(b);
        var (command, brief) = Reviewer(b);
        Assert.Equal("claude --disallowedTools Edit,Write,NotebookEdit", command);
        Assert.Contains("started so that it can't change files", brief);   // sent before anything could be seen of the launch
        var a = b.Attempt(b.Kind(TaskKind.Review));
        var words = LlamaTree.Sessions.Agents.For("claude")!.ReadOnlyWords;
        Assert.Equal(("--disallowedTools Edit,Write,NotebookEdit", words, true), (a.Launch!.Asked, a.Launch.Offers, a.Launch.ToldGuarded));

        if (seen == "never")
        {
            // Not known is not given: no guard, kept as missing with why, and that the brief said otherwise.
            Assert.Equal((null, null, true, false, null), (a.Guard, a.Launch.Given, a.Launch.Missing, a.Launch.Confirmed, a.Launch.Ran));
            Assert.Contains("couldn't be read afterwards", a.Launch.MissingWhy);
            Assert.Contains("The brief it was sent said its session was started so that it can't change files: LlamaTree hasn't seen that to be true for this go.", a.Launch.MissingText);
            var under = await b.AgreeAsync("a review whose launch couldn't be read, under way", RunStatus.Verifying);
            Assert.All(under.All, t => Assert.Contains("The guard its role requires is missing", t));
            Assert.All(under.All, t => Assert.Contains("The brief it was sent said its session was started so that it can", t));
            await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
            await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
            // Its tasks are all done, so the run is over; its result isn't called verified, and its state isn't shown as "verified" anywhere.
            var done = await b.AgreeAsync("a review whose launch couldn't be read, clean", RunStatus.Verified);
            Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (done.Decision.Label, done.Decision.Reviews));
            // And it is the guard that keeps it from that, whatever else does: with its tests seen strictly it still isn't verified.
            Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (SeenStrictly.IfStrict(done.Run).Label, SeenStrictly.IfStrict(done.Run).Reviews));
            Assert.Equal((RunStatus.NotVerified, RunStatus.NotVerified, RunStatus.NotVerified, false), (done.Page["status"]!.GetValue<string>(), done.View["status"]!.GetValue<string>(), done.Record["status"]!.GetValue<string>(), done.Record["verified"]!.GetValue<bool>()));
            Assert.Equal("checks passed, not verified", done.Page["place"]!.GetValue<string>());
            Assert.All(done.All, t => Assert.DoesNotContain("\"status\":\"verified\"", t));
            return;
        }
        Assert.Equal((words, words, false, true, command, null), (a.Guard, a.Launch.Given, a.Launch.Missing, a.Launch.Confirmed, a.Launch.Ran, a.Launch.MissingText));
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var counted = await b.AgreeAsync("a review whose launch was seen to give the guard, clean", RunStatus.Verified);
        // The review is clean, guard and all. This project's check is a script, so the result is short of verified by that
        // one thing and nothing of the review: seen strictly it is verified, which the launch that couldn't be read is not.
        SeenStrictly.ShortByOriginOnly(counted.Decision);
        Assert.Equal((ResultLabel.Verified, ReviewFact.Clean), (SeenStrictly.IfStrict(counted.Run).Label, SeenStrictly.IfStrict(counted.Run).Reviews));
        Assert.Equal((RunStatus.NotVerified, RunStatus.NotVerified, RunStatus.NotVerified, false), (counted.Page["status"]!.GetValue<string>(), counted.View["status"]!.GetValue<string>(), counted.Record["status"]!.GetValue<string>(), counted.Record["verified"]!.GetValue<bool>()));
        Assert.All(counted.All, t => Assert.DoesNotContain("The brief it was sent said", t));
    }

    // ---------------------------------------------------------------- the guard is the guard of the process that hands the review in (closing review)

    /// <summary>
    /// The reviewer's session was seen started with its guard. The person then edits its command in the window and
    /// starts it again: the same session, another process. What hands the review in is that process, so the guard
    /// counts only if the command that process was started with still carries it. Started again as plain claude, the
    /// clean review reads as required guard missing, and says what it was started again as; started again with the
    /// guard, it is seen again at the hand-in and counts; not started again, it counts as before.
    /// </summary>
    [Theory]
    [InlineData("plain", true)]
    [InlineData("plain", false)]     // a session layer that can't tell one start from the next: the command as read then decides
    [InlineData("guarded", true)]
    [InlineData("unreadable", true)]
    [InlineData("none", true)]
    public async Task A_reviewers_guard_counts_only_if_the_process_that_hands_the_review_in_was_started_with_it(string restarted, bool stamps)
    {
        await using var b = await StartAsync("codex", "claude");
        b.Sessions.Stamps = stamps;
        b.Dispatch.LookAgainAfter = TimeSpan.FromMilliseconds(1);
        await ToReviewAsync(b);
        var a = b.Attempt(b.Kind(TaskKind.Review));
        const string Guarded = "claude --disallowedTools Edit,Write,NotebookEdit";
        Assert.Equal((true, Guarded), (a.Launch!.Seen, a.Launch.Ran));

        if (restarted == "plain") b.Sessions.Restart(a.SessionId!, "claude");
        if (restarted == "guarded") b.Sessions.Restart(a.SessionId!, Guarded);
        if (restarted == "unreadable") { b.Sessions.Restart(a.SessionId!, Guarded); b.Sessions.Ran = command => command.StartsWith("claude", StringComparison.Ordinal) ? null : command; }
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var done = await b.AgreeAsync("a review handed in by a session started again as " + restarted, RunStatus.Verified);
        a = b.Attempt(b.Kind(TaskKind.Review));
        Assert.True(a.FolderUnchanged);

        if (restarted is "none" or "guarded")
        {
            Assert.Equal((true, false, Guarded, null), (a.Launch!.Seen, a.Launch.Missing, a.Launch.Ran, a.Launch.MissingText));
            Assert.NotNull(a.Guard);
            Assert.Equal(ReviewFact.Clean, SeenStrictly.IfStrict(done.Run).Reviews);
            Assert.Equal(ResultLabel.Verified, SeenStrictly.IfStrict(done.Run).Label);
            return;
        }
        Assert.Equal((false, true, null, null), (a.Launch!.Seen, a.Launch.Missing, a.Guard, a.Launch.Given));
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (done.Decision.Label, done.Decision.Reviews));
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (SeenStrictly.IfStrict(done.Run).Label, SeenStrictly.IfStrict(done.Run).Reviews));
        Assert.All(done.All, t => Assert.Contains("The guard its role requires is missing", t));
        if (restarted == "plain")
        {
            Assert.Equal("claude", a.Launch.Ran);
            Assert.Contains(stamps ? "its session was restarted as `claude`" : "its session's command read `claude`", a.Launch.MissingWhy);
            // In every place (the quotes round the command are written otherwise in JSON, so the words before them are looked for).
            Assert.All(done.All, t => Assert.Contains(stamps ? "its session was restarted as " : "command read ", t));
        }
        else Assert.Contains("couldn't be read when its review was handed in", a.Launch.MissingWhy);
        Assert.All(done.All, t => Assert.DoesNotContain("\"status\":\"verified\"", t));

        // And it stays so: what the launch was first seen as, told again, doesn't give the guard back to the review.
        var again = await b.Coordinator.SendAsync(new StartedWithout(a.AttemptId, Guarded));
        Assert.True(again.Ok, again.Message);
        Assert.Equal((false, true), (b.Attempt(b.Kind(TaskKind.Review)).Launch!.Seen, b.Attempt(b.Kind(TaskKind.Review)).Launch!.Missing));
    }

    /// <summary>
    /// The session was started again without its guard, and hands in. That its guard is lost and that its review is
    /// in are one saved change: when the disk refuses it, neither is kept, the call is refused saying so, and the
    /// review is never in under the guard of the process before. Sent again, both are kept together.
    /// </summary>
    [Fact]
    public async Task A_guard_seen_lost_at_the_hand_in_is_saved_with_the_hand_in_so_a_save_that_fails_leaves_no_review_in_under_the_guard_of_the_process_before()
    {
        await using var b = await StartAsync("codex", "claude");
        b.Dispatch.LookAgainAfter = TimeSpan.FromMilliseconds(1);
        await ToReviewAsync(b);
        var a = b.Attempt(b.Kind(TaskKind.Review));
        Assert.True(a.Launch!.Seen);
        b.Sessions.Restart(a.SessionId!, "claude");
        // The disk is full for the first save that would keep the guard as lost, and for no other.
        var refused = 0;
        b.Refuse = run => run.Attempt(a.AttemptId) is { Launch.Missing: true } && Interlocked.Increment(ref refused) == 1;
        var hand = new { requestId = "review-1", taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Read all of it.", verdict = EngineeringScheduler.Clean };
        var first = await b.CallAsync(a.SessionId!, "engineering_submit", hand);
        Assert.Equal(1, refused);
        var kept = b.Run.Attempt(a.AttemptId)!;
        Assert.False(kept is { Verdict: EngineeringScheduler.Clean, Launch.Seen: true }, "The review is in as clean under the guard of the process before the one that handed it in.");
        // Nothing of it was kept, and the worker is told so.
        Assert.True(first.Refused, first.Text);
        Assert.StartsWith("not_saved:", first.Text);
        Assert.Equal((AttemptStatus.Running, null), (kept.Status, kept.Verdict));
        Assert.True(kept.Launch!.Seen);   // and nothing of the guard either: the run is as it was

        // A hand-in the run refuses (a review with no verdict) still leaves kept what was seen of its session, in that
        // one save: so starting it with the guard again before the hand-in that is taken gives nothing back.
        var none = await b.CallAsync(a.SessionId!, "engineering_submit", new { requestId = "review-0", taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Read all of it." });
        Assert.StartsWith("verdict_required:", none.Text);
        kept = b.Run.Attempt(a.AttemptId)!;
        Assert.Equal((AttemptStatus.Running, null, true, true), (kept.Status, kept.Verdict, kept.Launch!.Missing, kept.Launch.LostAtHandIn));
        b.Sessions.Restart(a.SessionId!, "claude --disallowedTools Edit,Write,NotebookEdit");

        // The first call again, with the disk as it should be: the review is in, and without its guard.
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var done = await b.AgreeAsync("a review handed in again after the save of its lost guard failed", RunStatus.Verified);
        a = b.Attempt(b.Kind(TaskKind.Review));
        Assert.Equal((false, true, null, "claude"), (a.Launch!.Seen, a.Launch.Missing, a.Guard, a.Launch.Ran));
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (done.Decision.Label, done.Decision.Reviews));
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (SeenStrictly.IfStrict(done.Run).Label, SeenStrictly.IfStrict(done.Run).Reviews));
    }

    // ---------------------------------------------------------------- a session that ran without its guard at any time before handing in (closing review)

    /// <summary>
    /// The person starts the reviewer's session again without its guard, and then again with it, before it hands in.
    /// The process that hands in has the guard; the one between had not, and had the chance to write. LlamaTree
    /// starts every process of a session itself, so it sees each start as it happens: the guard is lost at the start
    /// without it, for good. Also when that can't be saved at the time: the hand-in then carries it, in its own save.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // the disk is full when the start without the guard is noted
    public async Task A_reviewers_session_started_without_its_guard_and_then_with_it_again_before_handing_in_has_lost_the_guard_for_good(bool unsaved)
    {
        await using var b = await StartAsync("codex", "claude");
        b.Dispatch.LookAgainAfter = TimeSpan.FromMilliseconds(1);
        await ToReviewAsync(b);
        var a = b.Attempt(b.Kind(TaskKind.Review));
        const string Guarded = "claude --disallowedTools Edit,Write,NotebookEdit";
        Assert.Equal((true, Guarded), (a.Launch!.Seen, a.Launch.Ran));
        var full = unsaved;
        b.Refuse = run => Volatile.Read(ref full) && run.Attempt(a.AttemptId) is { Launch.Missing: true };

        // Started again as plain claude: seen as it starts.
        b.Sessions.Restart(a.SessionId!, "claude");
        var noted = b.Runs.StartedAsync(a.SessionId!, b.Sessions.StartOf(a.SessionId!)!);
        if (!unsaved)
        {
            await noted;
            var lost = b.Run.Attempt(a.AttemptId)!;
            Assert.Equal((false, true, null, "claude", true), (lost.Launch!.Seen, lost.Launch.Missing, lost.Guard, lost.Launch.Ran, lost.Launch.LostAtRestart));
            Assert.Contains("Before its review was handed in, its session was started as `claude`", lost.Launch.MissingWhy);
        }
        // And again with the guard, as it was first started: the process that hands in is held to reading.
        b.Sessions.Restart(a.SessionId!, Guarded);
        await b.Runs.StartedAsync(a.SessionId!, b.Sessions.StartOf(a.SessionId!)!);
        Assert.Equal(Guarded, b.Sessions.StartOf(a.SessionId!)!.Command);

        if (unsaved)
        {
            // The start without the guard is still not kept. The hand-in carries it, so it is refused with it while the disk is full.
            var first = await b.CallAsync(a.SessionId!, "engineering_submit", new { requestId = "review-1", taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Read all of it.", verdict = EngineeringScheduler.Clean });
            var kept = b.Run.Attempt(a.AttemptId)!;
            Assert.False(kept is { Verdict: EngineeringScheduler.Clean, Launch.Seen: true }, "The review is in as clean under a guard its session was seen to be without before it handed in.");
            Assert.True(first.Refused, first.Text);
            Assert.StartsWith("not_saved:", first.Text);
            Assert.Equal((AttemptStatus.Running, null), (kept.Status, kept.Verdict));
            Volatile.Write(ref full, false);
        }
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await noted;
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var done = await b.AgreeAsync("a review handed in by a session that ran without its guard in between", RunStatus.Verified);
        a = b.Attempt(b.Kind(TaskKind.Review));
        Assert.True(a.FolderUnchanged);
        Assert.Equal((false, true, null, null, "claude", true), (a.Launch!.Seen, a.Launch.Missing, a.Guard, a.Launch.Given, a.Launch.Ran, a.Launch.LostAtRestart));
        Assert.Contains("Before its review was handed in, its session was started as `claude`", a.Launch.MissingWhy);
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (done.Decision.Label, done.Decision.Reviews));
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (SeenStrictly.IfStrict(done.Run).Label, SeenStrictly.IfStrict(done.Run).Reviews));
        Assert.All(done.All, t => Assert.Contains("The guard its role requires is missing", t));
        Assert.All(done.All, t => Assert.Contains("Before its review was handed in, its session was started as ", t));
        Assert.All(done.All, t => Assert.DoesNotContain("\"status\":\"verified\"", t));

        // And it stays so, whatever is told of its launch afterwards.
        Assert.True((await b.Coordinator.SendAsync(new StartedWithout(a.AttemptId, Guarded))).Ok);
        Assert.True((await b.Coordinator.SendAsync(new StartedWithout(a.AttemptId, Guarded, "start 3", HandIn: true))).Ok);
        Assert.Equal((false, true), (b.Attempt(b.Kind(TaskKind.Review)).Launch!.Seen, b.Attempt(b.Kind(TaskKind.Review)).Launch!.Missing));
    }

    /// <summary>
    /// The app's own step from a session's process starting to its run being told (AppHost.StartAndTell, which
    /// AppHost.StartProcess is made of): the run is told as soon as the process has started, before the session's
    /// names are kept, so a disk that refuses those leaves no start unseen. The reviewer's session is started again
    /// as plain claude while the sessions can't be saved, and then with its guard once they can: the guard is lost.
    /// </summary>
    [Fact]
    public async Task A_session_process_that_started_is_told_to_its_run_though_keeping_the_sessions_names_then_fails_and_one_that_didnt_start_is_not_told()
    {
        await using var b = await StartAsync("codex", "claude");
        b.Dispatch.LookAgainAfter = TimeSpan.FromMilliseconds(1);
        await ToReviewAsync(b);
        var a = b.Attempt(b.Kind(TaskKind.Review));
        const string Guarded = "claude --disallowedTools Edit,Write,NotebookEdit";
        Assert.True(a.Launch!.Seen);
        Task told = Task.CompletedTask;
        void Tell() => told = b.Runs.StartedAsync(a.SessionId!, b.Sessions.StartOf(a.SessionId!)!);

        // Started again as plain claude, in a new conversation whose name is then to be kept: the disk refuses that.
        var full = Assert.Throws<IOException>(() => AppHost.StartAndTell(() => b.Sessions.Restart(a.SessionId!, "claude"), Tell, () => throw new IOException("There is not enough space on the disk.")));
        Assert.Equal("There is not enough space on the disk.", full.Message);   // and the person is still told the names weren't kept
        await told;
        var lost = b.Run.Attempt(a.AttemptId)!;
        Assert.Equal((false, true, "claude", true), (lost.Launch!.Seen, lost.Launch.Missing, lost.Launch.Ran, lost.Launch.LostAtRestart));

        // The disk is put right and the session started with its guard again before it hands in: nothing is given back.
        AppHost.StartAndTell(() => b.Sessions.Restart(a.SessionId!, Guarded), Tell, () => { });
        await told;
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var done = await b.AgreeAsync("a review by a session started without its guard while its names couldn't be kept", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (done.Decision.Label, done.Decision.Reviews));
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (SeenStrictly.IfStrict(done.Run).Label, SeenStrictly.IfStrict(done.Run).Reviews));

        // The order itself. Started: told, then kept. Not started: kept (a name may have been noted before it failed), and nobody told.
        var steps = new List<string>();
        AppHost.StartAndTell(() => steps.Add("start"), () => steps.Add("told"), () => steps.Add("kept"));
        Assert.Equal(["start", "told", "kept"], steps);
        steps.Clear();
        Assert.Throws<InvalidOperationException>(() => AppHost.StartAndTell(() => throw new InvalidOperationException("It couldn't be started."), () => steps.Add("told"), () => steps.Add("kept")));
        Assert.Equal(["kept"], steps);
        // Telling that fails doesn't keep the names from being kept, nor the other way about.
        steps.Clear();
        Assert.Throws<InvalidOperationException>(() => AppHost.StartAndTell(() => steps.Add("start"), () => throw new InvalidOperationException("told"), () => steps.Add("kept")));
        Assert.Equal(["start", "kept"], steps);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_review_handed_in_before_its_launch_was_seen_isnt_clean_until_the_launch_is_seen_to_have_given_the_guard_and_never_when_it_didnt(bool gave)
    {
        await using var b = await StartAsync("codex", "claude");
        using var look = new ManualResetEventSlim();
        // The window is slow to say what the reviewer's session was started with: the answer is held until the review is in.
        b.Sessions.Ran = command =>
        {
            if (!command.StartsWith("claude", StringComparison.Ordinal)) return command;
            look.Wait(TimeSpan.FromSeconds(50));
            return gave ? command : "claude";
        };
        await b.OkAsync("lead", "engineering_plan", new
        {
            requestId = "plan-1", expectedPlanRevision = 0,
            tasks = new[] { new { key = "a", title = "Change a", allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = new[] { "lib.py", "a.flag" }, acceptance = new[] { "a is done" } } },
        });
        await b.UntilAsync(() => b.Run.Tasks.SingleOrDefault(t => t.Key == "a") is { Status: WorkStatus.Running } t && b.Attempt(t) is { Worktree: not null, SessionId: not null } && b.Dispatch.Idle, "the writer's session");
        File.WriteAllText(Path.Combine(b.Attempt("a").Worktree!, "a.flag"), "2\n");
        await b.HandInAsync(b.Task("a"), "hand-a");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running }, "the checks to pass and the reviewer to start");
        var a = b.Attempt(b.Kind(TaskKind.Review));
        Assert.Equal((null, true, false), (a.Guard, a.Launch!.Missing, a.Launch.Confirmed));
        Assert.Contains("hasn't yet seen what its session was started with", a.Launch.MissingWhy);

        // The review comes in first, and finds nothing.
        await b.OkAsync(a.SessionId!, "engineering_submit", new { requestId = "review-1", taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Read all of it.", verdict = EngineeringScheduler.Clean });
        await b.UntilAsync(() => b.Kind(TaskKind.Review).Status == WorkStatus.Accepted && RunStatus.Over(EngineeringScheduler.Status(b.Run)), "the review to be recorded");
        var before = ResultDecision.Of(b.Run);
        Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing), (before.Label, before.Reviews));
        Assert.Equal(RunStatus.NotVerified, b.Runs.PageOf(b.Run)["status"]!.GetValue<string>());

        // Then the launch is seen.
        look.Set();
        await b.UntilAsync(() => b.Attempt(b.Kind(TaskKind.Review)).Launch!.Ran != null && b.Dispatch.Idle, "the launch to be seen");
        a = b.Attempt(b.Kind(TaskKind.Review));
        if (gave)
        {
            Assert.Equal((a.Launch!.Offers, false, true), (a.Guard, a.Launch.Missing, a.Launch.Confirmed));
            var done = await b.AgreeAsync("the launch seen to have given the guard, after the review", RunStatus.Verified);
            // Clean now. Short of verified only by the check being a script; seen strictly it is verified.
            SeenStrictly.ShortByOriginOnly(done.Decision);
            Assert.Equal(ResultLabel.Verified, SeenStrictly.IfStrict(done.Run).Label);
        }
        else
        {
            Assert.Equal((null, true, false, "claude"), (a.Guard, a.Launch!.Missing, a.Launch.Confirmed, a.Launch.Ran));
            Assert.Contains("its session was started as `claude`, which LlamaTree doesn't count as started with it: `--disallowedTools` isn't among its options.", a.Launch.MissingWhy);
            Assert.Contains("The brief it was sent said its session was started so that it can't change files: that was not true for this go.", a.Launch.MissingText);
            var done = await b.AgreeAsync("the launch seen not to have given the guard, after the review", RunStatus.Verified);
            Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.GuardMissing, RunStatus.NotVerified), (done.Decision.Label, done.Decision.Reviews, done.Page["status"]!.GetValue<string>()));
            Assert.Equal(ResultLabel.ChecksPassed, SeenStrictly.IfStrict(done.Run).Label);   // and not for the script's sake: seen strictly it still isn't
            Assert.All(done.All, t => Assert.Contains("that was not true for this go", t));
        }
    }

    [Fact]
    public void A_review_kept_before_launches_were_noted_reads_as_guard_not_seen_and_a_finding_is_a_finding_whatever_the_guard()
    {
        // Changed by the fourth review (the name said "counts as it did"): a review that found nothing, kept with nothing
        // of its launch, was counted as clean, and a result could be called verified on it though nothing shows its
        // reviewer was held to reading. It reads as guard not seen now (asserted below); what was kept is read as it was.
        // Read from a run that says nothing of launches: no launch on the go, and nothing is made up on the record itself.
        var kept = JsonSerializer.Deserialize<EngineeringAttempt>("""{ "attemptId": "a1", "guard": "its file-editing tools are off", "folderUnchanged": true }""", EngineeringRun.Json)!;
        Assert.Null(kept.Launch);
        Assert.Equal("its file-editing tools are off", kept.Guard);
        // And a launch kept is read back whole.
        var launch = new LaunchRecord { Required = RoleNeed.ReadOnly, Provider = "Grok", Command = "grok", Missing = true, MissingWhy = "why.", FallbackFrom = "Claude", FallbackTo = "Grok", FallbackWhy = "it can't be started here now." };
        var back = JsonSerializer.Deserialize<LaunchRecord>(JsonSerializer.Serialize(launch, EngineeringRun.Json), EngineeringRun.Json)!;
        Assert.Equal(launch.ToJson().ToJsonString(), back.ToJson().ToJsonString());

        // Only a review that is in, found nothing and lacked a guard it required is the person's to accept on that account.
        var run = Run("opencode", "grok");
        var task = new EngineeringTask { Id = "r", Kind = TaskKind.Review, Title = "Review", Status = WorkStatus.Accepted, CurrentAttemptId = "a1" };
        var go = new EngineeringAttempt { AttemptId = "a1", TaskId = "r", Verdict = EngineeringScheduler.Clean, Launch = launch };
        run.Tasks.Add(task);
        run.Attempts.Add(go);
        Assert.True(ProviderChoice.Unguarded(run, task));
        go.Verdict = EngineeringScheduler.Findings;
        Assert.False(ProviderChoice.Unguarded(run, task));   // a finding is a finding: accepted as one, by the rule there was
        Assert.True(EngineeringBoard.CanAccept(run, task));
        // Counted: seen to have been started with what was asked, the command kept. (This control set "missing" to false
        // on a launch that asked for nothing and saw nothing, which is no guard anyone saw: it is one that was seen now.)
        (go.Verdict, go.Launch) = (EngineeringScheduler.Clean, SeenStrictly.Launch());
        Assert.False(ProviderChoice.Unguarded(run, task));
        Assert.False(EngineeringBoard.CanAccept(run, task));
        // Not missing by its own word, with nothing asked and nothing seen: not counted.
        (go.Launch, launch.Missing) = (launch, false);
        Assert.True(ProviderChoice.Unguarded(run, task));
        // And with nothing kept of its launch at all, as the go read above: guard not seen, the person's to accept.
        go.Launch = null;
        Assert.True(ProviderChoice.Unguarded(run, task));
        Assert.True(EngineeringBoard.CanAccept(run, task));
        Assert.Equal((ReviewFact.GuardMissing, null), (Assert.Single(ResultDecision.Of(run).Review).State, Assert.Single(ResultDecision.Of(run).Review).Guard));
        (go.Launch, launch.Missing, task.Exception) = (launch, true, "read it myself");
        Assert.False(ProviderChoice.Unguarded(run, task));   // accepted already
    }
}
