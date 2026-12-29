using System.Text.Json;
using LlamaTree.Panels;
using LlamaTree.Relay;
using LlamaTree.Sessions;

namespace LlamaTree.Tests;

/// <summary>Sessions starting and driving other sessions, and what the person allows of it.</summary>
public class SessionControlTests
{
    private sealed class FakeHost : IControlHost
    {
        public readonly List<ControlSession> List = [];
        public readonly List<(string Id, string Text)> Typed = [];
        public readonly List<(string Id, string Keys)> Keys = [];
        public readonly List<string> Stopped = [];
        public string? Pending, PendingFull, PendingId;

        public IReadOnlyList<ControlSession> Sessions() => [.. List];

        public readonly List<string?> Within = [];

        public readonly List<(string Id, string Prompt, string? Conversation)> Started = [];

        /// <summary>The saved conversations on this computer, by id.</summary>
        public readonly Dictionary<string, FoundConversation> Saved = [];

        /// <summary>Awaited before a session is started (or started again): the start takes a while, as on a server.</summary>
        public Task? Hold;

        /// <summary>A session started again isn't running yet when that returns (the page starts it), as in the app.</summary>
        public bool StartsLater;

        public async Task<string> StartAsync(string parent, string name, string directory, string prompt, string? within, string? conversation = null, string? command = null)
        {
            if (Hold != null) await Hold;
            Within.Add(within);
            var p = List.First(s => s.Id == parent);
            var id = "c" + (List.Count + 1);
            List.Add(new ControlSession(id, name, directory, p.Project, parent, true, true, p.Server, p.Agent, conversation));
            Started.Add((id, prompt, conversation));
            return id;
        }

        public readonly List<(string Parent, string Id, string Prompt, string Within)> Restarted = [];

        /// <summary>The borrowed sessions, with who had started each before (as the app keeps in SessionInfo.Borrowed).</summary>
        private readonly Dictionary<string, string?> lent = [];

        public Task<string> RestartAsync(string parent, string id, string prompt, string within)
        {
            var i = List.FindIndex(s => s.Id == id);
            if (List[i].Running) throw new ControlException("It's running.");
            if (List[i].StartedBy != parent) lent.TryAdd(id, List[i].StartedBy);   // not one it started: borrowed
            List[i] = List[i] with { StartedBy = parent, Running = !StartsLater, Borrowed = lent.ContainsKey(id) };
            Restarted.Add((parent, id, prompt, within));
            return Task.FromResult(List[i].Directory);
        }

        public void Return(string id)
        {
            if (!lent.Remove(id, out var was)) return;
            var i = List.FindIndex(s => s.Id == id);
            List[i] = List[i] with { StartedBy = was, Borrowed = false };
        }

        /// <summary>Its agent quit, or you stopped it: a borrowed one is as it was.</summary>
        public void Exit(string id)
        {
            var i = List.FindIndex(s => s.Id == id);
            List[i] = List[i] with { Running = false };
            Return(id);
        }

        public Task<FoundConversation?> FindConversationAsync(string parent, string id) => Task.FromResult(Saved.GetValueOrDefault(id));

        public Task<string> AddWorktreeAsync(string parent, string branch) => Task.FromResult($@"D:\repo-{branch.Replace('/', '-')}");
        public void TypePrompt(string id, string text) => Typed.Add((id, text));
        public void SendKeys(string id, string keys) => Keys.Add((id, keys));
        public void Stop(string id)
        {
            Stopped.Add(id);
            if (lent.ContainsKey(id)) Exit(id);   // the others stay as the tests left them
        }
        public void Remove(string id) => List.RemoveAll(s => s.Id == id);
        public SessionReport? Report(string id) => new("do it", "done it", Pending, PendingFull, PendingId);
    }

    private readonly FakeHost host = new();
    private readonly ControlPolicy policy = new(null);
    private bool paused;
    private readonly SessionControl control;

    public SessionControlTests()
    {
        host.List.Add(new ControlSession("a", "Lead", @"D:\repo", "p1", null, true, true, Agent: "claude"));
        host.List.Add(new ControlSession("b", "Other", @"D:\repo-other", "p1", null, true, true));
        host.List.Add(new ControlSession("x", "Elsewhere", @"D:\elsewhere", "p2", null, true, true));
        control = new SessionControl(policy, host, () => paused);
    }

    private async Task<string> StartAllowed(string from = "a", string? dir = null)
    {
        policy.Set(ControlAbility.Spawn, from, RelayDecision.Allow);
        return (await control.StartAsync(from, "Helper", "Fix the tests", dir, null)).Id;
    }

    [Fact]
    public async Task An_allowed_session_starts_one_in_its_folder_and_drives_it()
    {
        var id = await StartAllowed();

        var child = host.List.Single(s => s.Id == id);
        Assert.Equal(("a", @"D:\repo", "p1"), (child.StartedBy, child.Directory, child.Project));
        control.SetStatus(id, SessionControl.Working);   // it has worked on its first prompt, and is done
        control.SetStatus(id, SessionControl.Done);
        control.Prompt("a", "Helper", "Now the docs");
        Assert.Equal((id, "Now the docs"), host.Typed.Single());
        Assert.Contains(control.Log(), e => e.Action == "start" && e.Ok);
    }

    [Fact]
    public async Task Not_allowed_refuses_and_starts_nothing()
    {
        policy.Set(ControlAbility.Spawn, ControlPolicy.ProjectPrefix + "p1", RelayDecision.Deny);

        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Helper", "go", null, null));

        Assert.Equal(3, host.List.Count);
        Assert.Contains(control.Log(), e => !e.Ok);
    }

    [Fact]
    public async Task With_no_rule_the_person_is_asked_and_their_answer_can_become_the_rule()
    {
        SpawnRequest? asked = null;
        control.Asked += r => { asked = r; control.AnswerSpawn(r.Id, true, "session"); };

        var (id, _, _, _, _) = await control.StartAsync("a", "Helper", "go", null, null);

        Assert.Equal("Helper", asked!.Name);
        Assert.NotNull(host.List.SingleOrDefault(s => s.Id == id));
        Assert.Equal(RelayDecision.Allow, policy.Decide(ControlAbility.Spawn, "a", "p1").Decision);
        Assert.Empty(control.Pending());
    }

