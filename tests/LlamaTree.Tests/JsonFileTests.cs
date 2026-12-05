using LlamaTree.Panels;
using LlamaTree.Platform;
using LlamaTree.Plugins;
using LlamaTree.Relay;
using LlamaTree.Sessions;

namespace LlamaTree.Tests;

/// <summary>
/// The app's JSON files (sessions.json and the rest): a damaged one is set aside instead of saved over, the copy before
/// it is used where that's safe, and null entries are dropped instead of stopping the app.
/// </summary>
public sealed class JsonFileTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ct-json-" + Guid.NewGuid().ToString("N")[..8]);
    private string Sessions => Path.Combine(folder, "sessions.json");

    public JsonFileTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private static SessionInfo Session(string name) => new() { Name = name, Directory = @"D:\repo", Command = "claude" };

    private string[] SetAside(string file) => Directory.GetFiles(folder, Path.GetFileName(file) + ".corrupt-*");

    [Fact]
    public void A_corrupt_sessions_file_is_set_aside_and_not_saved_over()
    {
        File.WriteAllText(Sessions, "[ { \"Id\": \"a\", \"Name\": \"Alice\", trunc");

        Assert.Empty(SessionStore.Load(Sessions));
        SessionStore.Save(Sessions, []);   // what the app would do next

        var aside = Assert.Single(SetAside(Sessions));
        Assert.Equal("[ { \"Id\": \"a\", \"Name\": \"Alice\", trunc", File.ReadAllText(aside));
        Assert.Contains(JsonFile.TakeProblems(), p => p.Contains(aside));
    }

    [Fact]
    public void Null_entries_and_entries_missing_what_a_session_needs_are_dropped()
    {
        File.WriteAllText(Sessions, "[null]");
        Assert.Empty(SessionStore.Load(Sessions));

        File.WriteAllText(Sessions, """
            [
              null,
              { "Id": "a", "Name": "Alice", "Directory": "D:\\repo", "Command": "claude" },
              { "Id": "a", "Name": "Duplicate", "Directory": "D:\\repo", "Command": "claude" },
              { "Id": "", "Name": "No id", "Directory": "D:\\repo", "Command": "claude" },
              { "Id": "b", "Name": "No folder", "Directory": null, "Command": "claude" },
              { "Id": "c", "Name": null, "Directory": "D:\\other", "Command": "codex" }
            ]
            """);

        var loaded = SessionStore.Load(Sessions);

        Assert.Equal(new[] { "a", "c" }, loaded.Select(s => s.Id));
        Assert.Equal("", loaded[1].Name);
        Assert.Empty(SetAside(Sessions));   // a readable file with bad entries isn't damaged
    }

    [Fact]
    public void Saving_keeps_the_file_it_replaces_as_a_backup()
    {
        SessionStore.Save(Sessions, [Session("First")]);
        Assert.False(File.Exists(JsonFile.BackupPath(Sessions)));   // nothing to keep yet

        SessionStore.Save(Sessions, [Session("Second")]);

        Assert.Equal("Second", SessionStore.Load(Sessions).Single().Name);
        Assert.Equal("First", SessionStore.Load(JsonFile.BackupPath(Sessions)).Single().Name);
        Assert.False(File.Exists(Sessions + ".tmp"));
    }

    [Fact]
    public void The_backup_is_used_and_put_back_when_the_file_is_corrupt()
    {
        SessionStore.Save(Sessions, [Session("First")]);
        SessionStore.Save(Sessions, [Session("Second")]);
        File.WriteAllText(Sessions, "{ not json");

        Assert.Equal("First", SessionStore.Load(Sessions).Single().Name);

        Assert.Single(SetAside(Sessions));
        // Back in place, so the next start finds it even if nothing is saved in between.
        Assert.Equal("First", SessionStore.Load(Sessions).Single().Name);
    }

    [Fact]
    public void Only_the_newest_few_corrupt_copies_are_kept()
    {
        // Enough that several are set aside in the same millisecond, and numbered past -9.
        const int Extra = 20;
        for (var i = 0; i < JsonFile.KeepCorrupt + Extra; i++)
        {
            File.WriteAllText(Sessions, "broken " + i);
            SessionStore.Load(Sessions);
        }

        var kept = SetAside(Sessions).Select(File.ReadAllText).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(Enumerable.Range(Extra, JsonFile.KeepCorrupt).Select(i => "broken " + i), kept);
    }

    [Fact]
    public void Projects_get_the_same_treatment()
    {
        var projects = Path.Combine(folder, "projects.json");
        File.WriteAllText(projects, """[ null, { "Id": "a", "Name": "FiscFlow" } ]""");
        Assert.Equal("FiscFlow", ProjectStore.Load(projects).Single().Name);

        ProjectStore.Save(projects, [new ProjectInfo { Id = "a", Name = "FiscFlow" }]);
        ProjectStore.Save(projects, [new ProjectInfo { Id = "b", Name = "Website" }]);
        File.WriteAllText(projects, "garbage");

        Assert.Equal("FiscFlow", ProjectStore.Load(projects).Single().Name);
        Assert.Single(SetAside(projects));
    }

    [Fact]
    public void Panels_with_null_entries_load()
    {
        var file = Path.Combine(folder, "panels.json");
        File.WriteAllText(file, "[null]");

        Assert.Empty(new PanelStore(file).Snapshot());
    }

    [Fact]
    public void Permission_files_with_null_entries_load()
    {
        var relay = Path.Combine(folder, "relay.json");
        File.WriteAllText(relay, """{ "paused": true, "rules": [null] }""");
        Assert.True(new RelayPolicy(relay).Paused);

        var control = Path.Combine(folder, "control.json");
        File.WriteAllText(control, "[null]");
        Assert.Empty(new ControlPolicy(control).Rules());

        var messages = Path.Combine(folder, "relay-messages.json");
        File.WriteAllText(messages, """{ "inboxes": { "s1": [null] }, "waiting": [null, { "from": "a", "to": "b", "messages": [null] }], "log": [null] }""");
        Assert.Empty(new RelayHub(new RelayPolicy(null), path: messages).Log());
    }

    [Fact]
    public void A_relay_file_that_does_not_say_whether_agents_are_paused_pauses_them()
    {
        var relay = Path.Combine(folder, "relay.json");
        File.WriteAllText(relay, """{ "rules": [] }""");
        Assert.True(new RelayPolicy(relay).Paused);

        File.WriteAllText(relay, """{ "paused": false, "rules": [] }""");
        Assert.False(new RelayPolicy(relay).Paused);
    }

    /// <summary>L-A3: what a damaged file held isn't known, so nothing it might have refused is allowed.</summary>
    [Fact]
    public void A_damaged_control_file_denies_answering_and_closing_until_the_person_says()
    {
        var control = Path.Combine(folder, "control.json");
        Assert.Equal(RelayDecision.Allow, new ControlPolicy(control).Decide(ControlAbility.Answer, "a", "p1").Decision);   // no file: as ever
        File.WriteAllText(control, "{ damaged");

        var policy = new ControlPolicy(control);

        Assert.True(policy.Damaged);
        Assert.Equal(RelayDecision.Deny, policy.Decide(ControlAbility.Answer, "a", "p1").Decision);
        Assert.Equal(RelayDecision.Deny, policy.Decide(ControlAbility.Close, "a", "p1").Decision);
        Assert.Equal(RelayDecision.Ask, policy.Decide(ControlAbility.Spawn, "a", "p1").Decision);
        Assert.Single(SetAside(control));
        Assert.Contains(JsonFile.TakeProblems(), p => p.Contains("control.json couldn't be read"));
        // Still so after a restart, and yours to change.
        var again = new ControlPolicy(control);
        Assert.False(again.Damaged);
        Assert.Equal(RelayDecision.Deny, again.Decide(ControlAbility.Close, "a", "p1").Decision);
        again.Set(ControlAbility.Answer, ControlPolicy.Everyone, RelayDecision.Allow);
        Assert.Equal(RelayDecision.Allow, new ControlPolicy(control).Decide(ControlAbility.Answer, "a", "p1").Decision);
    }

    [Fact]
    public void A_damaged_relay_file_leaves_the_agents_paused_until_the_person_resumes_them()
    {
        var relay = Path.Combine(folder, "relay.json");
        Assert.False(new RelayPolicy(relay).Paused);   // no file: as ever
        File.WriteAllText(relay, "{ damaged");

        Assert.True(new RelayPolicy(relay).Paused);
        Assert.Single(SetAside(relay));
        var again = new RelayPolicy(relay);   // still so after a restart
        Assert.True(again.Paused);
        Assert.Empty(again.Rules());
        again.Paused = false;
        Assert.False(new RelayPolicy(relay).Paused);
    }

    /// <summary>A file that parses but isn't one the store wrote (null, or an object without its rules) is as damaged as one that doesn't.</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{ "paused": false }""")]
    public void A_permission_file_holding_null_or_an_empty_object_is_damaged_too(string text)
    {
        var control = Path.Combine(folder, "control.json");
        File.WriteAllText(control, text);
        var policy = new ControlPolicy(control);
        Assert.True(policy.Damaged);
        Assert.Equal(RelayDecision.Deny, policy.Decide(ControlAbility.Answer, "a", "p1").Decision);
        Assert.Equal(RelayDecision.Deny, policy.Decide(ControlAbility.Close, "a", "p1").Decision);
        Assert.Single(SetAside(control));
        Assert.Equal(RelayDecision.Deny, new ControlPolicy(control).Decide(ControlAbility.Answer, "a", "p1").Decision);   // still so after a restart

        var relay = Path.Combine(folder, "relay.json");
        File.WriteAllText(relay, text);
        Assert.True(new RelayPolicy(relay).Paused);
        Assert.Single(SetAside(relay));
        Assert.True(new RelayPolicy(relay).Paused);
        JsonFile.TakeProblems();
    }

    [Fact]
    public void Permission_files_with_no_rules_arent_damaged()
    {
        var control = Path.Combine(folder, "control.json");
        File.WriteAllText(control, "[]");
        var policy = new ControlPolicy(control);
        Assert.False(policy.Damaged);
        Assert.Equal(RelayDecision.Allow, policy.Decide(ControlAbility.Answer, "a", "p1").Decision);

        var relay = Path.Combine(folder, "relay.json");
        File.WriteAllText(relay, """{ "paused": false, "rules": [] }""");
        Assert.False(new RelayPolicy(relay).Paused);
        Assert.Empty(SetAside(control).Concat(SetAside(relay)));
    }

    /// <summary>
    /// A file that's there but can't be read (locked by a sync client, say) may hold the person's rules: it isn't saved
    /// over, and is read again before the next change.
    /// </summary>
    [Fact]
    public void An_unreadable_relay_file_isnt_saved_over_and_is_read_again_before_a_change()
    {
        var relay = Path.Combine(folder, "relay.json");
        var saved = new RelayPolicy(relay);
        saved.Set("a", "b", RelayDecision.Allow);
        saved.Set("a", "c", RelayDecision.Allow);
        var text = File.ReadAllText(relay);

        RelayPolicy policy;
        using (new FileStream(relay, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            policy = new RelayPolicy(relay);
            Assert.True(policy.Paused);   // what it holds isn't known
            Assert.Empty(policy.Rules());
            policy.Set("a", "c", RelayDecision.Deny);   // still locked: kept for now, not saved
        }
        Assert.Equal(text, File.ReadAllText(relay));
        Assert.False(File.Exists(relay + ".tmp"));

        policy.Paused = false;   // Resume, now that it can be read

        Assert.Equal(RelayDecision.Allow, policy.Decide("a", "b", false).Decision);   // the rules it held, not none
        Assert.Equal(RelayDecision.Deny, policy.Decide("a", "c", false).Decision);    // and what was changed meanwhile
        var again = new RelayPolicy(relay);
        Assert.False(again.Paused);
        Assert.Equal(RelayDecision.Allow, again.Decide("a", "b", false).Decision);
        Assert.Equal(RelayDecision.Deny, again.Decide("a", "c", false).Decision);
        Assert.Empty(SetAside(relay));
        JsonFile.TakeProblems();
    }

    [Fact]
    public void An_unreadable_control_file_isnt_saved_over_and_is_read_again_before_a_change()
    {
        var control = Path.Combine(folder, "control.json");
        new ControlPolicy(control).Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        var text = File.ReadAllText(control);

        ControlPolicy policy;
        using (new FileStream(control, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            policy = new ControlPolicy(control);
            Assert.True(policy.Damaged);
            Assert.Equal(RelayDecision.Deny, policy.Decide(ControlAbility.Answer, "a", "p1").Decision);
            policy.Set(ControlAbility.Close, "b", RelayDecision.Deny);   // still locked: kept for now, not saved
            Assert.Equal(RelayDecision.Deny, policy.Decide(ControlAbility.Answer, "a", "p1").Decision);
        }
        Assert.Equal(text, File.ReadAllText(control));

        policy.Set(ControlAbility.Spawn, "b", RelayDecision.Deny);   // readable by now

        var again = new ControlPolicy(control);
        Assert.False(again.Damaged);
        Assert.Equal(RelayDecision.Allow, again.Decide(ControlAbility.Spawn, "a", null).Decision);   // the rule it held
        Assert.Equal(RelayDecision.Deny, again.Decide(ControlAbility.Close, "b", null).Decision);    // what was changed meanwhile
        Assert.Equal(RelayDecision.Deny, again.Decide(ControlAbility.Spawn, "b", null).Decision);
        Assert.Equal(RelayDecision.Allow, again.Decide(ControlAbility.Answer, "a", "p1").Decision);  // as the file says: no rule
        Assert.Equal(again.Rules(), policy.Rules());
        Assert.Empty(SetAside(control));
        JsonFile.TakeProblems();
    }

    /// <summary>Reviews are saved as sessions are: in one step, keeping the copy before, which a damaged file falls back to.</summary>
    [Fact]
    public void Reviews_keep_the_copy_before_and_a_damaged_file_falls_back_to_it()
    {
        var file = Path.Combine(folder, "reviews.json");
        var store = new LlamaTree.Git.ReviewStore(file);
        store.Update(folder, "feature", s => s.ReviewedTip = "one");
        store.Update(folder, "feature", s => s.ReviewedTip = "two");

        Assert.False(File.Exists(file + ".tmp"));
        Assert.Equal("two", new LlamaTree.Git.ReviewStore(file).Get(folder, "feature").ReviewedTip);
        File.WriteAllText(file, "{ damaged");
        Assert.Equal("one", new LlamaTree.Git.ReviewStore(file).Get(folder, "feature").ReviewedTip);
        Assert.Single(SetAside(file));
    }

    /// <summary>Trust and control rules are saved in one step too, with no older copy left to hold what was taken back.</summary>
    [Fact]
    public void Trust_and_control_rules_are_replaced_in_one_step_and_keep_no_older_copy()
    {
        var trust = Path.Combine(folder, "repo-trust.json");
        var trusted = new LlamaTree.Git.RepoTrustStore(trust);
        trusted.Trust(folder, "abc");
        trusted.Revoke(folder);
        Assert.False(new LlamaTree.Git.RepoTrustStore(trust).IsTrusted(folder, "abc"));

        var control = Path.Combine(folder, "control.json");
        var policy = new ControlPolicy(control);
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Allow);
        policy.Set(ControlAbility.Spawn, "a", RelayDecision.Deny);
        Assert.Equal(RelayDecision.Deny, new ControlPolicy(control).Decide(ControlAbility.Spawn, "a", null).Decision);

        foreach (var file in new[] { trust, control })
        {
            Assert.False(File.Exists(file + ".tmp"));
            Assert.False(File.Exists(JsonFile.BackupPath(file)));
        }
    }

    [Fact]
    public void A_corrupt_permission_file_is_set_aside_and_asks_again_rather_than_using_the_older_copy()
    {
        var file = Path.Combine(folder, "plugin-grants.json");
        var allowed = new PluginGrants(file);
        allowed.Set("floor", "sessions", "allow", "H1");
        File.Copy(file, JsonFile.BackupPath(file));   // an older copy that still allows it
        File.WriteAllText(file, "{ damaged");

        Assert.Equal("ask", new PluginGrants(file).State("floor", "sessions"));
        Assert.Single(SetAside(file));
    }
}
