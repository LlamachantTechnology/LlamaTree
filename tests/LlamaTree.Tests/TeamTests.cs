using System.Collections.Concurrent;
using System.Text.Json;
using LlamaTree.Panels;
using LlamaTree.Relay;
using LlamaTree.Teams;

namespace LlamaTree.Tests;

/// <summary>
/// Collaborators chosen in New Session: who is asked what and when for each workflow, with each participant's own
/// agent; failures and retries; what's kept for a reopened session; and the snapshot reviewers read. The sessions and
/// their agents are test doubles here (a host that answers hand-offs); the snapshots at the end use real Git.
/// </summary>
public class TeamTests
{
    /// <summary>The app's sessions, with agents that answer a hand-off as <see cref="Answer"/> says.</summary>
    private sealed class Host : IControlHost
    {
        public SessionControl Control = null!;
        public readonly List<ControlSession> List = [];
        /// <summary>Every session started: its id, the command it runs, its folder and its first prompt.</summary>
        public readonly ConcurrentQueue<(string Id, string Name, string Command, string Directory, string Prompt)> Started = new();
        /// <summary>Every prompt typed into a session that was already there.</summary>
        public readonly ConcurrentQueue<(string Id, string Text)> Typed = new();
        public readonly ConcurrentQueue<string> Worktrees = new();
        private readonly ConcurrentDictionary<string, (string Prompt, string? Reply)> conversations = new();

        /// <summary>The sessions idle on their <see cref="Interim"/> words, each until LlamaTree has read them twice, and how often it has.</summary>
        private readonly ConcurrentDictionary<string, (TaskCompletionSource Read, int Times)> interimRead = new();

        /// <summary>What a session answers to a prompt (by its name); null stops its agent instead.</summary>
        public Func<string, string, Task<string?>> Answer = (name, _) => Task.FromResult<string?>($"{name} says: done");

        /// <summary>Set, an agent says this and looks idle for a moment in the middle of its work, before it carries on to its answer.</summary>
        public string? Interim;

        /// <summary>Set, an agent first sits idle at a question of its own (trusting the folder, say) until this completes.</summary>
        public Task? StartupQuestion;

        public IReadOnlyList<ControlSession> Sessions()
        {
            lock (List) return [.. List];
        }

        // A team never reopens a saved conversation or borrows a session: these are start_session's.
        public Task<string> RestartAsync(string parent, string id, string prompt, string within) => throw new ControlException("Not in a team.");
        public void Return(string id) { }
        public Task<FoundConversation?> FindConversationAsync(string parent, string id) => Task.FromResult<FoundConversation?>(null);

        public Task<string> StartAsync(string parent, string name, string directory, string prompt, string? within, string? conversation = null, string? command = null)
        {
            string id;
            lock (List)
            {
                var p = List.First(s => s.Id == parent);
                id = "c" + List.Count;
                List.Add(new ControlSession(id, name, directory, p.Project, parent, true, true));
            }
            Started.Enqueue((id, name, command ?? "(the lead's)", directory, prompt));
            Deliver(id, name, prompt);
            return Task.FromResult(id);
        }

        public Task<string> AddWorktreeAsync(string parent, string branch)
        {
            Worktrees.Enqueue(branch);
            return Task.FromResult($@"D:\repo-{branch.Replace('/', '-')}");
        }

        public void TypePrompt(string id, string text)
        {
            Typed.Enqueue((id, text));
            ControlSession s;
            lock (List)
            {
                var i = List.FindIndex(x => x.Id == id);
                s = List[i] = List[i] with { Running = true };   // a stopped session is started first
            }
            Deliver(id, s.Name, text);
        }

        /// <summary>The agent takes the prompt a moment later (as a real one does), works, and answers or stops.</summary>
        private void Deliver(string id, string name, string prompt) => Task.Run(async () =>
        {
            await Task.Delay(30);
            if (StartupQuestion is { } question)
            {
                Control.SetStatus(id, SessionControl.Working);   // its screen draws, then it waits for the person
                Control.SetStatus(id, SessionControl.Done);
                await question;
            }
            Control.SetStatus(id, SessionControl.Working);
            if (Interim is { } interim)
            {
                // Between two steps of its work: idle until LlamaTree has read what it said twice (once more than it
                // takes to settle on a reply), then on again at once, rather than after a fixed pause a busy machine
                // can stretch past the settling time.
                var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                interimRead[id] = (read, 0);
                conversations[id] = (prompt, interim);
                Control.SetStatus(id, SessionControl.Done);
                await read.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(250);
            }
            var reply = await Answer(name, prompt);
            if (reply == null)
            {
                lock (List)
                {
                    var i = List.FindIndex(x => x.Id == id);
                    List[i] = List[i] with { Running = false };
                }
                Control.SetStatus(id, SessionControl.Exited);
                return;
            }
            conversations[id] = (prompt, reply);
            Control.SetStatus(id, SessionControl.Done);
        });