    [Fact]
    public async Task A_no_from_the_person_starts_nothing()
    {
        control.Asked += r => control.AnswerSpawn(r.Id, false, "once");

        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Helper", "go", null, null));

        Assert.Equal(3, host.List.Count);
        Assert.Equal(RelayDecision.Ask, policy.Decide(ControlAbility.Spawn, "a", "p1").Decision);   // once: no rule made
    }

    [Fact]
    public async Task Folders_are_its_own_or_its_projects_or_inside_them_only()
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);

        var (_, dir, _, _, _) = await control.StartAsync("a", "Helper", "go", @"D:\repo-other\", null);   // another session of p1
        Assert.Equal(@"D:\repo-other", dir);
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Helper", "go", @"D:\elsewhere", null));   // p2's
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Helper", "go", @"C:\Windows", null));
        // Not a folder whose name only starts the same, and nothing climbing out.
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Helper", "go", @"D:\repository", null));
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Helper", "go", @"D:\repo\..\elsewhere", null));
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Helper", "go", @"..\elsewhere", null));
        var (_, wt, _, _, _) = await control.StartAsync("a", "Helper", "go", null, "feature/x");
        Assert.Equal(@"D:\repo-feature-x", wt);
    }

    [Fact]
    public async Task Another_computers_sessions_dont_make_a_folder_here_allowed()
    {
        // A server session in the same project says it's in a folder that exists here too: that says nothing about here.
        host.List.Add(new ControlSession("r", "On a server", @"C:\private\other", "p1", null, true, true, "dev@box"));
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Helper", "go", @"C:\private\other", null));
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Helper", "go", @"C:\private\other\x", null));
    }

    [Fact]
    public async Task The_folder_its_allowed_is_passed_on_to_be_checked_where_it_starts()
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        await control.StartAsync("a", "Helper", "go", "web", null);   // inside its own
        await control.StartAsync("a", "Helper", "go", @"D:\repo-other\docs", null);   // inside a project session's
        await control.StartAsync("a", "Helper", "go", null, "feature/y");   // a worktree it made: held to that
        Assert.Equal([@"D:\repo", @"D:\repo-other", @"D:\repo-feature-y"], host.Within);
    }

    // A folder inside its own or a project session's: given in full (either slash), or from its own folder.
    [Theory]
    [InlineData(@"D:\repo\src\api\", @"D:\repo\src\api")]
    [InlineData("D:/repo-other/docs", @"D:\repo-other\docs")]
    [InlineData("web", @"D:\repo\web")]
    [InlineData(@".\web\.", @"D:\repo\web")]
    public async Task A_folder_inside_its_own_or_its_projects_will_do(string given, string expected)
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        Assert.Equal(expected, (await control.StartAsync("a", "Helper", "go", given, null)).Directory);
    }

    // A session on a Linux server, seen from this computer: its paths stay its server's, whatever this computer is.
    [Theory]
    [InlineData("/home/dev/work/docs/", "/home/dev/work/docs")]
    [InlineData("src/api", "/home/dev/work/src/api")]
    [InlineData("/home/dev", null)]
    [InlineData("/home/dev/work/../other", null)]
    public async Task A_server_sessions_folders_are_its_servers_paths(string given, string? expected)
    {
        host.List.Add(new ControlSession("s", "Server lead", "/home/dev/work", "p3", null, true, true));
        policy.Set(ControlAbility.Spawn, "s", RelayDecision.Allow);
        if (expected == null) await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("s", "Helper", "go", given, null));
        else Assert.Equal(expected, (await control.StartAsync("s", "Helper", "go", given, null)).Directory);
    }

    [Fact]
    public async Task A_session_closes_the_sessions_it_started_unless_told_not_to()
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        var child = (await control.StartAsync("a", "Helper", "go", null, null)).Id;
        var other = (await control.StartAsync("a", "Second", "go", null, null)).Id;

        // Not one it didn't start, and not when its rule says no.
        Assert.Throws<ControlException>(() => control.Close("b", child));
        policy.Set(ControlAbility.Close, "a", RelayDecision.Deny);
        Assert.Throws<ControlException>(() => control.Close("a", "Helper"));
        Assert.Contains(host.List, s => s.Id == child);

        // With no rule it may: by name or id, and then it's gone (closing it again finds nothing).
        policy.Set(ControlAbility.Close, "a", RelayDecision.Ask);
        control.Close("a", "Helper");
        control.Close("a", other);
        Assert.DoesNotContain(host.List, s => s.Id == child || s.Id == other);
        Assert.Throws<ControlException>(() => control.Close("a", "Helper"));
        Assert.Contains(control.Log(), e => e.Action == "close" && e.Target == child && e.Ok);
        Assert.Contains(control.Log(), e => e.Action == "close" && !e.Ok);
    }

    [Fact]
    public async Task A_started_session_goes_only_by_its_own_rule_for_starting_more()
    {
        policy.Set(ControlAbility.Spawn, ControlPolicy.Everyone, RelayDecision.Allow);
        var child = (await control.StartAsync("a", "Helper", "go", null, null)).Id;

        Assert.Equal(RelayDecision.Allow, policy.Decide(ControlAbility.Spawn, "b", "p1").Decision);
        Assert.Equal(RelayDecision.Ask, policy.Decide(ControlAbility.Spawn, child, "p1", startedByAnother: true).Decision);
        var asked = false;
        control.Asked += r => { asked = true; control.AnswerSpawn(r.Id, false, "once"); };
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync(child, "Grandchild", "go", null, null));
        Assert.True(asked);
    }

    [Fact]
    public async Task Only_its_own_sessions_can_be_driven()
    {
        await StartAllowed();
        control.SetStatus("b", SessionControl.Done);

        Assert.Throws<ControlException>(() => control.Prompt("a", "Other", "hi"));
        Assert.Throws<ControlException>(() => control.Stop("a", "b"));
        Assert.Throws<ControlException>(() => control.Prompt("b", "Helper", "hi"));   // a's, not b's
        Assert.Empty(host.Typed);
    }

    [Fact]
    public async Task Prompts_wait_for_an_idle_session()
    {
        var id = await StartAllowed();

        control.SetStatus(id, SessionControl.Working);
        Assert.Throws<ControlException>(() => control.Prompt("a", id, "more"));
        control.SetStatus(id, SessionControl.Asking);
        Assert.Throws<ControlException>(() => control.Prompt("a", id, "more"));
        Assert.Empty(host.Typed);
    }

    [Fact]
    public async Task Answering_prompts_is_allowed_by_default_and_can_be_turned_off_per_project()
    {
        var id = await StartAllowed();
        host.Pending = "Edit: src/calc.js";
        control.SetStatus(id, SessionControl.Asking);

        control.Answer("a", id, approve: true);
        Assert.Equal((id, "\r"), host.Keys.Single());

        policy.Set(ControlAbility.Answer, ControlPolicy.ProjectPrefix + "p1", RelayDecision.Deny);
        control.SetStatus(id, SessionControl.Done);
        control.SetStatus(id, SessionControl.Asking);
        Assert.Throws<ControlException>(() => control.Answer("a", id, approve: true));
        Assert.Single(host.Keys);
    }

    [Fact]
    public async Task An_answer_names_the_prompt_that_was_read_and_nothing_is_answered_when_the_session_is_at_another()
    {
        var id = await StartAllowed();
        var start = new string('a', 300);   // two requests alike for longer than the 200 characters shown of one
        var first = SessionControl.PromptId(0, 3, "exec", start + " --target one");
        var second = SessionControl.PromptId(0, 3, "exec", start + " --target two");
        Assert.NotEqual(first, second);
        (host.Pending, host.PendingFull, host.PendingId) = ("exec: " + start[..200] + "…", start + " --target one", first);
        control.SetStatus(id, SessionControl.Asking);

        var shown = control.Describe("a", id);
        Assert.Contains("--target one", shown);   // the request whole, not only its start
        Assert.Contains(first, shown);

        Assert.Contains("Say which prompt", Assert.Throws<ControlException>(() => control.Answer("a", id, approve: true)).Message);
        (host.PendingFull, host.PendingId) = (start + " --target two", second);   // it has come to another prompt meanwhile
        Assert.Contains("another prompt", Assert.Throws<ControlException>(() => control.Answer("a", id, approve: true, prompt: first)).Message);
        Assert.Empty(host.Keys);   // nothing was pressed in its terminal

        control.Answer("a", id, approve: false, prompt: second);
        Assert.Equal((id, "\x1b"), host.Keys.Single());
    }

    [Fact]
    public async Task A_question_asked_as_a_session_starts_is_shown_by_its_screen_and_answered_with_keys_for_that_screen()
    {
        var id = await StartAllowed();
        // Enter here would be "No, exit": the keys are named, not taken to be "yes".
        var trust = " Trust this folder?\n\n C:\\work\\api\n\n > No, exit\n   Yes, I trust this folder\n\n enter to confirm · esc to cancel";
        control.SetStatus(id, SessionControl.Asking, trust);   // no conversation yet: nothing is pending in it

        var shown = control.Describe("a", id);
        var screen = SessionControl.ScreenId(trust);
        Assert.Contains("Yes, I trust this folder", shown);   // what is asked, with its choices
        Assert.Contains(screen, shown);
        Assert.Contains("The answer is the person's", shown);

        Assert.Contains("give the keys", Assert.Throws<ControlException>(() => control.Answer("a", id, approve: true)).Message);
        Assert.Contains("Say which screen", Assert.Throws<ControlException>(() => control.Answer("a", id, true, null, "down enter")).Message);
        Assert.Contains("isn't a key", Assert.Throws<ControlException>(() => control.Answer("a", id, true, screen, "rm -rf")).Message);
        control.SetStatus(id, SessionControl.Asking, trust.Replace("Trust this folder?", "Sign in?"));   // another question meanwhile
        Assert.Contains("shows something else now", Assert.Throws<ControlException>(() => control.Answer("a", id, true, screen, "down enter")).Message);
        Assert.Empty(host.Keys);   // nothing was pressed in its terminal

        control.SetStatus(id, SessionControl.Asking, trust);
        control.Answer("a", id, true, screen, "down enter");
        Assert.Equal((id, "\x1b[B\r"), host.Keys.Single());

        control.SetStatus(id, SessionControl.Working);   // what it showed is forgotten once it no longer asks
        control.SetStatus(id, SessionControl.Asking);
        Assert.Contains("isn't known here", Assert.Throws<ControlException>(() => control.Answer("a", id, true, screen, "enter")).Message);
    }

    [Fact]
    public async Task A_permission_prompt_is_the_persons_to_decide_and_isnt_answered_with_keys()
    {
        var id = await StartAllowed();
        var prompt = SessionControl.PromptId(0, 1, "exec", "git status");
        (host.Pending, host.PendingFull, host.PendingId) = ("exec: git status", "git status", prompt);
        control.SetStatus(id, SessionControl.Asking, " Allow git status?\n > Yes\n   No");

        var shown = control.Describe("a", id);
        Assert.Contains("The decision is the person's", shown);
        Assert.Contains("git status", shown);
        Assert.DoesNotContain("--- screen ---", shown);   // the request itself is known: that's what is shown

        Assert.Contains("not with keys", Assert.Throws<ControlException>(() => control.Answer("a", id, true, prompt, "enter")).Message);
        Assert.Empty(host.Keys);
    }

    [Fact]
    public async Task Answering_needs_a_prompt_to_answer()
    {
        var id = await StartAllowed();
        control.SetStatus(id, SessionControl.Done);

        Assert.Throws<ControlException>(() => control.Answer("a", id, approve: true));
        Assert.Empty(host.Keys);
    }

    [Fact]
    public async Task Waiting_returns_once_it_has_worked_and_stopped()
    {
        var id = await StartAllowed();
        control.SetStatus(id, SessionControl.Working);
        control.SetStatus(id, SessionControl.Done);
        control.Prompt("a", id, "go on");

        var wait = control.WaitAsync("a", id, TimeSpan.FromSeconds(10));
        await Task.Delay(100);
        Assert.False(wait.IsCompleted);   // idle just after the prompt: not done yet
        control.SetStatus(id, SessionControl.Working);
        await Task.Delay(100);
        Assert.False(wait.IsCompleted);
        control.SetStatus(id, SessionControl.Done);

        var text = await wait.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains("idle", text);
        Assert.Contains("done it", text);
    }

    [Fact]
    public async Task Waiting_says_what_a_waiting_session_asks()
    {
        var id = await StartAllowed();
        host.Pending = "Bash: npm test";
        control.SetStatus(id, SessionControl.Asking);

        var text = await control.WaitAsync("a", id, TimeSpan.FromSeconds(5));

        Assert.Contains("Bash: npm test", text);
        Assert.Contains("answer_prompt", text);
    }

    [Fact]
    public async Task There_are_limits_on_how_many_run()
    {
        policy.Set(ControlAbility.Spawn, ControlPolicy.Everyone, RelayDecision.Allow);
        for (var i = 0; i < SessionControl.MaxChildren; i++)
            host.List.Add(new ControlSession("k" + i, "Kid " + i, @"D:\repo", "p1", "a", true, true));

        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "One more", "go", null, null));

        host.List.RemoveAll(s => s.Id == "k0");
        host.List.Add(new ControlSession("k0", "Kid 0", @"D:\repo", "p1", "a", true, Running: false));   // a stopped one doesn't count
        await control.StartAsync("a", "One more", "go", null, null);
    }

    [Fact]
    public async Task A_session_can_start_all_its_helpers_at_once()
    {
        policy.Set(ControlAbility.Spawn, ControlPolicy.Everyone, RelayDecision.Allow);
        for (var i = 0; i < SessionControl.MaxChildren; i++)
            await control.StartAsync("a", "Helper " + i, "go", null, null);

        Assert.Equal(SessionControl.MaxChildren, host.List.Count(s => s.StartedBy == "a"));
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "One more", "go", null, null));
    }

    [Fact]
    public async Task Pausing_agents_stops_everything()
    {
        var id = await StartAllowed();
        control.SetStatus(id, SessionControl.Done);
        paused = true;

        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Helper 2", "go", null, null));
        Assert.Throws<ControlException>(() => control.Prompt("a", id, "hi"));
        Assert.Throws<ControlException>(() => control.Stop("a", id));
        Assert.Empty(host.Typed);
        Assert.Empty(host.Stopped);
    }

    [Theory]
    [InlineData("fine\u001b[201~\u001b[Z")]   // out of the paste, then Shift+Tab (the child's permission mode)
    [InlineData("yes\u0003")]                 // Ctrl+C
    [InlineData("/permissions")]              // the agent's own commands
    [InlineData("!rm -rf src")]               // a shell command, run without asking
    public async Task Prompts_are_plain_text_only(string prompt)
    {
        var id = await StartAllowed();
        control.SetStatus(id, SessionControl.Working);
        control.SetStatus(id, SessionControl.Done);

        Assert.Throws<ControlException>(() => control.Prompt("a", id, prompt));
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Another", prompt, null, null));
        Assert.Empty(host.Typed);
        Assert.Single(host.List, s => s.StartedBy == "a");
    }

    [Fact]
    public async Task A_prompt_waits_until_the_last_one_has_been_taken_up()
    {
        var id = await StartAllowed();
        control.SetStatus(id, SessionControl.Done);   // idle, but hasn't started on its first prompt yet

        Assert.Throws<ControlException>(() => control.Prompt("a", id, "and another thing"));
        Assert.Empty(host.Typed);
    }

    [Theory]
    [InlineData(null)]                                   // not a tool's prompt: trusting the folder, say
    [InlineData("AskUserQuestion: Which database?")]     // a question with choices
    public async Task Only_tool_permission_prompts_can_be_answered(string? pending)
    {
        var id = await StartAllowed();
        host.Pending = pending;
        control.SetStatus(id, SessionControl.Asking);

        Assert.Throws<ControlException>(() => control.Answer("a", id, approve: true));
        Assert.Empty(host.Keys);
    }

    [Fact]
    public async Task One_question_at_a_time_per_session()
    {
        var asked = new TaskCompletionSource<SpawnRequest>();
        control.Asked += r => asked.TrySetResult(r);
        var first = control.StartAsync("a", "One", "go", null, null);
        var r = await asked.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "Two", "go", null, null));

        control.AnswerSpawn(r.Id, false, "once");
        await Assert.ThrowsAsync<ControlException>(() => first);
        Assert.Equal(3, host.List.Count);
    }

    [Fact]
    public void Rules_go_session_then_project_then_everyone()
    {
        Assert.Equal(RelayDecision.Ask, policy.Decide(ControlAbility.Spawn, "a", "p1").Decision);
        Assert.Equal(RelayDecision.Allow, policy.Decide(ControlAbility.Answer, "a", "p1").Decision);
        policy.Set(ControlAbility.Spawn, ControlPolicy.Everyone, RelayDecision.Deny);
        policy.Set(ControlAbility.Spawn, ControlPolicy.ProjectPrefix + "p1", RelayDecision.Allow);
        Assert.Equal(RelayDecision.Allow, policy.Decide(ControlAbility.Spawn, "a", "p1").Decision);
        Assert.Equal(RelayDecision.Deny, policy.Decide(ControlAbility.Spawn, "x", "p2").Decision);
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Deny);
        Assert.Equal(RelayDecision.Deny, policy.Decide(ControlAbility.Spawn, "a", "p1").Decision);

        policy.Keep(["b"], ["p1"]);   // a gone
        Assert.Equal(RelayDecision.Allow, policy.Decide(ControlAbility.Spawn, "a", "p1").Decision);
    }

    private const string Old = "6f1c2a8e-0d4b-4c39-9a51-2b7e8d3f4c10";

    [Fact]
    public async Task A_saved_conversation_is_resumed_in_a_new_session_after_the_person_is_asked()
    {
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo\web", "Fix the login page");
        SpawnRequest? asked = null;
        control.Asked += r => { asked = r; control.AnswerSpawn(r.Id, true, "once"); };

        // No name and no prompt: named after the conversation, and it waits for one.
        var (id, dir, name, _, _) = await control.StartAsync("a", "", "", null, null, Old);

        Assert.Equal((@"D:\repo\web", "Fix the login page"), (dir, name));
        Assert.Equal((id, "", Old), host.Started.Single());
        Assert.Equal((Old, "Fix the login page", ""), (asked!.Conversation, asked.ConversationTitle, asked.Prompt));
        Assert.Contains(control.Log(), e => e.Action == "start" && e.Ok && e.Detail.Contains(Old));
        // Nothing to work on: waiting for it returns at once.
        Assert.Contains("idle", await control.WaitAsync("a", id, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task A_resumed_conversation_can_be_given_a_prompt_and_a_name()
    {
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Fix the login page");
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);

        var (id, _, name, _, _) = await control.StartAsync("a", "Login", "Carry on with the tests", @"D:\repo", null, Old);

        Assert.Equal("Login", name);
        Assert.Equal((id, "Carry on with the tests", Old), host.Started.Single());
    }

    [Fact]
    public async Task Only_a_saved_conversation_of_its_agent_that_no_session_is_in_can_be_resumed()
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        const string codex = "0b9e4f27-5a61-4d0e-8c3a-7f2d1e6b9a44", taken = "a7d3c915-2e48-4b6f-9d07-c51e8f3a2b66";
        host.Saved[codex] = new FoundConversation(codex, "codex", @"D:\repo", "Codex's");
        host.Saved[taken] = new FoundConversation(taken, "claude", @"D:\repo", "Open already");
        host.List.Add(new ControlSession("t", "Taken", @"D:\repo", "p1", null, true, true, Agent: "claude", Conversation: taken));

        var none = await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "", null, null, Old));
        Assert.Contains("no saved conversation", none.Message);
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "", null, null, "not-an-id"));
        var other = await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "", null, null, codex));
        Assert.Contains("codex", other.Message);
        var open = await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "", null, null, taken));
        Assert.Contains("id t, running", open.Message);   // points to the session it's in

        Assert.Empty(host.Started);
    }

    [Fact]
    public async Task A_conversation_a_stopped_session_of_yours_holds_restarts_it_borrowed_until_it_stops()
    {
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo-other", "Fix the login page");
        host.List.Add(new ControlSession("t", "Login work", @"D:\repo-other", "p1", null, true, false, Agent: "claude", Conversation: Old));
        SpawnRequest? asked = null;
        control.Asked += r => { asked = r; control.AnswerSpawn(r.Id, true, "once"); };

        // The name given is ignored: the session keeps its own.
        var (id, dir, name, restarted, borrowed) = await control.StartAsync("a", "Another name", "Carry on with the tests", null, null, Old);

        Assert.Equal(("t", @"D:\repo-other", "Login work", true, true), (id, dir, name, restarted, borrowed));
        Assert.Equal(("t", "Login work", Old), (asked!.Restarts, asked.Name, asked.Conversation));   // the dialog says which session
        Assert.Equal(("a", "t", "Carry on with the tests", @"D:\repo-other"), host.Restarted.Single());
        Assert.Empty(host.Started);   // no second session
        Assert.Contains(control.Log(), e => e.Action == "start" && e.Ok && e.Target == "t" && e.Detail.Contains("borrowed and started again"));
        // While it runs it's the starter's to drive, and only the starter's.
        Assert.True(control.Children("a").Single().Session.Borrowed);
        control.SetStatus("t", SessionControl.Working);
        control.SetStatus("t", SessionControl.Done);
        control.Prompt("a", "Login work", "Now the docs");
        Assert.Equal(("t", "Now the docs"), host.Typed.Single());
        Assert.Throws<ControlException>(() => control.Stop("b", "t"));
        // Stopped, it's yours again, as it was: not the starter's to drive, start or remove.
        Assert.True(control.Stop("a", "t"));
        Assert.Equal((null, false, false), (host.List.Single(s => s.Id == "t").StartedBy, host.List.Single(s => s.Id == "t").Borrowed, host.List.Single(s => s.Id == "t").Running));
        Assert.Empty(control.Children("a"));
        Assert.Throws<ControlException>(() => control.Describe("a", "t"));
        Assert.Throws<ControlException>(() => control.Close("a", "t"));
        Assert.Contains(host.List, s => s.Id == "t");
    }

    [Fact]
    public async Task A_borrowed_session_whose_agent_exits_goes_back_and_can_be_borrowed_again()
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Fix the login page");
        // Its starter is gone: borrowed all the same, and it goes back to that.
        host.List.Add(new ControlSession("t", "Orphan", @"D:\repo", "p1", "gone", true, false, Agent: "claude", Conversation: Old));

        Assert.True((await control.StartAsync("a", "", "", null, null, Old)).Borrowed);
        host.Exit("t");   // /exit in it, or you stopped it

        Assert.Equal(("gone", false), (host.List.Single(s => s.Id == "t").StartedBy, host.List.Single(s => s.Id == "t").Borrowed));
        Assert.Throws<ControlException>(() => control.Prompt("a", "t", "More"));
        Assert.True((await control.StartAsync("a", "", "", null, null, Old)).Borrowed);   // asked for again, it's lent again
        Assert.Equal("a", host.List.Single(s => s.Id == "t").StartedBy);
    }

    [Fact]
    public async Task Closing_a_borrowed_session_stops_it_and_gives_it_back_without_removing_it()
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        policy.Set(ControlAbility.Close, "a", RelayDecision.Deny);   // about removing sessions: this doesn't
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Fix the login page");
        host.List.Add(new ControlSession("t", "Login work", @"D:\repo", "p1", null, true, false, Agent: "claude", Conversation: Old));
        await control.StartAsync("a", "", "go on", null, null, Old);

        Assert.False(control.Close("a", "t"));

        var t = host.List.Single(s => s.Id == "t");   // still there, stopped, yours
        Assert.Equal((null, false, false), (t.StartedBy, t.Borrowed, t.Running));
        Assert.Equal("t", host.Stopped.Single());
        Assert.DoesNotContain(control.Log(), e => e.Action == "close");

        // One that hasn't got to run yet is given back too.
        await control.StartAsync("a", "", "", null, null, Old);
        host.List[^1] = host.List[^1] with { Running = false };
        Assert.False(control.Close("a", "t"));
        Assert.Null(host.List.Single(s => s.Id == "t").StartedBy);
        Assert.Single(host.Stopped);
    }

    [Fact]
    public async Task A_stopped_session_it_started_itself_is_restarted_without_a_prompt_and_stays_its_own()
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        host.Saved[Old] = new FoundConversation(Old, "claude", null, "Fix the login page");   // an agent that doesn't say where
        host.List.Add(new ControlSession("t", "Helper", @"D:\repo", "p1", "a", true, false, Agent: "claude", Conversation: Old));

        var (id, _, _, restarted, borrowed) = await control.StartAsync("a", "", "", null, null, Old);

        Assert.Equal((true, false), (restarted, borrowed));
        Assert.Equal(("a", "t", "", @"D:\repo"), host.Restarted.Single());
        Assert.Contains("idle", await control.WaitAsync("a", id, TimeSpan.FromSeconds(1)));   // nothing to work on
        // Stopped, it's still its helper, and its to remove.
        Assert.False(control.Stop("a", "t"));
        Assert.Equal("a", host.List.Single(s => s.Id == "t").StartedBy);
        Assert.True(control.Close("a", "t"));
        Assert.DoesNotContain(host.List, s => s.Id == "t");
    }

    [Fact]
    public void A_loan_is_saved_with_the_session_and_ends_as_it_was_before()
    {
        using var temp = new TempFolder();
        var yours = new SessionInfo { Name = "Yours", Directory = @"D:\link\repo" };
        var helper = new SessionInfo { Name = "Another's helper", Directory = @"D:\repo", StartedBy = "gone", Within = @"D:\repo" };
        var own = new SessionInfo { Name = "Its own helper", Directory = @"D:\repo", StartedBy = "a", Within = @"D:\repo" };
        foreach (var s in new[] { yours, helper, own })
        {
            s.Lend("a");   // start_session from "a", which then holds it as it does a session it starts
            (s.StartedBy, s.Directory, s.Within) = ("a", @"D:\real\repo", @"D:\real");
            s.Lend("a");   // asked again before it ran: what's kept is still how it was before
        }
        Assert.Null(own.Borrowed);   // one it started itself is its own, as before

        // LlamaTree closes while they're borrowed, and opens again.
        SessionStore.Save(temp.File("sessions.json"), [yours, helper, own]);
        var loaded = SessionStore.Load(temp.File("sessions.json"));
        Assert.Equal(new SessionLoan(null, null, @"D:\link\repo"), loaded[0].Borrowed);
        Assert.Equal([true, true, false], loaded.Select(s => s.GiveBack()));

        Assert.Equal((null, null, @"D:\link\repo", null), (loaded[0].StartedBy, loaded[0].Within, loaded[0].Directory, loaded[0].Borrowed));
        Assert.Equal(("gone", @"D:\repo", @"D:\repo", null), (loaded[1].StartedBy, loaded[1].Within, loaded[1].Directory, loaded[1].Borrowed));
        Assert.Equal(("a", @"D:\real", @"D:\real\repo"), (loaded[2].StartedBy, loaded[2].Within, loaded[2].Directory));
        Assert.False(loaded[0].GiveBack());

        // A session on a server: its folder is the server's to say, so only whose it is goes back.
        var remote = new SessionInfo { Directory = "/srv/repo", Server = "me@box" };
        remote.Lend("a", keepFolder: false);
        (remote.StartedBy, remote.Directory) = ("a", "/srv/real/repo");
        Assert.True(remote.GiveBack());
        Assert.Equal((null, "/srv/real/repo"), (remote.StartedBy, remote.Directory));
    }

    [Fact]
    public async Task A_stopped_session_that_isnt_its_to_take_is_left_alone()
    {
        policy.Set(ControlAbility.Spawn, ControlPolicy.Everyone, RelayDecision.Allow);
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        const string parents = "0b9e4f27-5a61-4d0e-8c3a-7f2d1e6b9a44", away = "d2e8b6a1-4c7f-4e93-b015-9a3c6f2e7d58", orphan = "a7d3c915-2e48-4b6f-9d07-c51e8f3a2b66";
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Another's helper");
        host.Saved[parents] = new FoundConversation(parents, "claude", @"D:\repo", "The lead's");
        host.Saved[away] = new FoundConversation(away, "claude", @"D:\elsewhere", "In another project");
        host.Saved[orphan] = new FoundConversation(orphan, "claude", @"D:\repo", "Its starter is gone");
        host.List.Add(new ControlSession("t", "B's helper", @"D:\repo", "p1", "b", true, false, Agent: "claude", Conversation: Old));
        host.List.Add(new ControlSession("e", "Far", @"D:\elsewhere", "p2", null, true, false, Agent: "claude", Conversation: away));
        host.List.Add(new ControlSession("o", "Orphan", @"D:\repo", "p1", "gone", true, false, Agent: "claude", Conversation: orphan));
        // "a" started "k" (which started "g"), then stopped; neither may take "a" over.
        host.List[0] = host.List[0] with { Running = false, Conversation = parents };
        host.List.Add(new ControlSession("k", "Kid", @"D:\repo", "p1", "a", true, true, Agent: "claude"));
        host.List.Add(new ControlSession("g", "Grandkid", @"D:\repo", "p1", "k", true, true, Agent: "claude"));
        policy.Set(ControlAbility.Spawn, "k", RelayDecision.Allow);
        policy.Set(ControlAbility.Spawn, "g", RelayDecision.Allow);

        var others = await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("k", "", "", null, null, Old));
        Assert.Contains("\"Other\" started", others.Message);   // b's, and b is still there
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("k", "", "", null, null, parents));
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("g", "", "", null, null, parents));
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("k", "", "", null, null, away));   // not a folder it may use
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("k", "", "", @"D:\repo-other", null, orphan));   // nor moved elsewhere
        Assert.Empty(host.Restarted);

        await control.StartAsync("k", "", "", null, null, orphan);   // the session that started it is gone: free to take
        Assert.Equal("o", host.Restarted.Single().Id);
    }

    [Fact]
    public async Task Restarting_a_session_with_other_options_asks_even_when_a_rule_allows()
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Fix the login page");
        host.List.Add(new ControlSession("t", "Skips prompts", @"D:\repo", "p1", null, true, false, Agent: "claude", Conversation: Old, Options: "claude --dangerously-skip-permissions"));
        var asked = 0;
        control.Asked += r => { asked++; control.AnswerSpawn(r.Id, false, "once"); };

        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "go on", null, null, Old));

        Assert.Equal(1, asked);
        Assert.Empty(host.Restarted);
    }

    [Fact]
    public async Task A_held_session_started_while_the_person_is_asked_isnt_started_again()
    {
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Fix the login page");
        host.List.Add(new ControlSession("t", "Login work", @"D:\repo", "p1", null, true, false, Agent: "claude", Conversation: Old));
        control.Asked += r =>
        {
            host.List[^1] = host.List[^1] with { Running = true };   // you started it yourself, then said yes
            control.AnswerSpawn(r.Id, true, "once");
        };

        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "", null, null, Old));

        Assert.Empty(host.Restarted);
        Assert.Null(host.List[^1].StartedBy);
    }

    [Fact]
    public async Task A_resumed_conversation_carries_on_in_its_own_folder_which_must_be_allowed()
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        const string away = "d2e8b6a1-4c7f-4e93-b015-9a3c6f2e7d58";
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo-other", "In a project folder");
        host.Saved[away] = new FoundConversation(away, "claude", @"D:\elsewhere", "In another project");

        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "", @"D:\repo", null, Old));   // not its folder
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "", null, "feature/x", Old));   // nor a worktree
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "", null, null, away));   // p2's
        var (_, dir, _, _, _) = await control.StartAsync("a", "", "", null, null, Old);
        Assert.Equal(@"D:\repo-other", dir);
    }

    [Fact]
    public async Task The_tools_are_offered_and_answer_over_mcp()
    {
        using var temp = new TempFolder();
        var mcp = new PanelMcp(new PanelStore(temp.File("panels.json")), new RelayHub(new RelayPolicy(null)), control);
        static JsonElement Msg(string json) => JsonDocument.Parse(json).RootElement;

        var list = (await mcp.HandleAsync("a", Msg("""{ "jsonrpc": "2.0", "id": 1, "method": "tools/list" }""")))!.ToJsonString();
        foreach (var tool in new[] { "start_session", "send_prompt", "get_session", "wait_for_session", "answer_prompt", "interrupt_session", "stop_session" })
            Assert.Contains($"\"{tool}\"", list);

        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        var reply = (await mcp.HandleAsync("a", Msg("""{ "jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": { "name": "start_session", "arguments": { "name": "Helper", "prompt": "go" } } }""")))!;
        Assert.False(reply["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("Started session", reply.ToJsonString());

        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Fix the login page");
        var resumed = (await mcp.HandleAsync("a", Msg($$"""{ "jsonrpc": "2.0", "id": 4, "method": "tools/call", "params": { "name": "start_session", "arguments": { "conversation": "{{Old}}" } } }""")))!;
        Assert.False(resumed["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("resuming conversation " + Old, resumed.ToJsonString());

        // Stopped, the session that holds it is started again, and the answer says so.
        control.Stop("a", "Fix the login page");
        var held = host.List.FindIndex(s => s.Conversation == Old);
        host.List[held] = host.List[held] with { Running = false };
        var again = (await mcp.HandleAsync("a", Msg($$"""{ "jsonrpc": "2.0", "id": 5, "method": "tools/call", "params": { "name": "start_session", "arguments": { "conversation": "{{Old}}", "prompt": "carry on" } } }""")))!;
        Assert.False(again["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("started again rather than a new one", again.ToJsonString());
        Assert.Contains("to drive again. ", again.ToJsonString());   // its own helper: not borrowed
        Assert.Equal(host.List[held].Id, host.Restarted.Single().Id);

        // A tab of the person's is borrowed, and the answers say so: started, then closed (which only stops it).
        const string yours = "d2e8b6a1-4c7f-4e93-b015-9a3c6f2e7d58";
        host.Saved[yours] = new FoundConversation(yours, "claude", @"D:\repo", "The person's");
        host.List.Add(new ControlSession("y", "Mine", @"D:\repo", "p1", null, true, false, Agent: "claude", Conversation: yours));
        var lent = (await mcp.HandleAsync("a", Msg($$"""{ "jsonrpc": "2.0", "id": 6, "method": "tools/call", "params": { "name": "start_session", "arguments": { "conversation": "{{yours}}" } } }""")))!;
        Assert.Contains("only while it runs", lent.ToJsonString());
        var listed = (await mcp.HandleAsync("a", Msg("""{ "jsonrpc": "2.0", "id": 7, "method": "tools/call", "params": { "name": "list_sessions", "arguments": {} } }""")))!;
        Assert.Contains("borrowed", listed.ToJsonString());
        var closed = (await mcp.HandleAsync("a", Msg("""{ "jsonrpc": "2.0", "id": 8, "method": "tools/call", "params": { "name": "close_session", "arguments": { "session": "y" } } }""")))!;
        Assert.False(closed["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("given back, not removed", closed.ToJsonString());
        Assert.Null(host.List.Single(s => s.Id == "y").StartedBy);

        var refused = (await mcp.HandleAsync("b", Msg("""{ "jsonrpc": "2.0", "id": 3, "method": "tools/call", "params": { "name": "stop_session", "arguments": { "session": "Helper" } } }""")))!;
        Assert.True(refused["result"]!["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_conversation_that_doesnt_say_its_folder_isnt_resumed_in_a_new_session()
    {
        // N-M11: with no folder to check, an allowed session could read back any project's conversation by its id.
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        host.Saved[Old] = new FoundConversation(Old, "claude", null, "Had who knows where");

        var refused = await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "", null, null, Old));
        Assert.Contains("which folder", refused.Message);
        await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a", "", "", @"D:\repo", null, Old));   // nor in a folder it names

        Assert.Empty(host.Started);
    }

    // ---- R2 / L-R4: two resumes of one conversation at once

    [Fact]
    public async Task Two_resumes_of_one_conversation_at_once_start_one_session()
    {
        policy.Set(ControlAbility.Spawn, ControlPolicy.Everyone, RelayDecision.Allow);
        host.List.Add(new ControlSession("a2", "Second lead", @"D:\repo", "p1", null, true, true, Agent: "claude"));
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Fix the login page");
        var hold = new TaskCompletionSource();
        host.Hold = hold.Task;   // the first is still being started (on a server, say) when the second asks

        var first = control.StartAsync("a", "", "", null, null, Old);
        var second = await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a2", "", "", null, null, Old));
        Assert.Contains("being resumed", second.Message);
        hold.SetResult();
        await first;

        Assert.Single(host.Started);
        // Once it's there, the conversation is open in it, and it's free again when that session is gone.
        Assert.Contains("open already", (await Assert.ThrowsAsync<ControlException>(() => control.StartAsync("a2", "", "", null, null, Old))).Message);
        host.List.RemoveAll(s => s.Conversation == Old);
        await control.StartAsync("a2", "", "", null, null, Old);
    }

    [Fact]
    public async Task A_conversation_opened_while_the_person_is_asked_isnt_opened_again()
    {
        host.List.Add(new ControlSession("a2", "Second lead", @"D:\repo", "p1", null, true, true, Agent: "claude"));
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Fix the login page");
        var asked = new List<SpawnRequest>();
        control.Asked += asked.Add;

        // Both found it free, and both are waiting for your answer.
        var first = control.StartAsync("a", "", "", null, null, Old);
        var second = control.StartAsync("a2", "", "", null, null, Old);
        Assert.Equal(2, asked.Count);
        control.AnswerSpawn(asked[0].Id, true, "once");
        await first;
        control.AnswerSpawn(asked[1].Id, true, "once");

        Assert.Contains("opened meanwhile", (await Assert.ThrowsAsync<ControlException>(() => second)).Message);
        Assert.Single(host.Started);
    }

    [Fact]
    public async Task A_stopped_session_borrowed_while_the_person_is_asked_isnt_borrowed_by_a_second()
    {
        host.List.Add(new ControlSession("a2", "Second lead", @"D:\repo", "p1", null, true, true, Agent: "claude"));
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Fix the login page");
        host.List.Add(new ControlSession("t", "Login work", @"D:\repo", "p1", null, true, false, Agent: "claude", Conversation: Old));
        host.StartsLater = true;   // as in the app: held to its borrower at once, running once the page has started it
        var asked = new List<SpawnRequest>();
        control.Asked += asked.Add;

        var first = control.StartAsync("a", "", "", null, null, Old);
        var second = control.StartAsync("a2", "", "", null, null, Old);
        control.AnswerSpawn(asked[0].Id, true, "once");
        Assert.True((await first).Borrowed);
        control.AnswerSpawn(asked[1].Id, true, "once");

        await Assert.ThrowsAsync<ControlException>(() => second);
        Assert.Equal("a", host.Restarted.Single().Parent);
        var t = host.List.Single(s => s.Id == "t");
        Assert.Equal(("a", true), (t.StartedBy, t.Borrowed));   // still the first's, and it still goes back to you
        host.Exit("t");
        Assert.Null(host.List.Single(s => s.Id == "t").StartedBy);
    }

    /// <summary>
    /// A stopped session the agent started itself is as it was once it's started again (whose it is, not borrowed), and
    /// not running until the page has started it: a second start_session must not start it over the first.
    /// </summary>
    [Fact]
    public async Task A_stopped_session_of_its_own_being_started_again_isnt_started_a_second_time()
    {
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        var at = DateTime.UtcNow;
        var timed = new SessionControl(policy, host, () => paused, () => at);
        host.Saved[Old] = new FoundConversation(Old, "claude", @"D:\repo", "Fix the login page");
        host.List.Add(new ControlSession("t", "Login work", @"D:\repo", "p1", "a", true, false, Agent: "claude", Conversation: Old));
        host.StartsLater = true;   // as in the app: running once the page has started it
        void Runs(bool running) { var i = host.List.FindIndex(s => s.Id == "t"); host.List[i] = host.List[i] with { Running = running }; }

        var first = await timed.StartAsync("a", "", "carry on", null, null, Old);
        Assert.Equal((true, false), (first.Restarted, first.Borrowed));
        var second = await Assert.ThrowsAsync<ControlException>(() => timed.StartAsync("a", "", "carry on", null, null, Old));
        Assert.Contains("being started again", second.Message);
        Assert.Single(host.Restarted);

        // Up, it's refused as any running session is; stopped after that, it can be started again.
        Runs(true);
        timed.SetStatus("t", SessionControl.Working);
        Assert.Contains("open already", (await Assert.ThrowsAsync<ControlException>(() => timed.StartAsync("a", "", "", null, null, Old))).Message);
        Runs(false);
        timed.SetStatus("t", SessionControl.Exited);
        await timed.StartAsync("a", "", "", null, null, Old);
        Assert.Equal(2, host.Restarted.Count);

        // A start that never came up doesn't hold it for good.
        await Assert.ThrowsAsync<ControlException>(() => timed.StartAsync("a", "", "", null, null, Old));
        at += SessionControl.FirstStartGrace;
        await timed.StartAsync("a", "", "", null, null, Old);
        Assert.Equal(3, host.Restarted.Count);
    }

    [Fact]
    public void A_session_lent_to_one_isnt_anothers_to_take()
    {
        var yours = new SessionInfo { Name = "Yours", Directory = @"D:\repo" };
        Assert.False(yours.LentToAnother("a"));
        yours.Lend("a");
        yours.StartedBy = "a";

        Assert.False(yours.LentToAnother("a"));   // asked again before it ran
        Assert.True(yours.LentToAnother("a2"));
        yours.GiveBack();
        Assert.False(yours.LentToAnother("a2"));
        // One a session started itself isn't lent: another may borrow it once its starter is gone (see Resumable).
        Assert.False(new SessionInfo { StartedBy = "a" }.LentToAnother("a2"));
    }
}
