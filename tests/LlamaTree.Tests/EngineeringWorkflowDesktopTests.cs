using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.EngineeringDecisionTests;

namespace LlamaTree.Tests;

public sealed class EngineeringWorkflowDesktopTests : IDisposable
{
    private readonly TempFolder data = new(), repo = new();
    public void Dispose() { data.Dispose(); repo.Dispose(); }
    private string Preview => Path.Combine(data.Path, EngineeringFeature.FileName);

    [Fact]
    public async Task Every_workflow_window_message_reaches_the_actual_host_preview_gate()
    {
        // Exercise both dispatchers without opening a window or starting any sessions.
        var host = (AppHost)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(AppHost));
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(AppHost).GetField("engineering", flags)!.SetValue(host, new EngineeringRuns(data.Path));
        var dispatch = typeof(AppHost).GetMethod("HandleAsync", flags)!
            .CreateDelegate<Func<string, JsonElement, Task<object?>>>(host);
        var msg = JsonSerializer.SerializeToElement(new { });
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "wwwroot", "engineering-workflows.js"));
        string[] Names(string function) => System.Text.RegularExpressions.Regex.Matches(script,
            @"\b" + function + @"\(\s*['""]([\w.]+)['""]").Select(m => m.Groups[1].Value).Distinct().ToArray();
        var names = Names("call").Where(n => n != "pr.").Concat(Names("inspect").Select(n => "pr." + n)).ToArray();
        Assert.Contains("pr.refresh", names);
        Assert.Contains("pr.checkRepair", names);
        Assert.Contains("pr.assessRepair", names);
        Assert.Contains("app.save", names);
        Assert.Contains("options", names);
        Assert.Null(await dispatch("engineering.pr.noSuchAction", msg));
        var missed = new List<string>();
        foreach (string name in names)
        {
            var error = await Record.ExceptionAsync(() => dispatch("engineering." + name, msg));
            if (error is not ArgumentException { Message: "Enable Engineering Runs and use a bounded request." })
                missed.Add(name + " " + error?.Message);
        }
        Assert.Empty(missed);
    }

    [Fact]
    public void Project_choices_are_independent_opt_ins_and_an_old_window_cannot_replace_them()
    {
        File.WriteAllText(Preview, """{"preview":true,"maxSessions":7,"other":13}""");
        var a = new WorkflowOptions(new(data.Path), repo.Path);
        var b = new WorkflowOptions(new(data.Path), repo.Path);
        var before = a.Get();
        Assert.False(before.Applications || before.PullRequests);
        var apps = a.Set(before, false, true);
        Assert.True(b.Get().Applications);
        Assert.False(apps.PullRequests);
        Assert.Throws<ArgumentException>(() => b.Set(before, true, false));
        var both = b.Set(apps, true, true);
        Assert.True(a.Get().PullRequests && a.Get().Applications);
        Assert.False(a.Set(both, true, false).Applications);
        using var other = new TempFolder();
        Assert.False(new WorkflowOptions(new(data.Path), other.Path).Get().PullRequests);
        Assert.Equal("""{"preview":true,"maxSessions":7,"other":13}""", File.ReadAllText(Preview));
        File.WriteAllText(Preview, """{"preview":false}""");
        Assert.False(a.Get().PullRequests);
        Assert.Throws<ArgumentException>(() => a.Set(a.Get(), true, true));
    }

    [Fact]
    public void Only_a_fresh_single_click_for_the_exact_session_run_and_preview_is_valid()
    {
        var clock = new JournalClock(Journals.T0);
        var clicks = new WorkflowPreviews(clock);
        var run = Finished(1);
        var id = clicks.Keep(run, "approve", "exact", "saved");
        Assert.Throws<ArgumentException>(() => clicks.Take<string>(run, "approve", id, "edited"));
        id = clicks.Keep(run, "approve", "exact", "saved");
        var changed = run.Copy();
        changed.Version++;
        Assert.Throws<ArgumentException>(() => clicks.Take<string>(changed, "approve", id, "exact"));
        id = clicks.Keep(run, "approve", "exact", "saved");
        changed = run.Copy();
        changed.LeadSessionId = "someone";
        Assert.Throws<ArgumentException>(() => clicks.Take<string>(changed, "approve", id, "exact"));
        id = clicks.Keep(run, "approve", "exact", "saved");
        clock.Pass(TimeSpan.FromMinutes(3));
        Assert.Throws<ArgumentException>(() => clicks.Take<string>(run, "approve", id, "exact"));
        id = clicks.Keep(run, "approve", "exact", "saved");
        Assert.Equal("saved", clicks.Take<string>(run, "approve", id, "exact"));
        Assert.Throws<ArgumentException>(() => clicks.Take<string>(run, "approve", id, "exact"));
    }

    [Theory]
    [InlineData("push")]
    [InlineData("createDraft")]
    [InlineData("reply")]
    [InlineData("retry")]
    [InlineData("grant")]
    public void Every_write_needs_the_previewed_person_click_and_preview_off_rejects_even_a_current_click(string action)
    {
        var run = Finished(1);
        var pending = new WorkflowPreviews(TimeProvider.System);
        var shown = new { head = "current", body = "exact text" };
        var control = new WorkflowActions(data.Path, pending);
        JsonElement Click(string id, object what, string actor = "person") =>
            JsonSerializer.SerializeToElement(new { actor, id = run.LeadSessionId, run = run.RunId, version = run.Version, preview = id, action, shown = what });
        Assert.Throws<ArgumentException>(() => control.Show(run, action, shown, "saved"));
        File.WriteAllText(Preview, """{"preview":true}""");
        Assert.Throws<ArgumentException>(() => control.Confirm<string>(run, Click("unknown", shown)));
        var first = control.Show(run, action, shown, "saved");
        Assert.Throws<ArgumentException>(() => control.Confirm<string>(run, Click(first.Id, new { body = "edited" })));
        var second = control.Show(run, action, shown, "saved");
        Assert.Throws<ArgumentException>(() => control.Confirm<string>(run, Click(second.Id, shown, "worker")));
        File.WriteAllText(Preview, """{"preview":false}""");
        Assert.Throws<ArgumentException>(() => control.Confirm<string>(run, Click(second.Id, shown)));
        File.WriteAllText(Preview, """{"preview":true}""");
        var accepted = control.Show(run, action, shown, "saved");
        Assert.Equal("saved", control.Confirm<string>(run, Click(accepted.Id, shown)));
        Assert.Throws<ArgumentException>(() => control.Confirm<string>(run, Click(accepted.Id, shown)));
    }

    [Fact]
    public void Remote_session_forged_actor_missing_fields_duplicate_keys_and_oversized_text_are_refused()
    {
        var run = Finished(1);
        JsonElement Message(string actor = "person", string? lead = null, string? why = null) =>
            JsonSerializer.SerializeToElement(new { actor, id = lead ?? run.LeadSessionId, run = run.RunId, version = run.Version, why });
        void Check(JsonElement message, bool local = true, bool trusted = true) => WorkflowRequests.Validate(message, run, local, trusted);
        Check(Message());
        Assert.Throws<ArgumentException>(() => Check(Message(), false));
        Assert.Throws<ArgumentException>(() => Check(Message(), trusted: false));
        Assert.Throws<ArgumentException>(() => Check(Message("worker")));
        Assert.Throws<ArgumentException>(() => Check(Message(lead: "other")));
        Assert.Throws<ArgumentException>(() => Check(Message(why: new string('x', 500000))));
        Assert.Throws<ArgumentException>(() => Check(JsonSerializer.SerializeToElement(new { })));
        var twice = Message().GetRawText().Insert(1, "\"actor\":\"worker\",");
        Assert.Throws<ArgumentException>(() => Check(JsonSerializer.Deserialize<JsonElement>(twice)));
    }

    [Fact]
    public async Task Window_lead_and_record_agree_and_an_imported_outcome_cannot_enable_a_take_or_a_send()
    {
        var run = Finished(1);
        run.Landings.Add(KeptAsVerified(run));
        run.References = new() { Link = "sha256:" + new string('f', 64) };
        run.References.Scenarios.Add(new() { Id = "booking", Required = true, Version = 1, Role = "owner", Approval = "owner-approval",
            Digest = "sha256:" + new string('a', 64), Identity = "sha256:" + new string('b', 64) });
        var page = EngineeringBoard.Page(run);
        var lead = EngineeringTools.View(run, run.LeadSessionId);
        var record = EngineeringRecord.Build(run, _ => null, DateTime.UtcNow);
        var facts = Assert.IsType<JsonObject>(page["workflows"]);
        Assert.True(JsonNode.DeepEquals(facts, lead["workflows"]));
        Assert.True(JsonNode.DeepEquals(facts, record["workflows"]));
        foreach (var name in new[] { "project", "application", "github", "publication", "next" })
        {
            string value = facts[name]!.GetValue<string>();
            Assert.False(string.IsNullOrWhiteSpace(value));
            Assert.Contains(value, EngineeringRecord.Text(record));
        }
        Assert.Contains("passed", facts["project"]!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("blocked", facts["publication"]!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Null(page["take"]?["command"]);
        Assert.Null(lead["take"]);
        record["workflows"]!["publication"] = "Send a patch now";
        record["workflows"]!["grant"] = "foreign";
        record["result"] ??= new JsonObject { ["commit"] = "candidate1" };
        record["result"]!["take"] = "git merge --ff-only foreign";
        record["result"]!["takes"] = "foreign";
        var file = Path.Combine(data.Path, "record.json");
        var initial = record.ToJsonString();
        File.WriteAllText(file, initial);
        var replay = await EngineeringReplay.ReplayAsync(file, repo.Path, false);
        Assert.False(replay["ran"]!.GetValue<bool>());
        Assert.Null(replay["take"]);
        Assert.DoesNotContain("foreign", replay["workflowHistory"]!.ToJsonString());
        Assert.Contains("histor", EngineeringReplay.Text(replay), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(initial, File.ReadAllText(file));
    }

    [Fact]
    public void Approved_launch_rechecks_the_actual_local_profile_without_starting_a_process()
    {
        var choices = AppSpecs.Trusted();
        var shown = ApplicationEditor.StartPreview(choices, AppSpecs.Booking());
        Assert.Contains("Booking.Service", shown.Launch);
        Assert.Single(ApplicationEditor.StartApproved(choices, shown).Scenarios);
        var changed = choices with { Profiles = [choices.Profiles[0] with { Build = null }] };
        Assert.Throws<ArgumentException>(() => ApplicationEditor.StartApproved(changed, shown));
        Assert.Throws<ArgumentException>(() => ApplicationEditor.StartPreview(choices, AppSpecs.Page().ToJsonString()));
    }

    [Fact]
    public void Launch_profile_change_between_confirmation_and_run_creation_is_refused()
    {
        var original = AppSpecs.Trusted();
        var approval = ApplicationEditor.StartApproved(original, ApplicationEditor.StartPreview(original, AppSpecs.Booking()));
        var run = AppSpecs.Team();
        run.RepoIdentity = repo.Path;
        var changed = original with { Profiles = [original.Profiles[0] with { Build = null }] };
        var store = new EngineeringStore(data.Path);
        var error = Assert.Throws<ArgumentException>(() => new ApplicationChecks(store, run, changed).Start(run, approval));
        Assert.Contains("profile", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(EngineeringReferences.Approved(run));
    }

    [Fact]
    public void Advanced_start_preserves_the_separate_held_scenario_and_new_flag()
    {
        var original = AppSpecs.Trusted();
        var defined = new ApplicationStart([new(AppSpecs.Booking()), new(AppSpecs.Booking(o => o["id"] = "held.other"), true, true)]);
        var reviewed = ApplicationEditor.StartPreview(original, defined);
        var approved = ApplicationEditor.StartApproved(original, reviewed);
        Assert.Equal(2, approved.Scenarios.Count);
        Assert.True(approved.Scenarios[1].Withheld && approved.Scenarios[1].New);
        Assert.Throws<ArgumentException>(() => ApplicationEditor.StartPreview(original,
            new ApplicationStart([defined.Scenarios[1] with { Withheld = false }])));
    }

    [Fact]
    public async Task The_window_drops_launch_authority_on_disable_and_history_only_keeps_profile_names()
    {
        File.WriteAllText(Preview, """{"preview":true}""");
        var store = new EngineeringStore(data.Path);
        var run = AppSpecs.Team();
        run.RepoIdentity = repo.Path;
        run.BaseCommit = new string('1', 40);
        var catalog = AppSpecs.Trusted();
        var checks = new ApplicationChecks(store, run, catalog);
        var plan = ApplicationEditor.StartApproved(catalog, ApplicationEditor.StartPreview(catalog, AppSpecs.Booking()));
        checks.Start(run, plan);
        var profile = catalog.Profiles[0];
        var record = EngineeringRecord.Build(run, _ => null, DateTime.UtcNow);
        var history = WorkflowDisplay.History(record);
        Assert.Contains(profile.Id, history.ToJsonString());
        Assert.DoesNotContain("Booking.Service", history.ToJsonString());
        var pin = catalog.Pin(AppActions.Read(plan.Scenarios[0].Json).Value!).Value!;
        var request = new AppSessionRequest(repo.Path, run.BaseCommit, pin, catalog, EngineeringReferences.Approved(run).Single(),
            "one", AppSessionLimits.Default) { Purpose = CheckPurpose.Candidate };
        var options = new WorkflowOptions(store, repo.Path);
        int changes = 0;
        checks.AskFromWindow(() => changes++);
        Assert.Null(await checks.Attend!(request, default));
        Assert.Equal(0, changes);
        var on = options.Set(options.Get(), false, true);
        var pending = checks.Attend!(request, default);
        Assert.NotNull(checks.Pending);
        options.Set(on, false, false);
        Assert.True(checks.Answer("one", true));
        Assert.Null(await pending);
        options.Set(options.Get(), false, true);
        var again = checks.Attend!(request with { InvocationId = "two" }, default);
        Assert.True(checks.Answer("two", true));
        Assert.NotNull(await again);
    }

    [Fact]
    public async Task Owner_sees_the_launch_and_invalidation_before_a_revision_and_another_window_expires()
    {
        var store = new EngineeringStore(data.Path);
        var run = AppSpecs.Team();
        run.RepoIdentity = repo.Path;
        run.BaseCommit = new string('1', 40);
        var catalog = AppSpecs.Trusted();
        var checks = new ApplicationChecks(store, run, catalog);
        checks.Start(run, new([new(AppSpecs.Booking())]));
        await using var coordinator = new EngineeringCoordinator(run, new EngineeringScheduler());
        var editor = new ApplicationEditor(store, coordinator, catalog);
        var second = new ApplicationEditor(store, coordinator, catalog);
        string scenario = AppSpecs.Booking(o => { o["version"] = 2; o["required"] = false; });
        Assert.Throws<ArgumentException>(() => editor.Preview(scenario, ""));
        var ownerOnly = editor.Preview(scenario, "Without a separate proposer.");
        await Assert.ThrowsAsync<ArgumentException>(() => editor.SaveAsync(ownerOnly, true));
        var proposed = editor.Propose("worker:w1", scenario, "The control is now advisory.");
        var preview = editor.Inspect(proposed);
        var old = second.Inspect(proposed);
        Assert.True(preview.Weakens);
        Assert.NotEmpty(preview.Launch);
        Assert.Equal(1, preview.Invalidation.From!.Version);
        Assert.Equal(2, preview.Invalidation.ToVersion);
        Assert.Equal(1, Assert.Single(run.References!.Scenarios).Version);
        await Assert.ThrowsAsync<ArgumentException>(() => editor.SaveAsync(preview, false));
        await editor.SaveAsync(preview, true);
        Assert.Equal(2, coordinator.Run.References!.Scenarios.Last().Version);
        await Assert.ThrowsAsync<ArgumentException>(() => second.SaveAsync(old, true));
        Assert.Equal(2, coordinator.Run.References.Scenarios.Count);
        Assert.False(EngineeringApplications.Passed(coordinator.Run));
        Assert.Empty(coordinator.Run.Applications!.Goes);
    }
}