        public void SendKeys(string id, string keys) { }
        public void Stop(string id) { }
        public void Remove(string id)
        {
            lock (List) List.RemoveAll(s => s.Id == id);
        }

        /// <summary>Set, no conversation can be read (an agent that changed how it saves them, as agy 1.5.25 did).</summary>
        public bool Unreadable;

        public SessionReport? Report(string id)
        {
            if (Unreadable || !conversations.TryGetValue(id, out var c)) return null;
            if (c.Reply == Interim && interimRead.TryGetValue(id, out var read))
            {
                if (read.Times == 0) interimRead[id] = (read.Read, 1);
                else if (interimRead.TryRemove(id, out _))
                {
                    Control.SetStatus(id, SessionControl.Working);   // it carries on as soon as it's been read twice
                    read.Read.TrySetResult();
                }
            }
            return new SessionReport(c.Prompt, c.Reply, null);
        }
    }

    /// <summary>The lead's folder as a counter: each change to it makes the next snapshot a new one.</summary>
    private sealed class Changes : ITeamChanges
    {
        public int Version = 1;
        public bool Repository = true;
        public Task<string?> SnapshotAsync(string directory) => Task.FromResult(Repository ? $"snapshot{Version:000}aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" : null);
        public Task<string?> HeadAsync(string directory) => Task.FromResult(Repository ? "head0000aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" : null);
        public Task<string> SummaryAsync(string directory, string from, string to) => Task.FromResult("M src/app.cs\nA notes.txt (new file)");
    }

    private readonly Host host = new();
    private readonly Changes changes = new();
    private readonly ControlPolicy policy = new(null);
    private bool paused;
    private readonly SessionControl control;
    private TeamRunner runner;

    public TeamTests()
    {
        host.List.Add(new ControlSession("lead", "Checkout", @"D:\repo", "p1", null, true, true));
        control = new SessionControl(policy, host, () => paused) { PollEvery = TimeSpan.FromMilliseconds(40) };
        host.Control = control;
        runner = NewRunner(new TeamStore(null));
    }

    private TeamRunner NewRunner(TeamStore store) => new(store, control, changes)
    {
        ReplyPoll = TimeSpan.FromMilliseconds(20), ReplyWait = TimeSpan.FromMilliseconds(400), MemberTimeout = TimeSpan.FromSeconds(20),
        TellLeadAfter = TimeSpan.FromMilliseconds(150), Settle = TimeSpan.FromMilliseconds(150),
    };

    private static TeamSpec Spec(string workflow, string leadRole, int leadPlace, params (string Command, string Role)[] collaborators) =>
        new(workflow, workflow == TeamWorkflows.Custom ? "Claude asks Codex when unsure." : null, leadRole, null,
            collaborators.Select(c => (c.Command, c.Role, (string?)null)).ToList(), leadPlace);

    private async Task<Team> Make(TeamSpec spec)
    {
        var team = spec.Build("lead", "claude");
        await runner.CreateAsync(team, @"D:\repo");
        return team;
    }

    private async Task<string> Finish()
    {
        for (var i = 0; i < 200; i++)
        {
            var text = await runner.WaitAsync("lead", TimeSpan.FromMilliseconds(100));
            if (!text.Contains("is under way")) return text;
        }
        throw new TimeoutException("The step never finished.");
    }

    private (string Id, string Name, string Command, string Directory, string Prompt) StartedAs(string command) => host.Started.Single(s => s.Command == command);

    // ---------------------------------------------------------------- the team itself

    [Fact]
    public void A_team_is_read_from_the_dialog_and_named_after_its_agents()
    {
        var spec = TeamSpec.Read(JsonDocument.Parse("""
            { "workflow": "sequence", "leadRole": "lead", "leadPlace": 1,
              "collaborators": [ { "command": "codex", "role": "reviewer" }, { "command": "claude --model opus", "role": "custom", "note": "Check the docs" } ] }
            """).RootElement);
        var team = spec.Build("lead", "claude");

        Assert.Equal(["Codex", "Claude", "Claude 2"], team.Members.Select(m => m.Name));   // in the person's order, the lead second
        Assert.True(team.Members[1].Lead);
        Assert.Equal(("claude --model opus", TeamRoles.Custom, "Check the docs"), (team.Members[2].Command, team.Members[2].Role, team.Members[2].RoleNote));
        Assert.Contains("Codex, then Claude, then Claude 2", TeamPrompts.Preview(team));
    }

