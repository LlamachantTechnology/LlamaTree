using System.Collections.Concurrent;
using System.Text.Json;
using LlamaTree.Panels;
using LlamaTree.Relay;
using LlamaTree.Teams;

namespace LlamaTree.Tests;

/// <summary>
/// Workflows and the teams that run them: the saved definitions and their checks; who is asked what and when as a
/// workflow's place moves on (repeats, skipped steps and pauses included), with each participant's own agent; failures
/// and retries; what's kept for a reopened session; and the snapshot reviewers read. The sessions and their agents are
/// test doubles here (a host that answers hand-offs); the snapshots at the end use real Git.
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
                conversations[id] = (prompt, interim);
                Control.SetStatus(id, SessionControl.Done);   // between two steps of its work
                await Task.Delay(60);
                Control.SetStatus(id, SessionControl.Working);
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

        public SessionReport? Report(string id) => !Unreadable && conversations.TryGetValue(id, out var c) ? new SessionReport(c.Prompt, c.Reply, null) : null;
    }

    /// <summary>The lead's folder as a counter: each change to it makes the next snapshot a new one.</summary>
    private sealed class Changes : ITeamChanges
    {
        public int Version = 1;
        public bool Repository = true;
        public Task<string?> SnapshotAsync(string directory) => Task.FromResult(Repository ? $"snapshot{Version:000}aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" : null);
        public Task<string?> HeadAsync(string directory) => Task.FromResult(Repository ? "head0000aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" : null);
        public Task<string> SummaryAsync(string directory, string from, string to) => Task.FromResult("M src/app.cs\nA notes.txt (new file)");
        public Task<TeamChanged?> ChangedAsync(string directory, string from, string to) => Task.FromResult<TeamChanged?>(new(directory, "", []));
        public Task<string?> OnlyAsync(string directory, string from, string to, IReadOnlyCollection<string> files) => Task.FromResult<string?>(from);
    }

    private readonly Host host = new();
    private readonly Changes changes = new();
    private readonly ControlPolicy policy = new(null);
    private bool paused;
    private readonly SessionControl control;
    private TeamRunner runner;

    /// <summary>The agents on this computer, for a role left to "another AI": Codex, Grok and OpenCode beside the lead's Claude.</summary>
    private static readonly string[] Installed = ["claude", "codex", "grok", "opencode"];

    public TeamTests()
    {
        host.List.Add(new ControlSession("lead", "Checkout", @"D:\repo", "p1", null, true, true));
        control = new SessionControl(policy, host, () => paused) { PollEvery = TimeSpan.FromMilliseconds(40) };
        host.Control = control;
        runner = NewRunner(new TeamStore(null));
    }

    private TeamRunner NewRunner(TeamStore store, string? notes = null) => new(store, control, changes, notes)
    {
        ReplyPoll = TimeSpan.FromMilliseconds(20), ReplyWait = TimeSpan.FromMilliseconds(400), MemberTimeout = TimeSpan.FromSeconds(20),
        TellLeadAfter = TimeSpan.FromMilliseconds(150), Settle = TimeSpan.FromMilliseconds(150),
    };

    private static Workflow BuiltIn(string id) => BuiltInWorkflows.All.Single(w => w.Id == id);

    private static WorkflowPart Part(string role, string access = WorkflowPart.Read, bool verdict = false, string what = "Do your part.") =>
        new() { Role = role, Access = access, Verdict = verdict, Do = what };

    private static WorkflowStep Step(string name, params WorkflowPart[] parts) => new() { Id = name.ToLowerInvariant(), Name = name, Parts = [.. parts] };

    /// <summary>A workflow of the test's own: the lead, Codex and Grok as reviewers, and the steps given.</summary>
    private static Workflow Flow(params WorkflowStep[] steps) => new Workflow
    {
        Name = "Test",
        Roles =
        [
            new() { Id = "lead", Title = "Lead developer", Lead = true },
            new() { Id = "a", Title = "Code reviewer", Does = "reviews the changes", Agent = "codex" },
            new() { Id = "b", Title = "Test reviewer", Does = "reviews the tests", Agent = "grok" },
        ],
        Steps = [.. steps],
    };

    private async Task<Team> Make(Workflow workflow, string leadCommand = "claude")
    {
        var team = Team.Build(workflow.Check(), "lead", leadCommand, Installed);
        await runner.CreateAsync(team, @"D:\repo");
        return team;
    }

    private Task<Team> Make(string builtIn, string leadCommand = "claude") => Make(BuiltIn(builtIn).Copy(), leadCommand);

    /// <summary>Waits until the workflow needs the lead or the person (or has ended, or someone failed); everything the lead was told on the way.</summary>
    private async Task<string> Finish()
    {
        var told = new System.Text.StringBuilder();
        for (var i = 0; i < 300; i++)
        {
            var text = await runner.WaitAsync("lead", TimeSpan.FromMilliseconds(100));
            told.AppendLine(text);
            if (!text.Contains("is under way") && !text.Contains("the workflow carries on")) return told.ToString();
        }
        throw new TimeoutException("The workflow never came to a stop.");
    }

    private (string Id, string Name, string Command, string Directory, string Prompt) StartedAs(string command) => host.Started.Single(s => s.Command == command);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    // ---------------------------------------------------------------- workflows as saved things

    [Fact]
    public void The_workflows_that_come_with_llamatree_can_all_run()
    {
        Assert.Equal(["review", "compare", "parallel", "sequence", "tested"], BuiltInWorkflows.All.Select(w => w.Id));
        Assert.All(BuiltInWorkflows.All, w =>
        {
            Assert.True(w.BuiltIn);
            Assert.Single(w.Roles, r => r.Lead);
            w.Copy().Check();   // as the designer would send it back
        });
        var review = BuiltIn("review");
        Assert.Equal(["Write", "Review", "Fix", "Recheck", "Report"], review.Steps.Select(s => s.Name));
        Assert.Equal(("s3", "s4", 1), (review.Loops.Single().From, review.Loops.Single().To, review.Loops.Single().Max));
    }

    [Theory]
    [InlineData("""{ "name": "", "roles": [ { "id": "l", "title": "Lead", "lead": true }, { "id": "a", "title": "Reviewer" } ], "steps": [ { "id": "s", "name": "Go", "parts": [ { "role": "a", "do": "Review", "access": "read" } ] } ] }""")]            // no name
    [InlineData("""{ "name": "W", "roles": [ { "id": "l", "title": "Lead", "lead": true } ], "steps": [ { "id": "s", "name": "Go", "parts": [ { "role": "l", "do": "Write", "access": "write" } ] } ] }""")]                                                 // nobody to collaborate with
    [InlineData("""{ "name": "W", "roles": [ { "id": "l", "title": "Lead" }, { "id": "a", "title": "Reviewer" } ], "steps": [ { "id": "s", "name": "Go", "parts": [ { "role": "a", "do": "Review", "access": "read" } ] } ] }""")]                          // no lead
    [InlineData("""{ "name": "W", "roles": [ { "id": "l", "title": "Lead", "lead": true }, { "id": "a", "title": "Reviewer", "agent": "bash" } ], "steps": [ { "id": "s", "name": "Go", "parts": [ { "role": "a", "do": "Review", "access": "read" } ] } ] }""")]   // not an agent
    [InlineData("""{ "name": "W", "roles": [ { "id": "l", "title": "Lead", "lead": true }, { "id": "a", "title": "Reviewer" } ], "steps": [] }""")]                                                                                                       // no steps
    [InlineData("""{ "name": "W", "roles": [ { "id": "l", "title": "Lead", "lead": true }, { "id": "a", "title": "Reviewer" } ], "steps": [ { "id": "s", "name": "Go", "parts": [ { "role": "nobody", "do": "Review", "access": "read" } ] } ] }""")]     // a part for nobody
    [InlineData("""{ "name": "W", "roles": [ { "id": "l", "title": "Lead", "lead": true }, { "id": "a", "title": "Writer" } ], "steps": [ { "id": "s", "name": "Go", "parts": [ { "role": "l", "do": "Write", "access": "write" }, { "role": "a", "do": "Write", "access": "write" } ] } ] }""")]   // two writers in one folder at once
    [InlineData("""{ "name": "W", "roles": [ { "id": "l", "title": "Lead", "lead": true }, { "id": "a", "title": "Reviewer" } ], "steps": [ { "id": "s", "name": "Go", "parts": [ { "role": "a", "do": "Review", "access": "read" } ] }, { "id": "p", "name": "Stop", "kind": "pause" } ], "loops": [ { "from": "s", "to": "p", "max": 2 } ] }""")]   // a pause inside a repeat
    [InlineData("""[1, 2]""")]
    public void A_workflow_that_cant_run_is_refused_in_words(string json) =>
        Assert.Throws<ArgumentException>(() => Workflow.Read(Json(json)));

    [Fact]
    public void A_designed_workflow_is_saved_listed_after_llamatrees_own_and_back_after_a_restart()
    {
        using var temp = new TempFolder();
        var store = new WorkflowStore(temp.File("workflows.json"));
        var changed = 0;
        store.Changed += () => changed++;

        var saved = store.Save(Workflow.Read(Json("""
            { "name": "Docs pass", "roles": [ { "id": "me", "title": "Lead", "lead": true }, { "id": "ed", "title": "Editor", "agent": "codex --model gpt-5" } ],
              "steps": [ { "id": "edit", "name": "Edit", "parts": [ { "role": "ed", "do": "Tighten the docs.", "access": "apart" } ] } ] }
            """)));
        // A built-in changed in the designer is kept as a copy: LlamaTree's own stays as it is.
        var copy = BuiltIn("review").Copy();
        copy.Steps[0].Parts[0].Do = "Make the change, and write its tests.";
        var kept = store.Save(copy.Check());

        Assert.NotEqual("review", kept.Id);
        Assert.Equal("Write, review, fix 2", kept.Name);   // names tell them apart in the list
        Assert.Equal("Make the change the task asks for. Hand in what you changed (the files), and which checks you ran.", BuiltIn("review").Steps[0].Parts[0].Do);
        Assert.Equal(2, changed);

        var reopened = new WorkflowStore(temp.File("workflows.json"));
        Assert.Equal(["review", "compare", "parallel", "sequence", "tested", saved.Id, kept.Id], reopened.All().Select(w => w.Id));
        var docs = reopened.Get(saved.Id)!;
        Assert.Equal(("codex --model gpt-5", WorkflowPart.Apart), (docs.Roles[1].Agent, docs.Steps[0].Parts[0].Access));

        Assert.False(reopened.Delete("review"));   // LlamaTree's own can't be deleted
        Assert.True(reopened.Delete(saved.Id));
        Assert.Null(new WorkflowStore(temp.File("workflows.json")).Get(saved.Id));
    }

    [Fact]
    public void What_the_designer_sends_is_tidied_its_ids_renumbered_and_its_parts_and_repeats_kept_in_step()
    {
        // As the page's designer sends a new workflow: no id, a participant and a step added (ids of its own making),
        // a part in a worktree, and a repeat over the last two steps.
        var w = Workflow.Read(Json("""
            {"id":"","name":" Docs pass ","about":"","roles":[{"id":"lead","title":"Lead developer","does":"leads the work","lead":true},{"id":"r1","title":"Code reviewer","does":"reviews the changes","agent":"other"},{"id":"r4","title":"Editor","does":"","agent":"other"}],
             "steps":[{"id":"s1","name":"Write","kind":"work","parts":[{"role":"lead","access":"write","changes":true,"do":"Make the change."}]},
                      {"id":"s2","name":"Review","kind":"work","parts":[{"role":"r1","access":"read","changes":true,"verdict":true,"do":"Review it."}]},
                      {"id":"s9","name":"Step 3","kind":"work","parts":[{"role":"r4","access":"apart","changes":true,"do":"Tidy the docs.","verdict":true}]}],
             "loops":[{"from":"s9","to":"s2","max":99}],"minutes":45,"builtIn":true}
            """));

        Assert.Equal(("Docs pass", null, false), (w.Name, w.About, w.BuiltIn));   // never one of LlamaTree's own
        Assert.Equal(["lead", "r1", "r2"], w.Roles.Select(r => r.Id));
        Assert.Null(w.Roles[2].Does);
        Assert.Equal(["s1", "s2", "s3"], w.Steps.Select(s => s.Id));
        Assert.Equal("r2", w.Steps[2].Parts.Single().Role);
        Assert.False(w.Steps[2].Parts.Single().Verdict);   // only a part that reads gives a verdict
        Assert.Equal(("s2", "s3", Workflow.MaxPasses), (w.Loops.Single().From, w.Loops.Single().To, w.Loops.Single().Max));   // the right way round, within the limit
        Assert.Contains("2. Review: Code reviewer", w.Outline(r => r.Title));
        Assert.Contains("Steps 2 to 3 repeat", w.Outline(r => r.Title));
    }

    [Fact]
    public void A_team_takes_the_ais_its_workflow_names_and_another_installed_one_where_it_leaves_that_open()
    {
        // "Another AI" is one that's installed, isn't the lead's, and isn't taken yet; two of one are numbered.
        var team = Team.Build(BuiltIn("tested"), "lead", "claude --model opus", ["claude", "codex"]);
        Assert.Equal(["Claude", "Codex", "Codex 2", "Codex 3"], team.Members.Select(m => m.Name));
        Assert.Equal(["Lead developer", "Test writer", "Code reviewer", "Test reviewer"], team.Members.Select(m => m.Role));
        Assert.Equal("claude --model opus", team.Members[0].Command);

        Assert.Equal(["Codex", "Claude"], Team.Build(BuiltIn("review"), "lead", "codex", ["claude", "codex"]).Members.Select(m => m.Name));   // the other way round
        Assert.Equal(["Claude", "Claude 2"], Team.Build(BuiltIn("review"), "lead", "claude", ["claude"]).Members.Select(m => m.Name));         // nothing else installed

        // One it names that isn't installed is said before anything starts; so is a lead that isn't an agent.
        var named = Flow(Step("Review", Part("a")));
        Assert.Contains("Grok, which isn't installed", Assert.Throws<ArgumentException>(() => Team.Build(named.Check(), "lead", "claude", ["claude", "codex"])).Message);
        Assert.Throws<ArgumentException>(() => Team.Build(BuiltIn("review"), "lead", "bash", Installed));
    }

    [Fact]
    public async Task Every_agent_session_has_the_team_tools_and_one_without_a_workflow_is_told_so()
    {
        var team = await Make("review");
        host.List.Add(new ControlSession("solo", "Solo", @"D:\other", "p1", null, true, true));

        var briefing = TeamPrompts.Briefing(team);
        Assert.Contains("Codex: Code reviewer", briefing);
        Assert.Contains(TeamPrompts.KeepWaiting, briefing);   // told once at the start, and again each time a wait is up
        Assert.Contains("2. Review: Codex (Code reviewer)", briefing);
        Assert.Contains("Steps 3 to 4 repeat", briefing);
        Assert.Contains("team_run", briefing);
        Assert.False(SessionControl.HasControl(briefing, "\n"));   // typed into a terminal
        Assert.True(briefing.Length <= SessionControl.MaxPrompt);
        Assert.Contains("The person's task:\nAdd a retry", TeamPrompts.Briefing(team, "Add a retry"));

        using var temp = new TempFolder();
        JsonElement? drafted = null;
        var mcp = new PanelMcp(new PanelStore(temp.File("panels.json")), new RelayHub(new RelayPolicy(null)), control, runner, (_, w) => drafted = Workflow.Read(w) is { } ok ? w.Clone() : null);
        // A session is given its tools once, as it starts, and a workflow can be started for it at any time after.
        foreach (var session in new[] { "lead", "solo" })
        {
            var tools = (await mcp.HandleAsync(session, Json("""{ "jsonrpc": "2.0", "id": 1, "method": "tools/list" }""")))!.ToJsonString();
            foreach (var tool in new[] { "team_status", "team_run", "team_ask", "team_wait", "team_retry", "team_read", "team_answer", "workflow_design", "start_session" })
                Assert.Contains($"\"{tool}\"", tools);
        }

        var status = (await mcp.HandleAsync("lead", Json("""{ "jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": { "name": "team_status", "arguments": {} } }""")))!.ToJsonString();
        Assert.Contains("Codex", status);
        var refused = (await mcp.HandleAsync("solo", Json("""{ "jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": { "name": "team_status", "arguments": {} } }""")))!;
        Assert.True(refused["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("isn't running a workflow", refused["result"]!["content"]![0]!["text"]!.GetValue<string>());

        // A workflow an agent drafts goes to the person's designer; one that can't run comes back in words.
        var design = """{ "jsonrpc": "2.0", "id": 4, "method": "tools/call", "params": { "name": "workflow_design", "arguments": { "workflow": WORKFLOW } } }""";
        var shown = (await mcp.HandleAsync("solo", Json(design.Replace("WORKFLOW", JsonSerializer.Serialize(BuiltIn("review"), Workflow.Json)))))!;
        Assert.False(shown["result"]!["isError"]!.GetValue<bool>());
        Assert.NotNull(drafted);
        var bad = (await mcp.HandleAsync("solo", Json(design.Replace("WORKFLOW", """{ "name": "Nobody", "roles": [], "steps": [] }"""))))!;
        Assert.True(bad["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("one lead", bad.ToJsonString());
    }

    // ---------------------------------------------------------------- write, review, fix

    [Fact]
    public async Task The_place_is_kept_the_lead_writes_the_reviewer_reads_a_snapshot_then_fix_recheck_and_report()
    {
        await Make("review");
        host.Answer = (name, prompt) => Task.FromResult<string?>(prompt.Contains("This is the recheck") ? "All resolved.\nVerdict: clean" : "Off by one in Sender.cs:42.\nVerdict: findings");

        // The task alone: the first step is the lead's own.
        var first = await runner.RunAsync("lead", "Add a retry to the webhook sender", null);
        Assert.Contains("Your own part now (step 1 of 5, \"Write\")", first);
        Assert.Empty(host.Started);   // nobody is asked before there's something to read
        await Assert.ThrowsAsync<ControlException>(() => runner.RunAsync("lead", null, null));   // its part is handed in with notes

        changes.Version = 2;   // the lead made its change
        Assert.Contains("\"Review\" is under way", await runner.RunAsync("lead", null, "Changed Sender.cs; added SenderTests.cs"));
        var reviewed = await Finish();

        var codex = StartedAs("codex");   // Codex, not a second copy of the lead
        Assert.Equal(@"D:\repo", codex.Directory);   // in the lead's folder: its uncommitted work is there
        Assert.Contains("You are Codex, the code reviewer", codex.Prompt);
        Assert.Contains("Add a retry to the webhook sender", codex.Prompt);
        Assert.Contains("step 2 of 5, \"Review\"", codex.Prompt);
        Assert.Contains("Changed Sender.cs; added SenderTests.cs", codex.Prompt);   // what came before: the lead's part
        Assert.Contains("git diff snapshot001aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa snapshot002aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", codex.Prompt);   // from where the task began, to now
        Assert.Contains("A notes.txt (new file)", codex.Prompt);
        Assert.Contains("Do not edit, create or delete any files", codex.Prompt);
        Assert.Contains("Verdict: clean", codex.Prompt);   // how its answer ends
        Assert.Contains("=== Codex (Code reviewer): done, verdict: findings ===", reviewed);
        Assert.Contains("Off by one in Sender.cs:42.", reviewed);   // its findings, back in the lead's session
        Assert.Contains("covering snapshot snapshot0", reviewed);
        Assert.Contains("Your own part now (step 3 of 5, \"Fix\")", reviewed);

        changes.Version = 3;   // the fixes
        await runner.RunAsync("lead", null, "Fixed the off-by-one; I disagree about the timeout because it's configurable");
        var rechecked = await Finish();

        var typed = host.Typed.Single();   // the same session again, not a new one
        Assert.Single(host.Started);
        Assert.Contains("This is the recheck", typed.Text);
        Assert.Contains("I disagree about the timeout", typed.Text);
        Assert.Contains("git diff snapshot002aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa snapshot003", typed.Text);   // only the fixes
        Assert.Contains("verdict: clean", rechecked);
        Assert.Contains("Your own part now (step 5 of 5, \"Report\")", rechecked);

        Assert.Contains("The workflow is complete", await runner.RunAsync("lead", null, "Reported to the person."));
        await Assert.ThrowsAsync<ControlException>(() => runner.RunAsync("lead", null, "once more"));   // nothing is under way: a new task starts it again
        Assert.Contains("\"Write\"", await runner.RunAsync("lead", "Another task", null));
    }

    [Fact]
    public async Task A_clean_review_skips_the_fix_and_recheck_and_work_already_done_is_handed_in_with_the_task()
    {
        await Make("review");
        host.Answer = (_, _) => Task.FromResult<string?>("Nothing wrong.\nVerdict: clean");

        // The lead had made the change before the workflow was started: the task and its part go in together.
        Assert.Contains("\"Review\" is under way", await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs"));
        var text = await Finish();

        Assert.Contains("weren't needed: the review found nothing to fix", text);
        Assert.Contains("Your own part now (step 5 of 5, \"Report\")", text);
        Assert.Single(host.Started);
        Assert.Empty(host.Typed);
    }

    [Fact]
    public async Task A_workflow_that_says_so_closes_its_collaborators_when_it_finishes_and_starts_them_afresh_for_the_next_task()
    {
        var flow = Flow(Step("Review", Part("a"), Part("b")), Step("Report", Part("lead")));
        flow.CloseWhenDone = true;
        await Make(flow);

        await runner.RunAsync("lead", "Add a retry", null);
        Assert.Contains("Your own part now", await Finish());
        Assert.Equal(3, host.Sessions().Count);   // still there while a step is to come

        var text = await runner.RunAsync("lead", null, "All reported.");
        Assert.Contains("The workflow is complete", text);
        Assert.Contains("sessions were closed", text);
        Assert.Equal("lead", Assert.Single(host.Sessions()).Id);
        Assert.All(runner.Store.All().Single().Collaborators, m => Assert.Null(m.Session));

        await runner.RunAsync("lead", "Another task", null);
        await Finish();
        Assert.Equal(4, host.Started.Count);
    }

    [Fact]
    public async Task A_lead_that_reports_and_stops_without_handing_in_is_reminded_once_so_the_workflow_can_finish()
    {
        var flow = Flow(Step("Review", Part("a")), Step("Report", Part("lead")));
        flow.CloseWhenDone = true;
        await Make(flow);
        runner.RemindLeadAfter = TimeSpan.FromMilliseconds(200);
        control.SetStatus("lead", SessionControl.Working);
        await runner.RunAsync("lead", "Add a retry", null);
        var part = await Finish();
        Assert.Contains("the workflow's last step", part);   // told to hand in first, and report after that

        // Still at work on its report, however long that takes: left alone.
        await Task.Delay(700);
        Assert.DoesNotContain(host.Typed, t => t.Id == "lead");

        // It gives its report to the person and stops: the workflow is still at its last step, its sessions open.
        control.SetStatus("lead", SessionControl.Done);
        for (var i = 0; i < 200 && !host.Typed.Any(t => t.Id == "lead"); i++) await Task.Delay(50);
        Assert.Contains("team_run", Assert.Single(host.Typed, t => t.Id == "lead").Text);
        Assert.Equal(2, host.Sessions().Count);
        for (var i = 0; i < 100 && control.StatusOf("lead") != SessionControl.Done; i++) await Task.Delay(20);

        // Once for a step, even if it's asked where things stand and stays idle.
        runner.Status("lead");
        await Task.Delay(700);
        Assert.Single(host.Typed, t => t.Id == "lead");

        Assert.Contains("The workflow is complete", await runner.RunAsync("lead", null, "Reported."));
        Assert.Equal("lead", Assert.Single(host.Sessions()).Id);
    }

    [Fact]
    public async Task A_lead_that_hands_in_its_part_isnt_reminded()
    {
        await Make(Flow(Step("Review", Part("a")), Step("Report", Part("lead"))));
        runner.RemindLeadAfter = TimeSpan.FromMilliseconds(300);
        control.SetStatus("lead", SessionControl.Working);
        await runner.RunAsync("lead", "Add a retry", null);
        await Finish();
        await runner.RunAsync("lead", null, "Reported.");
        control.SetStatus("lead", SessionControl.Done);
        await Task.Delay(900);
        Assert.DoesNotContain(host.Typed, t => t.Id == "lead");
    }

    [Fact]
    public async Task Sessions_a_finished_workflow_couldnt_close_show_in_the_team_panel_with_the_reason()
    {
        var flow = Flow(Step("Review", Part("a")), Step("Report", Part("lead")));
        flow.CloseWhenDone = true;
        await Make(flow);
        await runner.RunAsync("lead", "Add a retry", null);
        await Finish();
        paused = true;
        await runner.RunAsync("lead", null, "Reported.");
        var workflow = runner.Store.Read("lead", AppHost.TeamPanel)!["items"]![0]!;
        Assert.Equal(["Finished", "Sessions still open"], workflow["badges"]!.AsArray().Select(b => (string?)b!["text"]));
        Assert.Contains("couldn't be closed", (string?)workflow["details"]);
    }

    [Fact]
    public async Task Collaborators_stay_open_when_the_workflow_finishes_unless_it_says_otherwise()
    {
        await Make(Flow(Step("Review", Part("a")), Step("Report", Part("lead"))));
        await runner.RunAsync("lead", "Add a retry", null);
        await Finish();
        Assert.Contains("The workflow is complete", await runner.RunAsync("lead", null, "All reported."));
        Assert.Equal(2, host.Sessions().Count);
    }

    [Fact]
    public async Task A_repeat_goes_round_while_findings_remain_and_no_more_often_than_it_allows()
    {
        var flow = Flow(
            Step("Review", Part("a", verdict: true)),
            Step("Fix", Part("lead", WorkflowPart.Write)),
            Step("Recheck", Part("a", verdict: true)),
            Step("Report", Part("lead")));
        flow.Loops = [new() { From = "fix", To = "recheck", Max = 2 }];
        await Make(flow);
        host.Answer = (_, _) => Task.FromResult<string?>("Still wrong.");   // no verdict given counts as findings

        await runner.RunAsync("lead", "Add a retry", null);
        Assert.Contains("(step 2 of 4, \"Fix\")", await Finish());
        await runner.RunAsync("lead", null, "Fixed, first time");
        var second = await Finish();
        Assert.Contains("(step 2 of 4, \"Fix\" (time 2))", second);   // round again
        await runner.RunAsync("lead", null, "Fixed, second time");
        var end = await Finish();

        Assert.Contains("ran 2 times, as often as the workflow allows, and findings remain", end);
        Assert.Contains("(step 4 of 4, \"Report\")", end);
        Assert.Equal(2, host.Typed.Count(t => t.Id != "lead"));   // the two rechecks, in the reviewer's own session
    }

    [Fact]
    public async Task A_step_is_skipped_when_the_last_review_was_clean_or_when_nothing_has_changed()
    {
        var flow = Flow(
            Step("Review", Part("a", verdict: true)),
            Step("Fix", Part("lead", WorkflowPart.Write)),
            Step("Tests", Part("b")),
            Step("Report", Part("lead")));
        flow.Steps[1].SkipIf = WorkflowStep.IfClean;
        flow.Steps[2].SkipIf = WorkflowStep.IfUnchanged;
        await Make(flow);
        host.Answer = (_, _) => Task.FromResult<string?>("Verdict: clean");

        await runner.RunAsync("lead", "Check the importer", null);
        var text = await Finish();

        Assert.Contains("The step \"Fix\" was skipped: the last review found nothing", text);
        Assert.Contains("The step \"Tests\" was skipped: no file has changed since the task began", text);
        Assert.Contains("(step 4 of 4, \"Report\")", text);
        Assert.Equal("codex", host.Started.Single().Command);   // Grok was never asked
    }

    // ---------------------------------------------------------------- the other workflows that come with LlamaTree

    [Fact]
    public async Task Comparing_approaches_has_everyone_propose_at_once_then_pauses_for_the_person_before_any_file_changes()
    {
        await Make("compare");
        var mayAnswer = new TaskCompletionSource();
        host.Answer = async (name, _) =>
        {
            await mayAnswer.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return $"{name}: approach B";
        };

        var started = await runner.RunAsync("lead", "Speed up the importer", null);
        Assert.Contains("\"Propose\" is under way", started);
        Assert.Contains("Your own part, meanwhile", started);   // the lead proposes too, at the same time
        Assert.Contains("Don't edit, create or delete any files", started);
        Assert.Contains("run nothing that changes the project", (await Asked("codex")).Prompt);

        await runner.RunAsync("lead", null, "Approach A: cache the lookups");   // handed in while Codex still works
        mayAnswer.SetResult();
        var paused = await Finish();

        Assert.Contains("Codex (Second opinion): approach B", paused);
        Assert.Contains("A pause for the person (step 2 of 3, \"You choose\")", paused);
        Assert.Contains("Stop here and wait for them", paused);
        Assert.Equal("Your decision", AppHost.TeamPanel(runner.Store.Get("lead")!)["badge"]!["text"]!.GetValue<string>());
        await Assert.ThrowsAsync<ControlException>(() => runner.RunAsync("lead", null, null));   // nothing moves until they've decided

        Assert.Contains("Your own part now (step 3 of 3, \"Build\")", await runner.RunAsync("lead", null, "They chose approach B"));
    }

    [Fact]
    public async Task A_step_in_which_nobody_was_to_change_a_file_says_so_when_one_changed()
    {
        await Make("compare");
        host.Answer = (_, _) => { changes.Version++; return Task.FromResult<string?>("I went ahead and did it"); };

        await runner.RunAsync("lead", "Speed up the importer", "Approach A");

        Assert.Contains("During the step \"Propose\", in which nobody was to change any file, these changed", await Finish());
    }

    [Fact]
    public async Task Parallel_work_gives_each_its_piece_from_the_lead_and_a_worktree_of_its_own()
    {
        await Make("parallel");
        Assert.Contains("(step 1 of 3, \"Split\")", await runner.RunAsync("lead", "Ship the report", null));

        var working = await runner.RunAsync("lead", null, "Two pieces: CSV for Codex, PDF for me", [("Codex", "Write the CSV export")]);
        Assert.Contains("Your own part, meanwhile (step 2 of 3, \"Work\")", working);
        await runner.RunAsync("lead", null, "PDF export done");
        var text = await Finish();

        var codex = StartedAs("codex");
        Assert.StartsWith(@"D:\repo-team-", codex.Directory);   // apart, so writers don't collide
        Assert.Contains("From Claude, for you in particular:\nWrite the CSV export", codex.Prompt);
        Assert.Contains("worktree of your own", codex.Prompt);
        Assert.Single(host.Worktrees);
        Assert.Contains("on the branch team/checkout-codex-", text);
        Assert.Contains("(step 3 of 3, \"Bring together\")", text);
    }

    [Fact]
    public async Task In_plan_build_review_each_waits_for_the_one_before_and_gets_its_output()
    {
        await Make("sequence");   // Codex plans, the lead builds, Grok reviews
        var grokMayAnswer = new TaskCompletionSource();
        host.Answer = async (name, _) =>
        {
            if (name.Contains("Grok")) await grokMayAnswer.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return name.Contains("Codex") ? "PLAN: add a retry loop" : "REVIEW: looks right\nVerdict: clean";
        };

        await runner.RunAsync("lead", "Add a retry", null);
        var turn = await Finish();

        Assert.Equal("codex", host.Started.Single().Command);   // only whoever comes before the lead
        Assert.Contains("PLAN: add a retry loop", turn);
        Assert.Contains("Your own part now (step 2 of 4, \"Build\")", turn);

        await runner.RunAsync("lead", null, "IMPLEMENTED: retry loop in Sender.cs");
        var grok = await Asked("grok");
        Assert.Contains("What came before (step \"Build\")", grok.Prompt);
        Assert.Contains("IMPLEMENTED: retry loop", grok.Prompt);   // the lead's output, as the one before it
        var waiting = await runner.WaitAsync("lead", TimeSpan.FromMilliseconds(50));
        Assert.Contains("is under way", waiting);
        Assert.Contains("when team_wait says one is still working, call it again", waiting);   // a wait that's up isn't the end of the step
        grokMayAnswer.SetResult();

        var end = await Finish();
        Assert.Contains("REVIEW: looks right", end);
        Assert.Contains("(step 4 of 4, \"Report\")", end);
    }

    [Fact]
    public async Task A_writer_acts_before_the_reviewers_who_then_read_one_snapshot_at_the_same_time_each_with_its_own_ai()
    {
        await Make("tested");   // Codex writes the tests; Grok and OpenCode review
        var both = new TaskCompletionSource();
        var asked = 0;
        host.Answer = async (name, _) =>
        {
            if (name.Contains("Codex"))
            {
                Assert.DoesNotContain(host.Started, s => s.Command is "grok" or "opencode");   // nobody reviews before the tests are written
                changes.Version = 3;   // the test writer changed files
                return "Added SenderTests.cs";
            }
            if (Interlocked.Increment(ref asked) == 2) both.TrySetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(10));   // held back until both have been asked
            return $"{name}: no findings\nVerdict: clean";
        };
        changes.Version = 2;

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        var text = await Finish();

        Assert.Equal(["codex", "grok", "opencode"], host.Started.Select(s => s.Command).Order());   // the three, none a copy of the lead (claude)
        Assert.Contains("git diff snapshot001aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa snapshot003", StartedAs("grok").Prompt);       // both reviewers: the same snapshot,
        Assert.Contains("git diff snapshot001aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa snapshot003", StartedAs("opencode").Prompt);   // taken after the test writer's changes
        Assert.Contains("You are Codex, the test writer", StartedAs("codex").Prompt);
        Assert.Contains("You may change files, in this folder", StartedAs("codex").Prompt);
        Assert.Contains("You are OpenCode, the test reviewer", StartedAs("opencode").Prompt);
        foreach (var who in new[] { "=== Codex (Test writer): done", "=== Grok (Code reviewer): done", "=== OpenCode (Test reviewer): done" })
            Assert.Contains(who, text);   // each contribution under its own name
        Assert.Contains("(step 6 of 6, \"Report\")", text);   // both clean: no fix, no recheck
    }

    [Fact]
    public async Task A_question_of_the_leads_own_goes_to_whoever_it_names_and_leaves_the_workflows_place_alone()
    {
        await Make(Flow(Step("Review", Part("a", verdict: true), Part("b", verdict: true)), Step("Fix", Part("lead", WorkflowPart.Write))));
        await runner.RunAsync("lead", "Add a retry", null);
        Assert.Contains("(step 2 of 2, \"Fix\")", await Finish());

        runner.Ask("lead", ["Test reviewer"], "Is the disputed finding about SenderTests real?");   // by role, when only one has it
        var text = await Finish();

        var asked = host.Typed.Single();
        Assert.Equal(StartedAs("grok").Id, asked.Id);
        Assert.Contains("Claude asks:\nIs the disputed finding about SenderTests real?", asked.Text);
        Assert.Contains("=== Grok (Test reviewer): done", text);
        Assert.Contains("Your own part now (step 2 of 2, \"Fix\")", text);   // still its turn
        Assert.Contains("The workflow is complete", await runner.RunAsync("lead", null, "Fixed"));
    }

    [Fact]
    public async Task What_is_handed_in_is_kept_whole_in_files_and_a_handoff_names_the_file_of_what_it_cuts_short()
    {
        using var temp = new TempFolder();
        runner = NewRunner(new TeamStore(null), temp.File("team-notes"));
        await Make("sequence");
        var plan = "PLAN " + new string('x', 9000) + " END-OF-PLAN";
        host.Answer = (name, _) => Task.FromResult<string?>(name.Contains("Codex") ? plan : "fine\nVerdict: clean");

        await runner.RunAsync("lead", "Add a retry " + new string('y', 3000) + " END-OF-TASK", null);
        var turn = await Finish();

        var folder = Path.Combine(temp.File("team-notes"), "lead");
        Assert.Contains("END-OF-TASK", File.ReadAllText(Path.Combine(folder, "000-task.md")));
        var kept = Directory.GetFiles(folder, "*plan-codex.md").Single();
        Assert.Equal(plan, File.ReadAllText(kept));
        Assert.DoesNotContain("END-OF-TASK", StartedAs("codex").Prompt);   // more than a hand-off carries
        Assert.Contains(Path.Combine(folder, "000-task.md"), StartedAs("codex").Prompt);
        Assert.Contains(kept, turn);   // the lead is told where the rest of the plan is

        await runner.RunAsync("lead", null, "Built it");
        Assert.Contains("it's in " + folder, (await Asked("grok")).Prompt);
        runner.Remove("lead");
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task A_team_reads_what_was_cut_short_through_a_tool_and_only_its_own()
    {
        using var temp = new TempFolder();
        runner = NewRunner(new TeamStore(null), temp.File("team-notes"));
        await Make("sequence");
        var plan = "PLAN " + new string('x', TeamRunner.MaxRead) + " END-OF-PLAN";
        host.Answer = (name, _) => Task.FromResult<string?>(name.Contains("Codex") ? plan : "fine\nVerdict: clean");
        var task = "Add a retry " + new string('y', 3000) + " END-OF-TASK";
        await runner.RunAsync("lead", task, null);
        var turn = await Finish();
        var codex = StartedAs("codex");
        File.WriteAllText(temp.File("team-notes/other.md"), "another team's");

        // The hand-off sends it to the tool by name, before the file, which some agents ask the person to open.
        Assert.Contains("call the team_read tool with file \"000-task\"", codex.Prompt);
        Assert.Equal(task, runner.Read(codex.Id, "000-task"));
        Assert.Equal(task, runner.Read("lead", "000-task.md"));

        // A long one comes in parts, which make up the whole.
        var name = System.Text.RegularExpressions.Regex.Match(turn, "team_read tool with file \"(\\S*plan-codex)\"").Groups[1].Value;
        var first = runner.Read("lead", name);
        Assert.Contains($"with from {TeamRunner.MaxRead}", first);
        Assert.Equal(plan, first[..TeamRunner.MaxRead] + runner.Read("lead", name, TeamRunner.MaxRead));

        var list = runner.Read(codex.Id, null);
        Assert.Contains("- 000-task", list);
        Assert.Contains("- " + name, list);
        foreach (var outside in new[] { "../other", "..\\other", temp.File("team-notes/other.md"), "other" })
            Assert.Throws<ControlException>(() => runner.Read(codex.Id, outside));
        Assert.Throws<ControlException>(() => runner.Read("stranger", "000-task"));   // not in the team
    }

    // ---------------------------------------------------------------- failures, retries and reopening

    [Fact]
    public async Task A_reviewer_that_fails_is_named_with_its_step_and_retried_alone_on_the_same_snapshot()
    {
        await Make(Flow(Step("Review", Part("a", verdict: true), Part("b", verdict: true)), Step("Report", Part("lead"))));
        var grokWorks = false;
        host.Answer = (name, _) => Task.FromResult(name.Contains("Grok") && !grokWorks ? null : $"{name}: one finding");
        changes.Version = 2;

        await runner.RunAsync("lead", "Add a retry", null);
        var failed = await Finish();

        Assert.Contains("=== Grok (Test reviewer): FAILED — Review, snapshot snapshot0", failed);   // who, and the unfinished step
        Assert.Contains("Its agent stopped before it answered", failed);
        Assert.Contains("Codex (Code reviewer): one finding", failed);   // the completed contribution is kept
        Assert.Contains("team_retry", failed);
        Assert.Throws<ControlException>(() => runner.Retry("lead", "Codex"));   // it didn't fail
        await Assert.ThrowsAsync<ControlException>(() => runner.RunAsync("lead", null, "carry on"));

        grokWorks = true;
        changes.Version = 9;   // the folder has moved on meanwhile
        runner.Retry("lead", null);
        var retried = await Finish();

        Assert.Equal(2, host.Started.Count);   // Codex wasn't started (or asked) again
        var again = host.Typed.Single();
        Assert.Equal(StartedAs("grok").Id, again.Id);
        Assert.Contains("snapshot002", again.Text);   // the snapshot Codex reviewed, not the folder as it is now
        Assert.DoesNotContain("snapshot009", again.Text);
        Assert.Contains("=== Grok (Test reviewer): done", retried);
        Assert.Contains("(step 2 of 2, \"Report\")", retried);
    }

    [Fact]
    public async Task A_collaborator_idle_at_a_question_of_its_own_hasnt_finished_it_shows_as_needing_an_answer()
    {
        await Make("review");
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
        await Make("review");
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
        // The agent looks idle for 60 ms on its way: well under how long it must stay idle to count as done, however slow the machine.
        runner.Settle = TimeSpan.FromSeconds(1.5);
        await Make("tested");
        host.Interim = "I'll add the tests, then run them.";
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
    public async Task An_answer_handed_in_with_team_answer_counts_with_its_verdict_even_when_its_conversation_cant_be_read()
    {
        var flow = Flow(Step("Review", Part("a", verdict: true), Part("b", verdict: true)), Step("Fix", Part("lead", WorkflowPart.Write)), Step("Report", Part("lead")));
        flow.Steps[1].SkipIf = WorkflowStep.IfClean;
        await Make(flow);
        host.Unreadable = true;
        using var temp = new TempFolder();
        var mcp = new PanelMcp(new PanelStore(temp.File("panels.json")), new RelayHub(new RelayPolicy(null)), control, runner);
        async Task<System.Text.Json.Nodes.JsonNode> Answer(string session, string handoff, string answer, string? verdict = null) =>
            (await mcp.HandleAsync(session, Json(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9, method = "tools/call",
                @params = new { name = "team_answer", arguments = new { handoff, answer, verdict } } }))))!["result"]!;

        await runner.RunAsync("lead", "Add a retry", null);
        var codex = await Asked("codex");
        var grok = await Asked("grok");
        Assert.Contains("team_answer", codex.Prompt);   // the hand-off says how to hand the answer in

        // Another session can't answer for it, nor anyone a hand-off that doesn't exist.
        Assert.True((await Answer(grok.Id, HandoffOf(codex.Prompt), "not mine"))["isError"]!.GetValue<bool>());
        Assert.True((await Answer(codex.Id, "0badc0de", "nothing asked"))["isError"]!.GetValue<bool>());

        Assert.False((await Answer(codex.Id, HandoffOf(codex.Prompt), "Codex: no issues found.", "clean"))["isError"]!.GetValue<bool>());
        Assert.False((await Answer(grok.Id, $"[LlamaTree team hand-off {HandoffOf(grok.Prompt)}]", "Grok: nothing either.\nVerdict: clean"))["isError"]!.GetValue<bool>());

        var text = await Finish();
        Assert.Contains("Codex: no issues found.", text);
        Assert.Contains("Grok: nothing either.", text);
        Assert.DoesNotContain("FAILED", text);
        Assert.Contains("The step \"Fix\" was skipped", text);   // both verdicts counted: one given to the tool, one in the answer's last line
        Assert.True((await Answer(codex.Id, HandoffOf(codex.Prompt), "again"))["isError"]!.GetValue<bool>());   // its answer is already in
    }

    [Fact]
    public async Task A_lead_that_isnt_waiting_is_told_when_a_collaborator_needs_the_person()
    {
        await Make("review");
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
    public async Task A_lead_that_wasnt_waiting_is_told_when_its_collaborators_are_done_and_one_that_was_isnt()
    {
        await Make("review");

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
        await Make("review");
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

        paused = false;   // with no rule the person isn't asked: they chose the workflow themselves
        policy.Set(ControlAbility.Spawn, "lead", RelayDecision.Ask);
        runner.Retry("lead", null);
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    [Fact]
    public async Task A_reopened_session_has_its_workflow_its_place_and_its_results_without_running_anything_again()
    {
        using var temp = new TempFolder();
        runner = NewRunner(new TeamStore(temp.File("teams.json")));
        await Make("review");
        host.Answer = (name, _) => Task.FromResult<string?>($"{name}: two findings");
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        await Finish();   // reviewed: the lead's fix is awaited
        var started = host.Started.Count;

        // LlamaTree closes and opens again.
        var reopened = NewRunner(new TeamStore(temp.File("teams.json")));
        var status = reopened.Status("lead");

        Assert.Equal(started, host.Started.Count);   // nothing was asked again
        Assert.Empty(host.Typed);
        Assert.Contains("the workflow \"Write, review, fix\"", status);
        Assert.Contains("- Codex: Code reviewer, done", status);
        Assert.Contains("Add a retry", status);
        Assert.Contains("Codex (Code reviewer): two findings", status);
        Assert.Contains("Your own part now (step 3 of 5, \"Fix\")", status);   // where it was

        runner = reopened;
        await runner.RunAsync("lead", null, "Fixed both");   // and it carries on from there
        await Finish();
        Assert.Contains("This is the recheck", host.Typed.Single(t => t.Id != "lead").Text);
    }

    [Fact]
    public async Task What_was_under_way_when_llamatree_closed_shows_as_failed_and_can_be_retried()
    {
        using var temp = new TempFolder();
        runner = NewRunner(new TeamStore(temp.File("teams.json")));
        await Make("review");
        var never = new TaskCompletionSource<string?>();
        var working = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Answer = (_, _) => { working.TrySetResult(); return never.Task; };
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        await working.Task.WaitAsync(TimeSpan.FromSeconds(20));   // Codex has taken its prompt, however slow the computer is

        var reopened = NewRunner(new TeamStore(temp.File("teams.json")));
        Assert.Contains("LlamaTree closed before it finished", reopened.Status("lead"));

        host.Answer = (name, _) => Task.FromResult<string?>($"{name}: fine");
        control.SetStatus(host.Started.Single().Id, SessionControl.Done);   // its session is idle again after the restart
        runner = reopened;
        runner.Retry("lead", null);
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    [Fact]
    public async Task A_retry_of_a_collaborator_still_at_work_or_at_a_prompt_changes_nothing_until_its_session_is_idle()
    {
        await Make("review");
        var late = new TaskCompletionSource<string?>();
        host.Answer = (_, _) => late.Task;
        runner.MemberTimeout = TimeSpan.FromMilliseconds(400);
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        Assert.Contains("=== Codex (Code reviewer): FAILED", await Finish());   // out of time, its session still working
        var codex = host.Started.Single().Id;

        var working = Assert.Throws<ControlException>(() => runner.Retry("lead", null));
        Assert.Contains("still working", working.Message);
        Assert.Contains("Nothing was changed", working.Message);
        Assert.Contains("=== Codex (Code reviewer): FAILED", runner.Status("lead"));   // the failure is as it was
        Assert.DoesNotContain(host.Typed, t => t.Id == codex);

        control.SetStatus(codex, SessionControl.Asking);
        var asking = Assert.Throws<ControlException>(() => runner.Retry("lead", "Codex"));
        Assert.Contains("answer_prompt", asking.Message);
        Assert.Contains("=== Codex (Code reviewer): FAILED", runner.Status("lead"));
        Assert.DoesNotContain(host.Typed, t => t.Id == codex);

        // Its prompt answered, it finishes what it was at and is idle: the retry is sent, once.
        control.SetStatus(codex, SessionControl.Working);
        late.SetResult("Codex: late");
        for (var i = 0; i < 200 && control.StatusOf(codex) != SessionControl.Done; i++) await Task.Delay(20);
        host.Answer = (name, _) => Task.FromResult<string?>($"{name}: fine");
        runner.MemberTimeout = TimeSpan.FromSeconds(20);
        runner.Retry("lead", null);
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
        Assert.Single(host.Typed, t => t.Id == codex);
    }

    /// <summary>A collaborator that works, sits at a permission prompt for <paramref name="prompt"/>, then works on to its answer.</summary>
    private void AnswersAfterAPrompt(TimeSpan prompt) => host.Answer = async (name, _) =>
    {
        if (!name.Contains("Codex")) return "noted";   // the lead, told something
        var id = host.Started.Single().Id;
        await Task.Delay(150);
        control.SetStatus(id, SessionControl.Asking);
        await Task.Delay(prompt);
        control.SetStatus(id, SessionControl.Working);
        await Task.Delay(150);
        return $"{name}: fine";
    };

    [Fact]
    public async Task The_time_a_collaborator_sits_at_a_permission_prompt_isnt_counted_against_its_limit()
    {
        await Make("review");
        // Longer at the prompt than its whole limit, and a limit several times the work around the prompt (some 300 ms,
        // and whatever a slow computer adds): only the time at the prompt can be what's over it.
        runner.MemberTimeout = TimeSpan.FromSeconds(3);
        AnswersAfterAPrompt(TimeSpan.FromSeconds(5));

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");

        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    [Fact]
    public async Task A_permission_prompt_nobody_answers_has_a_limit_of_its_own()
    {
        await Make("review");
        runner.PromptWait = TimeSpan.FromMilliseconds(400);
        AnswersAfterAPrompt(TimeSpan.FromMilliseconds(5000));

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        var failed = await Finish();

        Assert.Contains("=== Codex (Code reviewer): FAILED", failed);
        Assert.Contains("permission prompt wasn't answered", failed);
    }

    [Fact]
    public async Task A_lead_that_isnt_waiting_is_told_of_each_permission_prompt_of_one_hand_off()
    {
        await Make("review");
        host.Answer = async (name, _) =>
        {
            if (!name.Contains("Codex")) return "noted";   // the lead, told of a prompt
            var id = host.Started.Single().Id;
            for (var prompt = 0; prompt < 2; prompt++)
            {
                await Task.Delay(150);
                control.SetStatus(id, SessionControl.Asking);
                // Answered once the lead has been told of this one.
                for (var i = 0; i < 400 && host.Typed.Count(t => t.Id == "lead" && t.Text.Contains("waiting for the person")) <= prompt; i++) await Task.Delay(25);
                control.SetStatus(id, SessionControl.Working);
            }
            await Task.Delay(100);
            return $"{name}: fine";
        };

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");   // and the lead ended its turn
        for (var i = 0; i < 600 && control.StatusOf(host.Started.FirstOrDefault().Id ?? "") != SessionControl.Done; i++) await Task.Delay(25);

        Assert.Equal(2, host.Typed.Count(t => t.Id == "lead" && t.Text.Contains("waiting for the person")));
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    [Fact]
    public async Task A_lead_that_has_read_of_a_question_isnt_told_of_it_again()
    {
        await Make("review");
        runner.TellLeadAfter = TimeSpan.FromMilliseconds(1500);   // long enough to read of it first, however slow the computer
        var answer = new TaskCompletionSource();
        host.Answer = async (name, _) =>
        {
            if (!name.Contains("Codex")) return "noted";
            await Task.Delay(150);
            control.SetStatus(host.Started.Single().Id, SessionControl.Asking);
            await answer.Task;
            control.SetStatus(host.Started.Single().Id, SessionControl.Working);
            await Task.Delay(100);
            return $"{name}: fine";
        };

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        var read = "";
        for (var i = 0; i < 400 && !read.Contains("waiting for the person"); i++) { await Task.Delay(25); read = runner.Status("lead"); }
        Assert.Contains("waiting for the person", read);
        runner.Status("lead");   // and once more, the question surely being known by now
        // The lead has it, and is putting it to the person: a notice typed into its session now would land in that.
        await Task.Delay(TimeSpan.FromSeconds(3));
        Assert.DoesNotContain(host.Typed, t => t.Id == "lead" && t.Text.Contains("waiting for the person"));

        answer.SetResult();
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    [Fact]
    public async Task A_lead_asking_the_person_something_gets_no_notice_typed_into_that()
    {
        await Make("review");
        var answer = new TaskCompletionSource();
        host.Answer = async (name, _) =>
        {
            if (!name.Contains("Codex")) return "noted";
            await Task.Delay(150);
            control.SetStatus(host.Started.Single().Id, SessionControl.Asking);
            await answer.Task;
            control.SetStatus(host.Started.Single().Id, SessionControl.Working);
            await Task.Delay(100);
            return $"{name}: fine";
        };

        control.SetStatus("lead", SessionControl.Asking);   // a question of its own is open, with choices
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        await Task.Delay(TimeSpan.FromSeconds(2));   // many times the wait before a notice
        Assert.DoesNotContain(host.Typed, t => t.Id == "lead" && t.Text.Contains("waiting for the person"));

        control.SetStatus("lead", SessionControl.Done);   // answered: now it's told
        for (var i = 0; i < 400 && !host.Typed.Any(t => t.Id == "lead" && t.Text.Contains("waiting for the person")); i++) await Task.Delay(25);
        Assert.Contains(host.Typed, t => t.Id == "lead" && t.Text.Contains("waiting for the person"));

        answer.SetResult();
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    [Fact]
    public async Task A_lead_waiting_in_team_wait_hears_of_a_permission_prompt_at_once()
    {
        await Make("review");
        AnswersAfterAPrompt(TimeSpan.FromSeconds(4));

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var told = await runner.WaitAsync("lead", TimeSpan.FromSeconds(30));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"team_wait returned after {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.Contains("waiting for the person", told);
        Assert.Contains("=== Codex (Code reviewer): done", await Finish());
    }

    /// <summary>Waits until the lead is shown a collaborator's question; what it was told then.</summary>
    private async Task<string> Question()
    {
        for (var i = 0; i < 300; i++)
        {
            var text = await runner.WaitAsync("lead", TimeSpan.FromMilliseconds(100));
            if (text.Contains("--- question ---")) return text;
        }
        throw new TimeoutException("No question came to the lead.");
    }

    [Theory]
    [InlineData(true)]    // handed in with team_answer (question)
    [InlineData(false)]   // said in its reply, by an agent without the tool
    public async Task A_question_handed_in_keeps_the_part_open_until_the_lead_gives_the_persons_answer(bool tool)
    {
        await Make("review");
        host.Answer = (name, prompt) =>
        {
            if (!name.Contains("Codex")) return Task.FromResult<string?>("noted");
            if (prompt.Contains("The answer to your question")) return Task.FromResult<string?>("Codex: reviewed, with spaces");
            if (!tool) return Task.FromResult<string?>("needs_owner_answer:\n  - question: Tabs or spaces?");
            runner.Answer(host.Started.Single().Id, HandoffOf(prompt), null, null, "Tabs or spaces?");
            return Task.FromResult<string?>("I've asked.");
        };

        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        var asked = await Question();

        Assert.Contains("Tabs or spaces?", asked);
        Assert.Contains("team_reply", asked);
        Assert.Contains("is under way", asked);   // the step isn't over, and nothing counts as Codex's answer
        Assert.DoesNotContain("=== Codex (Code reviewer): done", asked);
        await Assert.ThrowsAsync<ControlException>(() => runner.RunAsync("lead", null, "carry on"));
        Assert.Throws<ControlException>(() => runner.Reply("lead", "Codex", " "));   // no answer given

        Assert.Contains("carries on", runner.Reply("lead", null, "Spaces."));
        var done = await Finish();

        Assert.Contains("=== Codex (Code reviewer): done", done);
        Assert.Contains("Codex: reviewed, with spaces", done);
        Assert.DoesNotContain("FAILED", done);
        var reply = Assert.Single(host.Typed, t => t.Id == host.Started.Single().Id);
        Assert.Contains("Spaces.", reply.Text);
        Assert.Throws<ControlException>(() => runner.Reply("lead", null, "Again"));   // nothing waits for one any more
    }

    [Fact]
    public async Task Removing_the_lead_removes_its_team_a_removed_collaborator_is_started_afresh_and_a_workflow_can_be_ended()
    {
        await Make("review");
        await runner.RunAsync("lead", "Add a retry", "done");
        await Finish();
        host.Remove(host.Started.Single().Id);
        runner.Keep(["lead"]);

        await runner.RunAsync("lead", "Another task", "done");
        await Finish();
        Assert.Equal(2, host.Started.Count);   // a new session for Codex

        // Another workflow started for the same session takes the place of the first.
        await Make("sequence");
        Assert.Equal("Plan, build, review", runner.Store.Get("lead")!.Workflow.Name);
        Assert.Equal(Team.Idle, runner.Store.Get("lead")!.Phase);

        Assert.True(runner.Remove("lead"));   // ended by the person: its collaborators' sessions stay
        Assert.False(runner.IsLead("lead"));

        await Make("review");
        runner.Keep([]);
        Assert.False(runner.IsLead("lead"));
    }

    [Fact]
    public async Task A_workflow_started_for_a_session_already_at_work_measures_the_changes_from_the_last_commit()
    {
        var team = Team.Build(BuiltIn("review"), "lead", "claude", Installed);
        changes.Version = 4;   // the session has changed files and not committed them
        await runner.CreateAsync(team, @"D:\repo", fromLastCommit: true);

        await runner.RunAsync("lead", "Review what's here", "The importer rewrite, uncommitted");
        await Finish();

        Assert.Contains("git diff head0000aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa snapshot004", StartedAs("codex").Prompt);   // what it did counts as the change
    }

    // ---------------------------------------------------------------- the panel that shows the team

    [Fact]
    public async Task The_team_panel_shows_the_steps_the_place_and_each_participant_with_a_retry_for_a_failure()
    {
        await Make(Flow(Step("Review", Part("a", verdict: true), Part("b", verdict: true)), Step("Report", Part("lead"))));
        host.Answer = (name, _) => Task.FromResult(name.Contains("Grok") ? null : "Finding: off by one in Sender.cs:42");
        await runner.RunAsync("lead", "Add a retry", null);
        await Finish();
        using var temp = new TempFolder();
        var panels = new PanelStore(temp.File("panels.json"));

        var json = runner.Store.Read("lead", AppHost.TeamPanel)!;
        var (panel, _) = panels.Show("lead", JsonDocument.Parse(json.ToJsonString()).RootElement);   // within what a panel may hold

        Assert.Equal("1 failed", panel.Badge!.Text);
        var workflow = panel.Items!.Single(i => i.Key == "Workflow");
        Assert.Equal("Test", workflow.Title);
        Assert.Contains("Step 1 of 2: stopped", workflow.Subtitle);
        Assert.Contains("▶ **1. Review** — Codex + Grok", workflow.Details);
        Assert.Contains("○ **2. Report** — Claude", workflow.Details);
        var codex = panel.Items!.Single(i => i.Key == "Codex");
        Assert.Equal(("Code reviewer", "Done"), (codex.Title, codex.Badges!.Single().Text));
        Assert.Contains("off by one", codex.Details);
        var grok = panel.Items!.Single(i => i.Key == "Grok");
        Assert.Equal("Failed", grok.Badges!.Single().Text);
        Assert.Contains("Unfinished: Review, snapshot", grok.Subtitle);
        Assert.Contains("team_retry", grok.Buttons!.Single().Prompt);
        Assert.Equal("Lead", panel.Items!.Single(i => i.Key == "Claude").Badges!.Single().Text);
    }

    [Fact]
    public async Task The_team_panel_tells_a_finished_workflow_from_one_between_steps()
    {
        (string? Tab, string? Row) Says()
        {
            var json = runner.Store.Read("lead", AppHost.TeamPanel)!;
            return ((string?)json["badge"]?["text"], (string?)json["items"]![0]!["badges"]![0]!["text"]);
        }
        await Make(Flow(Step("Review", Part("a")), Step("Report", Part("lead"))));
        Assert.Equal((null, "Waiting for a task"), Says());

        await runner.RunAsync("lead", "Add a retry", null);
        await Finish();
        Assert.Equal(("Step 2 of 2", "Under way"), Says());   // nobody is at work, and it isn't over

        await runner.RunAsync("lead", null, "Reported.");
        Assert.Equal(("Finished", "Finished"), Says());

        host.Answer = (_, _) => Task.FromResult<string?>(null);
        await runner.RunAsync("lead", "Another task", null);
        await Finish();
        Assert.Equal(("1 failed", "Stopped"), Says());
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

    /// <summary>A runner over a real repository, whose lead works in <paramref name="folder"/>, with a team whose reviewers are given only its own changes.</summary>
    private async Task Own(string folder, Workflow workflow, TeamStore? store = null)
    {
        host.List[0] = host.List[0] with { Directory = folder };
        runner = new TeamRunner(store ?? new TeamStore(null), control, new TeamSnapshots())
        {
            ReplyPoll = TimeSpan.FromMilliseconds(20), ReplyWait = TimeSpan.FromMilliseconds(400), MemberTimeout = TimeSpan.FromSeconds(20),
            TellLeadAfter = TimeSpan.FromMilliseconds(150), Settle = TimeSpan.FromMilliseconds(150),
        };
        var team = Team.Build(workflow.Check(), "lead", "claude", Installed);
        team.OwnChanges = true;
        await runner.CreateAsync(team, folder);
    }

    /// <summary>The files in the diff a hand-off tells its reader to run.</summary>
    private static string[] Given(TempRepo repo, string prompt)
    {
        var m = System.Text.RegularExpressions.Regex.Match(prompt, "See it with: git diff ([0-9a-f]{40}) ([0-9a-f]{40})");
        return m.Success ? repo.Git("diff", "--name-only", m.Groups[1].Value, m.Groups[2].Value).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
    }

    [Fact]
    public async Task Only_the_sessions_own_changes_are_reviewed_and_a_fixs_files_join_them()
    {
        using var repo = new TempRepo();
        repo.Commit(("src/mine.txt", "one\n"), ("src/fix.txt", "one\n"), ("other.txt", "one\n"));
        await Own(repo.Root, BuiltIn("review").Copy());
        Assert.Contains("only this session's own changes are reviewed", TeamPrompts.Briefing(runner.Store.Get("lead")!));

        repo.Write("src/mine.txt", "one\nmine\n");
        repo.Write("src/new.txt", "new\n");
        repo.Commit(("committed-by-another.txt", "theirs\n"));   // this takes what's there with it, as a careless session's commit does
        repo.Write("other.txt", "one\ntheirs\n");
        repo.Write("theirs.txt", "theirs\n");

        // What it changed has to be said; until it is, nothing is handed in.
        Assert.Contains("with files", (await Assert.ThrowsAsync<ControlException>(() => runner.RunAsync("lead", "Do it", "Did it"))).Message);
        Assert.Null(runner.Store.Get("lead")!.Task);

        host.Answer = (_, _) => Task.FromResult<string?>("Off by one\nVerdict: findings");
        var before = repo.Snapshot();
        var told = await runner.RunAsync("lead", "Do it", "Did it", files: ["src/mine.txt", Path.Combine(repo.Root, "src", "new.txt"), "src/typo.txt"]);
        Assert.Contains("own changes are reviewed: src/mine.txt, src/new.txt.", told);
        Assert.Contains("Git ignores them: src/typo.txt.", told);
        Assert.Contains("left out: committed-by-another.txt, other.txt, theirs.txt.", told);
        await Finish();
        Assert.Equal(before, repo.Snapshot());
        Assert.Equal(["src/mine.txt", "src/new.txt"], Given(repo, host.Started.Single().Prompt));
        Assert.Contains("aren't part of your task", host.Started.Single().Prompt);

        // The recheck has the fix's file too, and the diff since the last one holds just the fix.
        repo.Write("src/fix.txt", "one\nfixed\n");
        repo.Write("theirs.txt", "theirs\nmore\n");
        host.Answer = (_, _) => Task.FromResult<string?>("Good\nVerdict: clean");
        await runner.RunAsync("lead", null, "Fixed it", files: ["src/fix.txt"]);
        await Finish();
        var recheck = host.Typed.Last(t => t.Id != "lead").Text;
        Assert.Equal(["src/fix.txt", "src/mine.txt", "src/new.txt"], Given(repo, recheck));
        var since = System.Text.RegularExpressions.Regex.Match(recheck, @"read before \([0-9a-f]+\): git diff ([0-9a-f]{40}) ([0-9a-f]{40})");
        Assert.Equal("src/fix.txt", repo.Git("diff", "--name-only", since.Groups[1].Value, since.Groups[2].Value).Trim());

        // The panel names both, so a forgotten file shows.
        var row = AppHost.TeamPanel(runner.Store.Get("lead")!)["items"]!.AsArray().Single(i => (string?)i!["key"] == "Reviews")!;
        Assert.Equal("3 files in the review · 3 files changed too, and left out", (string?)row["subtitle"]);
        Assert.Contains("- `theirs.txt`", (string?)row["details"]);

        // The next task starts with no files of its own.
        await runner.RunAsync("lead", null, "Reported");
        await runner.RunAsync("lead", "Another task", null);
        Assert.Empty(runner.Store.Get("lead")!.Files);
    }

    [Fact]
    public async Task A_collaborator_that_changes_files_says_which_and_the_lead_can_leave_one_out_again()
    {
        using var repo = new TempRepo();
        using var temp = new TempFolder();
        repo.Commit(("app/a.txt", "one\n"), ("app/b.txt", "one\n"), ("tests/t.txt", "one\n"));
        var flow = Flow(Step("Write", Part("lead", WorkflowPart.Write)), Step("Test", Part("a", WorkflowPart.Write)), Step("Fix", Part("lead", WorkflowPart.Write)), Step("Review", Part("b")), Step("Report", Part("lead")));
        await Own(Path.Combine(repo.Root, "app"), flow, new TeamStore(temp.File("teams.json")));   // the lead's folder is inside the repository

        repo.Write("app/a.txt", "one\nmine\n");
        repo.Write("app/b.txt", "one\nmine\n");
        repo.Write("other.txt", "theirs\n");
        var refused = "";
        host.Answer = (name, prompt) =>
        {
            if (!name.Contains("Codex")) return Task.FromResult<string?>("Fine");
            repo.Write("tests/t.txt", "one\ntested\n");
            var marker = System.Text.RegularExpressions.Regex.Match(prompt, "hand-off ([0-9a-f]{8})").Groups[1].Value;
            var id = host.Started.Single(s => s.Command == "codex").Id;
            refused = Assert.Throws<ControlException>(() => runner.Answer(id, marker, "Wrote the tests")).Message;
            runner.Answer(id, marker, "Wrote the tests", files: ["../tests/t.txt"]);
            return Task.FromResult<string?>("Wrote the tests");
        };
        await runner.RunAsync("lead", "Do it", "Did it", files: ["."  , "a.txt", "app/b.txt"]);   // named from its folder, or from the top; never the whole folder
        await Finish();
        Assert.Contains("with files", refused);
        Assert.Contains("hand in with files as well", StartedAs("codex").Prompt);

        await runner.RunAsync("lead", null, "Nothing to fix; the person wants b.txt left out", files: [], leaveOut: ["app/b.txt"]);
        await Finish();
        Assert.Equal(["app/a.txt", "tests/t.txt"], Given(repo, StartedAs("grok").Prompt));

        // Kept with the team, so a restart doesn't widen the review.
        var reopened = new TeamStore(temp.File("teams.json")).Get("lead")!;
        Assert.True(reopened.OwnChanges);
        Assert.Contains("../tests/t.txt", reopened.Files);
        Assert.Equal(["app/b.txt"], reopened.LeftOut);
        await runner.RunAsync("lead", null, "Reported");   // a part that only reads needs no files
        Assert.Equal(Team.Finished, runner.Store.Get("lead")!.Phase);
    }

    [Fact]
    public async Task Another_sessions_changes_neither_run_a_step_that_needs_the_teams_nor_count_as_a_readers()
    {
        using var repo = new TempRepo();
        repo.Commit(("a.txt", "one\n"));
        var review = Step("Review", Part("a"));
        var tests = Step("Tests", Part("b"));
        tests.SkipIf = WorkflowStep.IfUnchanged;
        await Own(repo.Root, Flow(Step("Write", Part("lead", WorkflowPart.Write)), review, tests, Step("Report", Part("lead"))));
        host.Answer = (_, _) => { repo.Write("theirs.txt", "theirs\n"); return Task.FromResult<string?>("Fine"); };   // while Codex reads
        await runner.RunAsync("lead", "Do it", "Nothing needed changing", files: []);
        var told = await Finish();

        Assert.Contains("It has no changes", StartedAs("codex").Prompt);
        Assert.DoesNotContain("nobody was to change", told);
        Assert.Contains("\"Tests\" was skipped: no file has changed", told);
        Assert.DoesNotContain(host.Started, s => s.Command == "grok");
    }

    [Fact]
    public async Task A_snapshot_of_some_files_takes_them_as_they_are_whatever_they_are_called_or_became()
    {
        using var repo = new TempRepo();
        repo.Commit(("gone.txt", "x\n"), ("was-file", "x\n"), ("was-folder/in.txt", "x\n"), ("left.txt", "x\n"), (".gitignore", "*.env\n"));
        var snapshots = new TeamSnapshots();
        var began = repo.Git("rev-parse", "HEAD").Trim();
        File.Delete(Path.Combine(repo.Root, "gone.txt"));
        File.Delete(Path.Combine(repo.Root, "was-file"));
        repo.Write("was-file/now.txt", "x\n");
        Directory.Delete(Path.Combine(repo.Root, "was-folder"), true);
        repo.Write("was-folder", "x\n");
        repo.Write("Größe [1] name.txt", "x\n");
        repo.Write("secret.env", "x\n");
        repo.Write("left.txt", "changed\n");

        var whole = (await snapshots.SnapshotAsync(repo.Root))!;
        var changed = (await snapshots.ChangedAsync(repo.Root, began, whole))!;
        var scope = new TeamScope(began, ["gone.txt", "was-file", "was-folder", "Größe [1] name.txt", "secret.env", "*", "..", "../left.txt"], []);
        var (mine, others, missing) = scope.Split(changed, repo.Root);
        Assert.Equal(["left.txt"], others);
        Assert.Equal(["secret.env", "*", "..", "../left.txt"], missing);   // an ignored file stays out, named or not

        var only = (await snapshots.OnlyAsync(repo.Root, began, whole, mine))!;
        Assert.Equal([".gitignore", "Größe [1] name.txt", "left.txt", "was-file/now.txt", "was-folder"],
            (await snapshots.ChangedAsync(repo.Root, TeamSnapshots.EmptyTree, only))!.Files.Order(StringComparer.Ordinal));
        Assert.Equal("x\n", repo.Git("show", $"{only}:left.txt"));   // as the task began, not as another left it
        Assert.Equal(began, await snapshots.OnlyAsync(repo.Root, began, whole, []));
        Assert.Null(await snapshots.OnlyAsync(repo.Root, "nonsense", whole, mine));
    }

    [Fact]
    public async Task A_repository_without_a_commit_can_have_only_some_files_reviewed()
    {
        using var repo = new TempRepo();
        repo.Write("mine.txt", "x\n");
        repo.Write("theirs.txt", "x\n");
        var snapshots = new TeamSnapshots();
        var whole = (await snapshots.SnapshotAsync(repo.Root))!;
        var only = await snapshots.OnlyAsync(repo.Root, TeamSnapshots.EmptyTree, whole, ["mine.txt"]);
        Assert.Equal("mine.txt", repo.Git("ls-tree", "-r", "--name-only", only!).Trim());
    }

    [Fact]
    public async Task A_folder_outside_git_has_no_snapshot_and_the_handoff_says_to_read_the_files()
    {
        using var folder = new TempFolder();
        Assert.Null(await new TeamSnapshots().SnapshotAsync(folder.Path));

        changes.Repository = false;
        await Make("review");
        await runner.RunAsync("lead", "Add a retry", "Changed Sender.cs");
        await Finish();

        Assert.Contains("isn't in a Git repository", host.Started.Single().Prompt);
    }
}