    [Theory]
    [InlineData("""{ "workflow": "review", "collaborators": [] }""")]                                             // nobody to collaborate with
    [InlineData("""{ "workflow": "review", "collaborators": [ { "command": "bash", "role": "reviewer" } ] }""")]   // not an agent
    [InlineData("""{ "workflow": "review", "collaborators": [ { "command": "codex", "role": "boss" } ] }""")]      // no such role
    [InlineData("""{ "workflow": "review", "collaborators": [ { "command": "codex", "role": "custom" } ] }""")]    // a custom role without its instruction
    [InlineData("""{ "workflow": "custom", "collaborators": [ { "command": "codex", "role": "reviewer" } ] }""")]  // custom hand-offs not described
    [InlineData("""{ "workflow": "relay-race", "collaborators": [ { "command": "codex", "role": "reviewer" } ] }""")]
    public void A_team_that_cant_work_is_refused_in_words(string json) =>
        Assert.Throws<ArgumentException>(() => TeamSpec.Read(JsonDocument.Parse(json).RootElement));

    [Fact]
    public async Task The_lead_is_briefed_on_its_team_and_only_a_lead_gets_the_team_tools()
    {
        var team = await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));
        host.List.Add(new ControlSession("solo", "Solo", @"D:\other", "p1", null, true, true));

        var briefing = TeamPrompts.Briefing(team);
        Assert.Contains("Codex: Code reviewer", briefing);
        Assert.Contains("team_run", briefing);
        Assert.False(SessionControl.HasControl(briefing, "\n"));   // typed into a terminal
        Assert.True(briefing.Length <= SessionControl.MaxPrompt);

        using var temp = new TempFolder();
        var mcp = new PanelMcp(new PanelStore(temp.File("panels.json")), new RelayHub(new RelayPolicy(null)), control, runner);
        static JsonElement Msg(string json) => JsonDocument.Parse(json).RootElement;
        var forLead = (await mcp.HandleAsync("lead", Msg("""{ "jsonrpc": "2.0", "id": 1, "method": "tools/list" }""")))!.ToJsonString();
        var forSolo = (await mcp.HandleAsync("solo", Msg("""{ "jsonrpc": "2.0", "id": 1, "method": "tools/list" }""")))!.ToJsonString();
        foreach (var tool in new[] { "team_status", "team_run", "team_ask", "team_wait", "team_retry" })
        {
            Assert.Contains($"\"{tool}\"", forLead);
            Assert.DoesNotContain($"\"{tool}\"", forSolo);
        }
        Assert.Contains("start_session", forSolo);   // a session without a team is as before

        var status = (await mcp.HandleAsync("lead", Msg("""{ "jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": { "name": "team_status", "arguments": {} } }""")))!.ToJsonString();
        Assert.Contains("Codex", status);
        var refused = (await mcp.HandleAsync("solo", Msg("""{ "jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": { "name": "team_status", "arguments": {} } }""")))!;
        Assert.True(refused["result"]!["isError"]!.GetValue<bool>());
    }

    // ---------------------------------------------------------------- review each other's changes

    [Fact]
    public async Task Two_agents_the_reviewer_runs_its_own_agent_and_gets_the_changes_as_a_snapshot()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));
        changes.Version = 2;   // the lead made its change

        await runner.RunAsync("lead", "Add a retry to the webhook sender", "Changed Sender.cs; added SenderTests.cs");
        var text = await Finish();

        var codex = StartedAs("codex");   // Codex, not a second copy of the lead
        Assert.Equal(@"D:\repo", codex.Directory);   // in the lead's folder: its uncommitted work is there
        Assert.Contains("Add a retry to the webhook sender", codex.Prompt);
        Assert.Contains("git diff snapshot001aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa snapshot002aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", codex.Prompt);   // from where the task began, to now
        Assert.Contains("A notes.txt (new file)", codex.Prompt);
        Assert.Contains("Do not edit any files", codex.Prompt);
        Assert.Contains("=== Codex (Code reviewer): done", text);
        Assert.Contains("Checkout · Codex (Code reviewer) says: done", text);   // its findings, back in the lead's session
        Assert.Contains("covering snapshot snapshot0", text);
        Assert.Contains("for the one recheck", text);
    }

    [Fact]
    public async Task The_roles_reversed_work_the_same_way_with_the_other_agent_leading()
    {
        var team = Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("claude", TeamRoles.Reviewer)).Build("lead", "codex");
        await runner.CreateAsync(team, @"D:\repo");

        await runner.RunAsync("lead", "Fix the flaky test", "Changed the timeout");
        var text = await Finish();

        Assert.Equal(["Codex", "Claude"], team.Members.Select(m => m.Name));
        Assert.Equal("claude", host.Started.Single().Command);
        Assert.Contains("=== Claude (Code reviewer): done", text);
    }

    [Fact]
    public async Task Four_agents_each_run_their_own_configuration_writers_first_then_the_reviewers_on_one_snapshot()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer), ("opencode", TeamRoles.TestWriter), ("grok", TeamRoles.TestReviewer)));
        // The reviewers are held back until both have been asked, which shows they review at the same time.
        var both = new TaskCompletionSource();
        var asked = 0;
        host.Answer = async (name, prompt) =>
        {
            if (name.Contains("OpenCode"))
            {
                Assert.DoesNotContain(host.Started, s => s.Command is "codex" or "grok");   // nobody reviews before the tests are written
                changes.Version = 3;   // the test writer changed files
                return "Added SenderTests.cs";
            }
            if (Interlocked.Increment(ref asked) == 2) both.TrySetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return $"{name}: no findings";
        };
        changes.Version = 2;

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        var text = await Finish();

        Assert.Equal(["codex", "grok", "opencode"], host.Started.Select(s => s.Command).Order());   // the three chosen, none a copy of the lead (claude)
        Assert.Contains("git diff snapshot001aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa snapshot003", StartedAs("codex").Prompt);   // both reviewers: the same snapshot,
        Assert.Contains("git diff snapshot001aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa snapshot003", StartedAs("grok").Prompt);    // taken after the test writer's changes
        Assert.Contains("You are OpenCode, the test writer", StartedAs("opencode").Prompt);
        Assert.Contains("You are Grok, the test reviewer", StartedAs("grok").Prompt);
        foreach (var who in new[] { "=== OpenCode (Test writer): done", "=== Codex (Code reviewer): done", "=== Grok (Test reviewer): done" })
            Assert.Contains(who, text);   // each contribution under its own name
    }

    [Fact]
    public async Task One_review_and_one_recheck_then_the_disagreements_go_to_the_person()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));
        changes.Version = 2;
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        await Finish();
        changes.Version = 3;   // the fixes

        await runner.RunAsync("lead", null, "Fixed the off-by-one; I disagree about the timeout because it's configurable");
        var recheck = await Finish();

        var typed = host.Typed.Single();   // the same session again, not a new one
        Assert.Single(host.Started);
        Assert.Contains("This is the recheck", typed.Text);
        Assert.Contains("I disagree about the timeout", typed.Text);
        Assert.Contains("git diff snapshot002aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa snapshot003", typed.Text);   // only the fixes
        Assert.Contains("That was the recheck", recheck);

        var ex = await Assert.ThrowsAsync<ControlException>(() => runner.RunAsync("lead", null, "once more"));
        Assert.Contains("Report to the person", ex.Message);
        await runner.RunAsync("lead", null, "once more", again: true);   // the person asked for another round
        await Finish();
    }

    // ---------------------------------------------------------------- the other workflows

    [Fact]
    public async Task In_a_sequence_each_waits_for_the_one_before_and_gets_its_output()
    {
        // Codex plans, the lead implements, then Grok reviews and OpenCode verifies.
        await Make(Spec(TeamWorkflows.Sequence, TeamRoles.Lead, 1, ("codex", TeamRoles.Custom), ("grok", TeamRoles.Reviewer), ("opencode", TeamRoles.TestReviewer)) with
        {
            Collaborators = [("codex", TeamRoles.Custom, "Plan the change"), ("grok", TeamRoles.Reviewer, null), ("opencode", TeamRoles.TestReviewer, null)],
        });
        var grokMayAnswer = new TaskCompletionSource();
        host.Answer = async (name, _) =>
        {
            if (name.Contains("Grok")) await grokMayAnswer.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return name.Contains("Codex") ? "PLAN: add a retry loop" : name.Contains("Grok") ? "REVIEW: looks right" : "VERIFIED";
        };

        await runner.RunAsync("lead", "Add a retry", null);
        var turn = await Finish();

        Assert.Equal("codex", host.Started.Single().Command);   // only whoever comes before the lead
        Assert.Contains("PLAN: add a retry loop", turn);
        Assert.Contains("It's your turn now: you are number 2 of 4", turn);
        await Assert.ThrowsAsync<ControlException>(() => runner.RunAsync("lead", null, null));   // its own step comes first

        await runner.RunAsync("lead", null, "IMPLEMENTED: retry loop in Sender.cs");
        await Task.Delay(300);
        Assert.Equal(["codex", "grok"], host.Started.Select(s => s.Command));   // OpenCode waits for Grok's result
        Assert.Contains("IMPLEMENTED: retry loop", StartedAs("grok").Prompt);   // the lead's output, as the one before it
        grokMayAnswer.SetResult();
        var end = await Finish();

        Assert.Contains("REVIEW: looks right", StartedAs("opencode").Prompt);
        Assert.Contains("The last in the sequence has acted", end);
    }

    [Fact]
    public async Task Comparing_approaches_asks_everyone_at_once_to_propose_and_change_nothing()
    {
        await Make(Spec(TeamWorkflows.Compare, TeamRoles.Lead, 0, ("codex", TeamRoles.Implementer), ("grok", TeamRoles.Reviewer)));
        var both = new TaskCompletionSource();
        var asked = 0;
        host.Answer = async (name, _) =>
        {
            if (Interlocked.Increment(ref asked) == 2) both.TrySetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(10));   // each proposes without the other's answer
            return $"{name}: approach";
        };

        await runner.RunAsync("lead", "Speed up the importer", null);
        var text = await Finish();

        Assert.All(host.Started, s => Assert.Contains("Do not edit, create or delete any file", s.Prompt));
        Assert.Equal(2, host.Started.Count);
        Assert.Contains("Don't edit files until they've chosen", text);
        Assert.Contains("no file changed in the lead's folder while the approaches were compared", text);
    }

    [Fact]
    public async Task Comparing_approaches_says_so_when_files_changed_before_the_person_chose()
    {
        await Make(Spec(TeamWorkflows.Compare, TeamRoles.Lead, 0, ("codex", TeamRoles.Implementer)));
        host.Answer = (name, _) => { changes.Version++; return Task.FromResult<string?>("I went ahead and did it"); };

        await runner.RunAsync("lead", "Speed up the importer", null);

        Assert.Contains("files changed in the lead's folder while the approaches were being compared", await Finish());
    }

    [Fact]
    public async Task Parallel_work_gives_each_writer_its_piece_and_a_worktree_of_its_own()
    {
        await Make(Spec(TeamWorkflows.Parallel, TeamRoles.Lead, 0, ("codex", TeamRoles.Implementer), ("grok", TeamRoles.Reviewer)));
        await Assert.ThrowsAsync<ControlException>(() => runner.RunAsync("lead", "Ship the report", null));   // who does what?

        await runner.RunAsync("lead", "Ship the report", null, [("Codex", "Write the CSV export"), ("Grok", "Review the existing PDF export")]);
        var text = await Finish();

        var codex = StartedAs("codex");
        Assert.StartsWith(@"D:\repo-team-", codex.Directory);   // a writer: apart, so writers don't collide
        Assert.Contains("Write the CSV export", codex.Prompt);
        Assert.Contains("worktree of your own", codex.Prompt);
        Assert.Equal(@"D:\repo", StartedAs("grok").Directory);   // a reviewer reads the lead's folder
        Assert.Single(host.Worktrees);
        Assert.Contains("on the branch team/checkout-codex-", text);
        Assert.Contains("bring each one's changes into this folder", text);
    }

    [Fact]
    public async Task Custom_instructions_are_carried_out_by_asking_whoever_they_name()
    {
        var team = await Make(Spec(TeamWorkflows.Custom, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer), ("grok", TeamRoles.TestReviewer)));
        Assert.Contains("Claude asks Codex when unsure.", TeamPrompts.Briefing(team));
        await Assert.ThrowsAsync<ControlException>(() => runner.RunAsync("lead", "anything", null));   // no fixed steps: team_ask

        runner.Ask("lead", ["Test reviewer"], "Is the disputed finding about SenderTests real?");   // by role, when only one has it
        var text = await Finish();

        Assert.Equal("grok", host.Started.Single().Command);
        Assert.Contains("Is the disputed finding about SenderTests real?", host.Started.Single().Prompt);
        Assert.Contains("=== Grok (Test reviewer): done", text);
    }

    // ---------------------------------------------------------------- failures, retries and reopening

    [Fact]
    public async Task A_reviewer_that_fails_is_named_with_its_step_and_retried_alone_on_the_same_snapshot()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer), ("grok", TeamRoles.Reviewer)));
        var grokWorks = false;
        host.Answer = (name, _) => Task.FromResult(name.Contains("Grok") && !grokWorks ? null : $"{name}: one finding");
        changes.Version = 2;

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        var failed = await Finish();

        Assert.Contains("=== Grok (Code reviewer): FAILED — Review of snapshot snapshot0", failed);   // who, and the unfinished step
        Assert.Contains("Its agent stopped before it answered", failed);
        Assert.Contains("Codex (Code reviewer): one finding", failed);   // the completed contribution is kept
        Assert.Contains("team_retry", failed);
        await Assert.ThrowsAsync<ControlException>(() => Task.FromResult(runner.Retry("lead", "Codex")));   // it didn't fail

        grokWorks = true;
        changes.Version = 9;   // the folder has moved on meanwhile
        runner.Retry("lead", null);
        var retried = await Finish();

        Assert.Equal(2, host.Started.Count);   // Codex wasn't started (or asked) again
        var again = host.Typed.Single();
        Assert.Equal(StartedAs("grok").Id, again.Id);
        Assert.Contains("snapshot002", again.Text);   // the snapshot Codex reviewed, not the folder as it is now
        Assert.DoesNotContain("snapshot009", again.Text);
        Assert.Contains("=== Grok (Code reviewer): done", retried);
        Assert.Contains("=== Codex (Code reviewer): done", retried);
    }

    [Fact]
    public async Task A_collaborator_idle_at_a_question_of_its_own_hasnt_finished_it_shows_as_needing_an_answer()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));
        var answered = new TaskCompletionSource();
        host.StartupQuestion = answered.Task;   // Codex asks whether to trust the folder, before it takes the hand-off

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        await Task.Delay(900);   // idle for longer than an answer takes to be read

        Assert.Contains("is under way", await runner.WaitAsync("lead", TimeSpan.FromMilliseconds(50)));   // not failed, and not done
        Assert.Contains("- Codex: Code reviewer, waiting for the person", runner.Status("lead"));
        Assert.Equal("Needs your answer", AppHost.TeamPanel(runner.Store.Get("lead")!)["items"]![2]!["badges"]![0]!["text"]!.GetValue<string>());

        answered.SetResult();   // the person answers it in Codex's session
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    [Fact]
    public async Task A_collaborator_that_never_takes_its_handoff_fails_saying_to_answer_it_in_its_session()
    {
        runner.StartWait = TimeSpan.FromMilliseconds(300);
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));
        host.StartupQuestion = new TaskCompletionSource().Task;

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        var text = await Finish();

        Assert.Contains("=== Codex (Code reviewer): FAILED", text);
        Assert.Contains("It hasn't taken the hand-off", text);
        Assert.Contains("Answer it in its session, then retry", text);
    }

    [Fact]
    public async Task What_a_collaborator_says_on_the_way_isnt_its_answer_the_next_waits_for_it_to_finish()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.TestWriter), ("grok", TeamRoles.Reviewer)));
        host.Interim = "I'll add the tests, then run them.";
        runner.Settle = TimeSpan.FromSeconds(1);   // far longer than between two reads of what it says on the way
        host.Answer = (name, _) =>
        {
            if (name.Contains("Codex")) changes.Version = 5;   // the tests are written only now
            return Task.FromResult<string?>($"{name}: finished");
        };

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        var text = await Finish();

        Assert.Contains("Codex (Test writer): finished", text);
        Assert.DoesNotContain("I'll add the tests", text);
        Assert.Contains("snapshot005", StartedAs("grok").Prompt);   // the reviewer sees the tests, not the folder as it was mid-way
    }

    /// <summary>The hand-off id in a prompt, as a collaborator reads it from the first line.</summary>
    private static string HandoffOf(string prompt) => System.Text.RegularExpressions.Regex.Match(prompt, @"hand-off ([0-9a-f]{8})]").Groups[1].Value;

    private async Task<(string Id, string Name, string Command, string Directory, string Prompt)> Asked(string command)
    {
        for (var i = 0; i < 200 && !host.Started.Any(s => s.Command == command); i++) await Task.Delay(20);
        return StartedAs(command);
    }

    [Fact]
    public async Task An_answer_handed_in_with_team_answer_counts_even_when_its_conversation_cant_be_read()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("agy", TeamRoles.Reviewer), ("codex", TeamRoles.Reviewer)));
        host.Unreadable = true;
        host.List.Add(new ControlSession("solo", "Solo", @"D:other", "p1", null, true, true));
        using var temp = new TempFolder();
        var mcp = new PanelMcp(new PanelStore(temp.File("panels.json")), new RelayHub(new RelayPolicy(null)), control, runner);
        static JsonElement Msg(string json) => JsonDocument.Parse(json).RootElement;
        async Task<System.Text.Json.Nodes.JsonNode> Answer(string session, string handoff, string answer) =>
            (await mcp.HandleAsync(session, Msg(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9, method = "tools/call",
                @params = new { name = "team_answer", arguments = new { handoff, answer } } }))))!["result"]!;

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        var agy = await Asked("agy");
        var codex = await Asked("codex");
        Assert.Contains("team_answer", agy.Prompt);   // the hand-off says how to hand the answer in
        Assert.Contains("\"team_answer\"", (await mcp.HandleAsync(agy.Id, Msg("""{ "jsonrpc": "2.0", "id": 1, "method": "tools/list" }""")))!.ToJsonString());
        Assert.DoesNotContain("\"team_answer\"", (await mcp.HandleAsync("solo", Msg("""{ "jsonrpc": "2.0", "id": 1, "method": "tools/list" }""")))!.ToJsonString());

        // Another session can't answer for it, nor anyone a hand-off that doesn't exist.
        Assert.True((await Answer(codex.Id, HandoffOf(agy.Prompt), "not mine"))["isError"]!.GetValue<bool>());
        Assert.True((await Answer(agy.Id, "0badc0de", "nothing asked"))["isError"]!.GetValue<bool>());

        var handed = await Answer(agy.Id, HandoffOf(agy.Prompt), "Antigravity: no issues found.");
        Assert.False(handed["isError"]!.GetValue<bool>());
        Assert.False((await Answer(codex.Id, $"[LlamaTree team hand-off {HandoffOf(codex.Prompt)}]", "Codex: one finding."))["isError"]!.GetValue<bool>());

        var text = await Finish();
        Assert.Contains("Antigravity: no issues found.", text);
        Assert.Contains("Codex: one finding.", text);
        Assert.DoesNotContain("FAILED", text);
        Assert.True((await Answer(agy.Id, HandoffOf(agy.Prompt), "again"))["isError"]!.GetValue<bool>());   // its answer is already in
    }

    [Fact]
    public async Task A_lead_that_isnt_waiting_is_told_when_a_collaborator_needs_the_person()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));
        var answered = new TaskCompletionSource();
        host.StartupQuestion = answered.Task;   // the step can't end until the person answers Codex

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");   // and the lead ended its turn
        for (var i = 0; i < 400 && !host.Typed.Any(t => t.Id == "lead"); i++) await Task.Delay(50);
        var told = Assert.Single(host.Typed, t => t.Id == "lead");
        Assert.Contains("Codex", told.Text);
        Assert.Contains("waiting for the person", told.Text);
        Assert.Contains("team_wait", told.Text);

        answered.SetResult();
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    [Fact]
    public async Task A_lead_that_wasnt_waiting_is_told_when_its_step_ends_and_one_that_was_isnt()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));

        // The lead ended its turn (it told the person a collaborator needed an answer), and the review then came in.
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        // However slow the machine: it's told once the step has ended and the lead has had its time to ask by itself.
        for (var i = 0; i < 400 && !host.Typed.Any(t => t.Id == "lead"); i++) await Task.Delay(50);
        var told = Assert.Single(host.Typed, t => t.Id == "lead");
        Assert.Contains("team_wait", told.Text);

        // A lead waiting in team_wait has the results already: nothing more is typed into it.
        await runner.RunAsync("lead", null, "Fixed it");
        await Finish();
        await Task.Delay(600);
        Assert.Single(host.Typed, t => t.Id == "lead");
    }

    [Fact]
    public async Task A_rule_against_starting_sessions_and_pausing_agents_both_hold_for_collaborators()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));
        policy.Set(ControlAbility.Spawn, "lead", RelayDecision.Deny);

        await runner.RunAsync("lead", "Add a retry", "done");
        var text = await Finish();

        Assert.Empty(host.Started);
        Assert.Contains("FAILED", text);
        Assert.Contains("Permissions", text);

        policy.Set(ControlAbility.Spawn, "lead", RelayDecision.Allow);
        paused = true;
        runner.Retry("lead", null);
        Assert.Contains("Agents are paused", await Finish());
        Assert.Empty(host.Started);

        paused = false;   // with no rule the person isn't asked: they chose the team themselves
        policy.Set(ControlAbility.Spawn, "lead", RelayDecision.Ask);
        runner.Retry("lead", null);
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    [Fact]
    public async Task A_reopened_session_has_its_team_roles_workflow_and_results_without_running_anything_again()
    {
        using var temp = new TempFolder();
        runner = NewRunner(new TeamStore(temp.File("teams.json")));
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer), ("grok", TeamRoles.TestReviewer)));
        host.Answer = (name, _) => Task.FromResult<string?>($"{name}: two findings");
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        await Finish();
        var started = host.Started.Count;

        // LlamaTree closes and opens again.
        var reopened = NewRunner(new TeamStore(temp.File("teams.json")));
        var status = reopened.Status("lead");

        Assert.Equal(started, host.Started.Count);   // nothing was asked again
        Assert.Empty(host.Typed);
        Assert.Contains("Review each other's changes", status);
        Assert.Contains("- Codex: Code reviewer, done", status);
        Assert.Contains("- Grok: Test reviewer, done", status);
        Assert.Contains("Add a retry", status);
        Assert.Contains("Codex (Code reviewer): two findings", status);
        Assert.Contains("Grok (Test reviewer): two findings", status);
    }

    [Fact]
    public async Task What_was_under_way_when_llamatree_closed_shows_as_failed_and_can_be_retried()
    {
        using var temp = new TempFolder();
        runner = NewRunner(new TeamStore(temp.File("teams.json")));
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));
        var never = new TaskCompletionSource<string?>();
        host.Answer = (_, _) => never.Task;
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        await Task.Delay(300);   // Codex is working

        var reopened = NewRunner(new TeamStore(temp.File("teams.json")));
        Assert.Contains("LlamaTree closed before it finished", reopened.Status("lead"));

        host.Answer = (name, _) => Task.FromResult<string?>($"{name}: fine");
        control.SetStatus(host.Started.Single().Id, SessionControl.Done);   // its session is idle again after the restart
        runner = reopened;
        runner.Retry("lead", null);
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    [Fact]
    public async Task Removing_the_lead_removes_its_team_and_a_removed_collaborator_is_started_afresh()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));
        await runner.RunAsync("lead", "Add a retry", "done");
        await Finish();
        host.Remove(host.Started.Single().Id);
        runner.Keep(["lead"]);

        await runner.RunAsync("lead", "Another task", "done");
        await Finish();
        Assert.Equal(2, host.Started.Count);   // a new session for Codex

        runner.Keep([]);
        Assert.False(runner.IsLead("lead"));
    }

    // ---------------------------------------------------------------- the panel that shows the team

    [Fact]
    public async Task The_team_panel_shows_each_participant_with_its_role_state_and_answer_and_a_retry_for_a_failure()
    {
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer), ("grok", TeamRoles.Reviewer)));
        host.Answer = (name, _) => Task.FromResult(name.Contains("Grok") ? null : "Finding: off by one in Sender.cs:42");
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        await Finish();
        using var temp = new TempFolder();
        var panels = new PanelStore(temp.File("panels.json"));

        var json = runner.Store.Read("lead", AppHost.TeamPanel)!;
        var (panel, _) = panels.Show("lead", JsonDocument.Parse(json.ToJsonString()).RootElement);   // within what a panel may hold

        Assert.Equal("1 failed", panel.Badge!.Text);
        var codex = panel.Items!.Single(i => i.Key == "Codex");
        Assert.Equal(("Code reviewer", "Done"), (codex.Title, codex.Badges!.Single().Text));
        Assert.Contains("off by one", codex.Details);
        var grok = panel.Items!.Single(i => i.Key == "Grok");
        Assert.Equal("Failed", grok.Badges!.Single().Text);
        Assert.Contains("Unfinished: Review of snapshot", grok.Subtitle);
        Assert.Contains("team_retry", grok.Buttons!.Single().Prompt);
        Assert.Equal("Lead", panel.Items!.Single(i => i.Key == "Claude").Badges!.Single().Text);
    }

    // ---------------------------------------------------------------- snapshots, with real Git

    [Fact]
    public async Task A_snapshot_holds_an_uncommitted_edit_and_a_new_file_and_changes_nothing_in_the_repository()
    {
        using var repo = new TempRepo();
        repo.Commit(("src/app.txt", "one\n"));
        var snapshots = new TeamSnapshots();
        var began = await snapshots.SnapshotAsync(repo.Root);
        Assert.Equal(repo.Git("rev-parse", "HEAD").Trim(), began);   // nothing to hold yet: the commit itself

        repo.Write("src/app.txt", "one\ntwo\n");    // an uncommitted edit
        repo.Write("notes/new.txt", "brand new\n");   // a new file git doesn't know
        var before = repo.Snapshot();
        var snapshot = await snapshots.SnapshotAsync(repo.Root);
        Assert.Equal(before, repo.Snapshot());   // HEAD, the index and the files are as they were

        Assert.NotNull(snapshot);
        Assert.NotEqual(began, snapshot);
        // What a reviewer is told to run shows both, though a clean checkout of the branch would show neither.
        var diff = repo.Git("diff", began!, snapshot!);
        Assert.Contains("+two", diff);
        Assert.Contains("+brand new", diff);
        Assert.Equal("brand new\n", repo.Git("show", $"{snapshot}:notes/new.txt"));
        Assert.Equal("A notes/new.txt (new file)\nM src/app.txt",(await snapshots.SummaryAsync(repo.Root, began!, snapshot!)).Replace("\r", ""));
        Assert.DoesNotContain(snapshot!, repo.Git("for-each-ref"));   // no branch or ref is made for it
    }

    [Fact]
    public async Task A_folder_outside_git_has_no_snapshot_and_the_handoff_says_to_read_the_files()
    {
        using var folder = new TempFolder();
        Assert.Null(await new TeamSnapshots().SnapshotAsync(folder.Path));

        changes.Repository = false;
        await Make(Spec(TeamWorkflows.Review, TeamRoles.Lead, 0, ("codex", TeamRoles.Reviewer)));
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        await Finish();

        Assert.Contains("isn't in a Git repository", host.Started.Single().Prompt);
    }
}
