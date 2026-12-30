using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppSpecs;

namespace LlamaTree.Tests;

/// <summary>
/// What a third independent reading of the approved scenarios and the trusted profiles found by trying it: a
/// change could go back to an older program or seed with no mark; the store did not know which run it was of, and
/// took a record made by hand or another run's; reading the run gave LlamaTree's own standing to whoever said its
/// name; the check for credentials refused ordinary scenarios of a sign-in and passed plain passwords, where what
/// is wanted is that an issued credential is refused everywhere and anything else is kept and masked where shown;
/// letters drawn as nothing passed, and the joiners writing needs were refused in what is sent; a step added, a
/// change of resources, and a change that is two things at once were marked as less than they are; and the rules
/// of a command refused a server told its port and passed other ways of handing a program code.
/// </summary>
public class EngineeringApplicationSpecThirdReviewTests
{
    private const string Name = "booking.overlap";
    private const string Token = "ghp_abcdefghijklmnopqrstuvwxyz0123456789";

    private sealed class Place : IDisposable
    {
        private readonly TempFolder temp = new();

        public Place() => Directory.CreateDirectory(RunFolder);

        public string RunFolder => Path.Combine(temp.Path, "data", "engineering", "run1");
        public AppScenarioStore Store(string collection = AppCollection.Disclosed) => new(RunFolder, RunId, collection, []);
        public RunRecord Run { get; } = new();
        public string Everything() => Directory.Exists(RunFolder) ? string.Join("\n", Directory.GetFiles(RunFolder, "*", SearchOption.AllDirectories).Select(File.ReadAllText)) : "";
        public void Dispose() => temp.Dispose();
    }

    private static JsonObject Step(JsonObject scenario, int step = 0) => scenario["steps"]![step]!.AsObject();

    /// <summary>The trusted profiles with a second version of the booking's profile (one more argument) and of its seed.</summary>
    private static AppTrusted Two() => Trusted(c =>
    {
        var fixture = JsonNode.Parse(c["fixtures"]![0]!.ToJsonString())!.AsObject();
        fixture["version"] = 2;
        c["fixtures"]!.AsArray().Add(fixture);
        var profile = JsonNode.Parse(c["profiles"]![0]!.ToJsonString())!.AsObject();
        profile["version"] = 2;
        profile["launch"]!["arguments"]!.AsArray().Add("--strict");
        c["profiles"]!.AsArray().Add(profile);
    });

    /// <summary>Everything a person is shown of a change: every difference, before and after, and what is said of its mark.</summary>
    private static string Seen(AppPreview shown) => string.Join("\n", shown.Changes.Select(c => $"{c.Where} {c.Kind} {c.Before} {c.After} {c.Mark} {c.Why}")) + "\n" + shown.Reason;

    // ---------------------------------------------------------------- S-1: an older program or seed

    [Fact]
    public void A_version_of_the_profile_or_the_seed_that_is_older_or_is_not_the_newest_there_is_is_marked_and_says_which()
    {
        using var place = new Place();
        var (store, two) = (place.Store(), Two());
        var given = Ok(store.Define(Owner, Booking(), "approval-1", two, place.Run.At(AppStage.Planning)));
        Ok(Recording(store, place.Run, given, Owner));
        Assert.Equal((2, 2), (given.Kept.Spec.ProfileVersion, given.Kept.Spec.FixtureVersion));   // the newest, where the scenario says none

        // A change that goes back to the older seed, or the older program (which is started without "--strict"): shown as asking something else, with which version and what the newest is.
        foreach (var (what, name, words) in new[] { ("fixtureVersion", "the fixture one-booking-0900-1200-utc", "seed"), ("profileVersion", "the profile booking-api-v1", "program") })
        {
            var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; n[what] = 1; }), $"The older {words}.", given.Kept.Spec.Digest, record: place.Run.Now));
            var shown = Ok(store.Diff(Owner, change.Id, two, place.Run.Now));
            var marked = Assert.Single(shown.Marked);
            Assert.Equal((what, AppChangeKind.Changed, "2", "1", true, false), (marked.Where, marked.Kind, marked.Before, marked.After, marked.AsksElse, marked.Weakens));
            Assert.Contains($"Version 1 of {name}", marked.Why);
            Assert.Contains("version 2", marked.Why);
            var silent = store.Approve(Owner, change.Id, shown.Identity, "approval-2", two, place.Run.At(AppStage.Implementation), weakens: false);
            Assert.Equal(AppRefused.Weakens, Refused(silent));
            Assert.Contains($"{what}: asks something else", silent.Why);
            Assert.Contains("newest", silent.Why);
            Assert.Equal(1, Ok(store.Approve(Owner, change.Id, shown.Identity, "approval-2", two, place.Run.At(AppStage.Implementation), weakens: true)).Kept.Spec.ToJson()[what]!.GetValue<int>());
            Ok(store.Abandon(Owner, change.Id, place.Run.Now));
            Ok(store.Reject(Owner, change.Id));
        }

        // A first version that names an older one than there is: defining is approving without saying so, and this needs it said.
        using var fresh = new Place();
        var defined = fresh.Store().Define(Owner, Booking(n => n["fixtureVersion"] = 1), "approval-1", two, fresh.Run.At(AppStage.Planning));
        Assert.Equal(AppRefused.Weakens, Refused(defined));
        Assert.Contains("the newest the trusted profiles hold is version 2", defined.Why);
        Assert.Empty(fresh.Store().Proposals(Owner));

        // A scenario approved when there was one version, changed after a second was added.
        using var later = new Place();
        var (kept, first) = (later.Store(), Defined(later.Store(), later.Run).Kept);
        Assert.Equal(1, first.Spec.ProfileVersion);
        // Saying nothing takes the newest: a newer program is part of the identity that is approved, and is not marked.
        var newer = Ok(kept.Diff(Owner, Ok(kept.Propose(Writer, Booking(n => n["version"] = 2), "Again.", first.Spec.Digest, record: later.Run.Now)).Id, two, later.Run.Now));
        Assert.Equal(["version", "profileVersion", "fixtureVersion"], newer.Changes.Select(c => c.Where));
        Assert.Empty(newer.Marked);
        // Staying on the one it had, by saying so, is said as that: nothing changed, and it is not the newest.
        var stays = Ok(kept.Diff(Owner, Ok(kept.Propose(Writer, Booking(n => { n["version"] = 2; n["profileVersion"] = 1; n["fixtureVersion"] = 1; }), "As it was.", first.Spec.Digest, record: later.Run.Now)).Id, two, later.Run.Now));
        Assert.Equal([("profileVersion", AppChangeKind.Kept, "asks something else"), ("fixtureVersion", AppChangeKind.Kept, "asks something else")], stays.Marked.Select(c => (c.Where, c.Kind, c.Mark!)));
        Assert.All(stays.Marked, c => Assert.Equal((c.Before, "the newest the trusted profiles hold is version 2"), (c.After, c.Why![(c.Why!.IndexOf(';') + 2)..^1])));
        // And where the one it has is the newest there is, nothing is said of it.
        Assert.DoesNotContain(Ok(kept.Diff(Owner, kept.Proposals(Owner)[0].Id, Trusted(), later.Run.Now)).Changes, c => c.Where.EndsWith("Version", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- S-2, S-7: the store is of one run

    [Fact]
    public void The_store_is_of_one_run_and_does_nothing_on_a_record_of_another_run_or_of_none_whoever_asks()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        Assert.Equal(RunId, store.Run);
        var first = Defined(store, place.Run).Kept;
        var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; }), "Two are kept.", first.Spec.Digest, record: place.Run.Now));
        var shown = Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now)).Identity;
        var given = Ok(store.Approve(Owner, change.Id, shown, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true));

        // Another run, with the same people and nothing approved; and a record that was read from no run.
        var elsewhere = Team();
        elsewhere.RunId = "run2";
        var files = place.Everything();
        foreach (var (what, record) in new[] { ("another run's", AppRunRecord.Of(elsewhere)), ("no run's", AppRunRecord.None) })
        {
            // The owner and LlamaTree itself stand in every run: it is the record that is not this run's.
            foreach (var by in new[] { Owner, Host })
            {
                var asked = new (string Call, string? Code, string? Why)[]
                {
                    Said("current", store.Current(by, record)), Said("use", store.Use(by, Name, trusted, record)), Said("diff", store.Diff(by, change.Id, trusted, record)),
                    Said("approve", store.Approve(by, change.Id, shown, "approval-2", trusted, record, weakens: true)), Said("complete", store.Complete(by, change.Id, record)),
                    Said("abandon", store.Abandon(by, change.Id, record)), Said("reconcile", store.Reconcile(by, record)),
                    Said("propose", store.Propose(Owner, Page().ToJsonString(), "A page.", null, record: record)),
                };
                Assert.All(asked, a => Assert.Equal((what, by.Role, a.Call, AppRefused.NotAllowed), (what, by.Role, a.Call, a.Code)));
                Assert.All(asked, a => Assert.Contains(what == "no run's" ? "read from no run" : "another run", a.Why));
            }
            Assert.Null(store.Define(Owner, Page().ToJsonString(), "approval-3", trusted, record).Value);
        }
        // Nothing was set aside, completed, abandoned or noted by any of that: the folder is as it was, and the run's own reading still does everything.
        Assert.Equal(files, place.Everything());
        place.Run.Take(given, Owner);
        Assert.Equal(2, Ok(store.Complete(Host, change.Id, place.Run.Now)).Spec.Version);
        Assert.Equal((0, 0), (Ok(store.Reconcile(Owner, place.Run.Now)).SetAside.Count, Ok(store.Reconcile(Host, place.Run.Now)).Missing.Count));
        Assert.Equal(2, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);

        // The owner brings the store back in step with a reading of this run only (there is no other record to hand it), and nothing is destroyed by an old one:
        // what an older reading sets aside, the run as it is puts back.
        var old = AppRunRecord.Of(new RunRecord().Run(), new Dictionary<string, string>());   // this run, read before it approved anything
        var behind = Ok(store.Reconcile(Owner, old));
        Assert.Equal(2, behind.SetAside.Count);
        Assert.All(behind.SetAside, s => Assert.True(Directory.Exists(s.Where)));
        var again = Ok(store.Reconcile(Owner, place.Run.Now));
        Assert.Equal([1, 2], again.Restored.Select(k => k.Spec.Version).Order());
        Assert.Equal(2, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);

        // A store is told its run when it is made, and one that was told none is of no run: nothing it is given afterwards makes it one's.
        using var older = new Place();
        foreach (var none in new string?[] { null, "", " ", "\0", "run\u200B1", "run\n1" })
        {
            var untold = new AppScenarioStore(older.RunFolder, none!, AppCollection.Disclosed, []);
            Assert.Equal(AppRefused.NotAllowed, Refused(untold.Current(Host, older.Run.Now)));
            Assert.Contains("not told which run", untold.Current(Host, older.Run.Now).Why);
            Assert.Equal(AppRefused.NotAllowed, Refused(untold.Current(Host, AppRunRecord.None)));
            Assert.Equal(AppRefused.NotAllowed, Refused(untold.Latest(Owner)));
            Assert.Equal(AppRefused.NotAllowed, Refused(untold.Propose(Owner, Page().ToJsonString(), "A page.", null)));
            Assert.Equal(AppRefused.NotAllowed, Refused(untold.Reconcile(Owner, older.Run.Now)));
            Assert.Equal(AppRefused.NotAllowed, Refused(untold.Current(Host, older.Run.Now)));
        }
        Assert.False(Directory.Exists(Path.Combine(older.RunFolder, "scenarios")));

        static (string, string?, string?) Said<T>(string call, AppOutcome<T> outcome) where T : class => (call, outcome.Value == null ? outcome.Code : "done", outcome.Why);
    }

    // ---------------------------------------------------------------- S-3: who LlamaTree itself is

    [Fact]
    public void Reading_the_run_makes_nobody_LlamaTree_itself_and_a_name_with_a_character_nobody_sees_is_nobodys()
    {
        using var place = new Place();
        var store = place.Store();
        var first = Defined(store, place.Run).Kept;
        var run = place.Run.Run();

        // Whatever a call says its sender is called, reading the run gives a test designer or someone counted with those who write, and nobody else.
        foreach (var said in new[] { "host", "Host", " host", "HOST", "person", "Person", "owner", "lead", "worker:designer ", "worker:DESIGNER", "worker:designer\u200B", "worker:designer\u3164", "worker:designer\uFE0F", "worker:w1\u200D", "worker:", "worker:nobody", "designer", "worker:worker:designer", "", "worker:designer\n" })
        {
            var actor = AppActor.Of(run, said);
            Assert.Equal((said, AppActorRole.Writer, RunId, null), (said, actor.Role, actor.Run, actor.Surface));
            Assert.Equal((said, AppRefused.NotAllowed), (said, Refused(store.Reconcile(actor, place.Run.Now))));
            Assert.Equal((said, AppRefused.NotAllowed), (said, Refused(store.Complete(actor, new string('0', 32), place.Run.Now))));
            Assert.Equal((said, AppRefused.Withheld), (said, Refused(place.Store(AppCollection.Withheld).Latest(actor))));
        }
        // One whose name is LlamaTree's or the person's, is no id, or holds a character that is not seen is nobody the run knows: it asks for nothing either.
        foreach (var said in new[] { "host", "person", " host", "worker:designer ", "worker:designer\u200B", "worker:designer\u3164", "worker:designer\uFE0F", "worker:w1\u200D", "", "worker:designer\n" })
        {
            var actor = AppActor.Of(run, said);
            Assert.Equal((said, false), (said, actor.Fits));
            Assert.Equal((said, AppRefused.NotAllowed), (said, Refused(store.Propose(actor, Page().ToJsonString(), "A page.", null))));
        }
        Assert.True(AppActor.Of(run, "worker:designer").Fits);
        Assert.Equal(AppActorRole.TestDesigner, AppActor.Of(run, "worker:designer").Role);
        // A description of someone with such a name is held to the same when it is read back.
        Assert.False(new AppWho(AppActorRole.Writer, "worker:w1\u200B").Fits);
        Assert.False(new AppWho(AppActorRole.TestDesigner, "worker:designer\u3164").Fits);
        Assert.True(new AppWho(AppActorRole.Writer, "worker:w1").Fits);

        // LlamaTree itself is made in one place, for one run, and says which part of it acts.
        var host = AppActor.ByHost(run, "Scheduler: before a go");
        Assert.Equal((AppActorRole.Host, ReferenceActor.Host, RunId, "Scheduler: before a go", true), (host.Role, host.Id, host.Run, host.Surface, host.Fits));
        Assert.Equal(first.Identity, Ok(store.Use(host, Name, Trusted(), place.Run.Now)).Identity);
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Propose(host, Page().ToJsonString(), "A page.", null)));
        // The ways to come by someone who acts are these three, and each is a method to look for the callers of.
        Assert.Equal(["ByHost", "ByPerson", "Of"], typeof(AppActor).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
            .Where(m => m.ReturnType == typeof(AppActor)).Select(m => m.Name).Order());
    }

    // ---------------------------------------------------------------- S-4: credentials, and what a sign-in sends

    [Fact]
    public void What_a_scenario_of_a_sign_in_or_a_validation_says_is_kept_as_written_and_no_ordinary_text_is_taken_for_a_credential()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;

        // Each was refused as a credential, and is an ordinary thing for a scenario to say.
        var ordinary = new (string What, Action<JsonObject> Change, string Reason)[]
        {
            ("a short password that is expected to be refused", n => { Step(n)["body"] = new JsonObject { ["password"] = "short" }; Step(n)["expect"]!["status"] = 400; }, "Validation."),
            ("a token that is expected to be refused", n => Step(n)["body"] = new JsonObject { ["token"] = "invalid" }, "Validation."),
            ("an expected error text", n => Step(n)["expect"]!["json"]!["code"] = "token: expired", "Validation."),
            ("an expected id", n => Step(n)["expect"]!["json"]!["code"] = "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "An id."),
            ("an expected commit id", n => Step(n)["expect"]!["json"]!["code"] = new string('a', 20) + new string('1', 20), "A commit."),
            ("an expected digest", n => Step(n)["expect"]!["json"]!["code"] = "sha256:" + new string('a', 64), "A digest."),
            ("an expected header in hexadecimal", n => Step(n)["expect"]!["headers"] = new JsonObject { ["ETag"] = "\"33a64df551425fcc55e4d42a148795d9f25f89d4\"" }, "A header."),
            ("a long plain path", n => Step(n, 1)["path"] = "/api/v2/Bookings/overlapping-with-existing/summary", "A path."),
            ("a long name", n => Step(n)["body"] = new JsonObject { ["reportName"] = "quarterlyBookingOverlapSummaryReportForRoom12" }, "A name."),
            ("a reason that speaks of passwords", n => { }, "the password: validation changed in this version"),
            ("a reason that names a commit", n => { }, "see commit " + new string('c', 40)),
            ("a text that speaks of a header", n => Step(n)["body"] = new JsonObject { ["note"] = "the Set-Cookie: header is checked" }, "A note."),
            ("a small picture", n => Step(n)["body"] = new JsonObject { ["image"] = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==" }, "A picture."),
            ("a sign-in", n => Step(n)["body"] = new JsonObject { ["user"] = "ada", ["password"] = "hunter2" }, "Sign in."),
            ("an expected header that authorises", n => Step(n)["expect"]!["headers"] = new JsonObject { ["Authorization"] = "Bearer abcdefgh12345678" }, "A header."),
            ("a key in a path's query", n => Step(n, 1)["path"] = "/bookings?api_key=abcd1234efgh", "A query."),
        };
        foreach (var (what, change, reason) in ordinary)
        {
            var asked = store.Propose(Writer, Booking(n => { n["version"] = 2; change(n); }), reason, first.Spec.Digest, record: place.Run.Now);
            Assert.True(asked.Value != null, $"{what}: {asked.Code} {asked.Why}");
            Ok(store.Diff(Owner, asked.Value!.Id, trusted, place.Run.Now));
            Ok(store.Reject(Owner, asked.Value.Id));
        }
        // And it is kept as it was written, because that is what has to be sent.
        var signIn = Ok(store.Propose(Designer, Booking(n => { n["version"] = 2; Step(n)["body"] = new JsonObject { ["user"] = "ada", ["password"] = "hunter2" }; }), "Sign in.", first.Spec.Digest, record: place.Run.Now));
        Assert.Contains("hunter2", signIn.Spec.Steps[0].Arguments);
        Assert.Contains("hunter2", Ok(AppActions.Read(JsonSerializer.Serialize(store.Proposals(Owner).Single().Spec.ToJson()))).Steps[0].Arguments);
    }

    [Fact]
    public void What_stands_under_a_name_that_says_it_is_a_secret_is_masked_wherever_the_store_shows_it_and_two_values_are_told_apart()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;

        var secret = new (string What, Action<JsonObject> Change, string[] Hidden)[]
        {
            ("a password", n => Step(n)["body"] = new JsonObject { ["user"] = "ada", ["password"] = "hunter2" }, ["hunter2"]),
            ("a password under a short name", n => Step(n)["body"] = new JsonObject { ["passwd"] = "letmein-now", ["pwd"] = "letmein-too", ["pin"] = "4921-pin", ["otp"] = "otp-123456" }, ["letmein-now", "letmein-too", "4921-pin", "otp-123456"]),
            ("a name and a password in one text", n => Step(n)["body"] = new JsonObject { ["credentials"] = "admin:hunter2" }, ["admin:hunter2", "hunter2"]),
            ("everything under a name that says so", n => Step(n)["body"] = new JsonObject { ["credentials"] = new JsonObject { ["user"] = "admin", ["key"] = "s3cr3t-k3y", ["more"] = new JsonArray("in-a-list") } }, ["s3cr3t-k3y", "admin", "in-a-list"]),
            ("a name and its value as two items of a list", n => Step(n)["body"] = new JsonObject { ["pair"] = new JsonArray("password", "hunter2") }, ["hunter2"]),
            ("a name and its value as two members of one thing", n => Step(n)["body"] = new JsonObject { ["fields"] = new JsonArray(new JsonObject { ["name"] = "password", ["value"] = "hunter2" }, new JsonObject { ["key"] = "apiKey", ["val"] = "pair-key-2" }) }, ["hunter2", "pair-key-2"]),
            ("a form in one text, the secret first and later", n => Step(n)["body"] = new JsonObject { ["form"] = "password=hunter2&user=ada&token=form-tok-3" }, ["hunter2", "form-tok-3"]),
            ("names written every way", n => Step(n)["body"] = new JsonObject { ["apiKey"] = "v-apikey-1", ["API_KEY"] = "v-apikey-2", ["access-token"] = "v-token-3", ["clientSecret"] = "v-secret-4", ["X-Session-Id"] = "v-sess-5", ["newPassword"] = "v-pass-6",
                    ["accesstoken"] = "v-token-7", ["refresh_token"] = "v-token-8", ["idToken"] = "v-token-9", ["jwt"] = "v-jwt-10", ["privateKey"] = "v-key-11", ["passwords"] = new JsonArray("v-pass-12"), ["passwordConfirm"] = "v-pass-13", ["sessionId"] = "v-sess-14" },
                ["v-apikey-1", "v-apikey-2", "v-token-3", "v-secret-4", "v-sess-5", "v-pass-6", "v-token-7", "v-token-8", "v-token-9", "v-jwt-10", "v-key-11", "v-pass-12", "v-pass-13", "v-sess-14"]),
            ("a key in a path's query", n => Step(n, 1)["path"] = "/bookings?api_key=abcd1234efgh&limit=5", ["abcd1234efgh"]),
            ("a token later in a path's query", n => Step(n, 1)["path"] = "/bookings?limit=5&access_token=abcd1234efgh&sessionid=zyxw9876", ["abcd1234efgh", "zyxw9876"]),
            ("an expected header that authorises", n => Step(n)["expect"]!["headers"] = new JsonObject { ["Authorization"] = "Bearer abcdefgh12345678", ["X-Api-Key"] = "abcd1234", ["Set-Cookie"] = "sid=zz99yy88", ["X-Session-Id"] = "sess-9-header" }, ["abcdefgh12345678", "abcd1234", "zz99yy88", "sess-9-header"]),
            ("an expected value", n => Step(n)["expect"]!["json"] = new JsonObject { ["code"] = "overlap", ["token"] = new JsonObject { ["equals"] = "tok-expected-1" } }, ["tok-expected-1"]),
        };
        foreach (var (what, change, hidden) in secret)
        {
            var asked = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; change(n); }), "A sign-in.", first.Spec.Digest, record: place.Run.Now));
            var preview = Ok(store.Diff(Owner, asked.Id, trusted, place.Run.Now));
            var seen = Seen(preview);
            Assert.All(hidden, h => Assert.False(seen.Contains(h, StringComparison.Ordinal), $"{what}: \"{h}\" is shown in\n{seen}"));
            Assert.Contains("(not shown #1, ", seen);
            // The whole scenario as it is shown, too; and what is kept is the scenario itself.
            var whole = AppSecrets.Shown(preview.Spec);
            Assert.All(hidden, h => Assert.False(whole.Contains(h, StringComparison.Ordinal), $"{what}: \"{h}\" is shown in\n{whole}"));
            Assert.All(hidden, h => Assert.Contains(h, preview.Spec.ToJson().ToJsonString()));
            // What is shown is still the JSON of a step, and what is not a secret beside it is read as it is.
            Assert.All(preview.Changes.Where(c => c.Where.StartsWith("steps.", StringComparison.Ordinal)), c => Assert.NotNull(JsonNode.Parse(c.After!)));
            Ok(store.Reject(Owner, asked.Id));
        }
        // An approver who is shown a change sees, within what is shown, that two values differ and that one value is the same value, without reading either:
        // a value that is not shown has a number, the same wherever that value stands in the one view.
        string Shown(string password, AppSecrets.View? view = null) => (view ?? new AppSecrets.View()).Shown(JsonSerializer.Serialize(new { body = new { user = "ada", password } }))!;
        var one = new AppSecrets.View();
        Assert.Equal(("""{"body":{"password":"(not shown #1, 7 characters)","user":"ada"}}""", """{"body":{"password":"(not shown #2, 7 characters)","user":"ada"}}""", """{"body":{"password":"(not shown #1, 7 characters)","user":"ada"}}"""),
            (Shown("hunter2", one), Shown("hunter3", one), Shown("hunter2", one)));
        // And nothing of the value is in the mask: outside that view, two values are shown alike, so a mask can't be tried against a guess.
        Assert.Equal(Shown("hunter2"), Shown("hunter3"));
        Assert.Equal("(not shown #1, 15 characters, has blanks)", new AppSecrets.View().Mask("anything at all"));
        // The same in a change as the store shows it: what a step sent before and what it sends now are one view, so an unchanged password is seen to be unchanged.
        using (var changed = new Place())
        {
            var kept = Defined(changed.Store(), changed.Run, Booking(n => Step(n)["body"] = new JsonObject { ["user"] = "ada", ["password"] = "hunter2", ["pin"] = "4921" })).Kept;
            var next = Ok(changed.Store().Propose(Writer, Booking(n => { n["version"] = 2; Step(n)["body"] = new JsonObject { ["user"] = "bob", ["password"] = "hunter2", ["pin"] = "1294" }; }), "Another user.", kept.Spec.Digest, record: changed.Run.Now));
            var body = Assert.Single(Ok(changed.Store().Diff(Owner, next.Id, trusted, changed.Run.Now)).Changes, c => c.Where.EndsWith(".given", StringComparison.Ordinal));
            var (before, after) = (JsonNode.Parse(body.Before!)!["body"]!, JsonNode.Parse(body.After!)!["body"]!);
            Assert.Equal((string?)before["password"], (string?)after["password"]);
            Assert.NotEqual((string?)before["pin"], (string?)after["pin"]);
            Assert.DoesNotContain("hunter2", body.Before + body.After);
        }

        // Only a text is masked: a number, true, false and null say nothing a person can't be shown, and a matcher says what it is.
        Assert.Equal("""{"json":{"authorizationStatus":"denied","key":"colour","pass":true,"password":null,"pin":4921,"sortKey":"name","token":{"type":"string"},"tokenCount":5},"status":200}""",
            AppSecrets.Shown("""{"json":{"tokenCount":5,"pass":true,"sortKey":"name","authorizationStatus":"denied","key":"colour","pin":4921,"password":null,"token":{"type":"string"}},"status":200}"""));
        // Nothing that decides where a request goes is masked: a path is shown whole, a query's value is masked up to the next "&" and never across a "/".
        Assert.Equal("""{"path":"/a;token=abcd1234/b"}""", AppSecrets.Shown("""{"path":"/a;token=abcd1234/b"}"""));
        Assert.Equal("""{"path":"/reset/abcd1234efgh/next"}""", AppSecrets.Shown("""{"path":"/reset/abcd1234efgh/next"}"""));
        Assert.Equal("""{"path":"/login?password=(not shown #1, 3 characters);ter2&x=1"}""", AppSecrets.Shown("""{"path":"/login?password=hun;ter2&x=1"}"""));
        Assert.Equal("""{"path":"/login?x=1&token=(not shown #1, 4 characters)/admin/delete"}""", AppSecrets.Shown("""{"path":"/login?x=1&token=abcd/admin/delete"}"""));
        Assert.Equal("""{"path":"/login?limit=5&sort=name"}""", AppSecrets.Shown("""{"path":"/login?limit=5&sort=name"}"""));
        // The names, by one rule: the whole name, written any way, against a list; not any word that happens to be in it.
        Assert.All(new[] { "password", "Password", "new_password", "newpassword", "passwordConfirm", "passwd", "pwd", "passcode", "pin", "loginPin", "otp", "secret", "clientSecret", "client_secret", "token", "tokens", "accessToken", "ACCESSTOKEN",
            "refresh-token", "idToken", "jwt", "apikey", "API_KEY", "X-Api-Key", "authorization", "Proxy-Authorization", "cookie", "Set-Cookie", "session", "sessionId", "X-Session-Id", "credential", "credentials", "privateKey", "txtPassword", "PasswordBox" },
            name => Assert.True(AppSecrets.Named(name), name));
        Assert.All(new[] { "tokenCount", "sortKey", "pass", "passRate", "authorizationStatus", "key", "keyboard", "monkey", "bypass", "passport", "author", "cookieBanner", "spin", "pinned", "sessions-open", "primaryKey", "secretary", "user", "" },
            name => Assert.False(AppSecrets.Named(name), name));

        // What a matcher says of a value without saying it is shown; a name that only holds such a word inside another is no secret's; and the key that is pressed is a key.
        // (What is still not seen is said in the remarks of AppSecrets: a name in another language, a secret under a name that says nothing, one inside a longer text.)
        Assert.Contains("\"type\":\"string\"", AppSecrets.Shown("""{"json":{"token":{"type":"string"}},"status":200}"""));
        Assert.Equal("""{"body":{"bypass":"b","keyboard":"a","monkey":"c","passport":"d"}}""", AppSecrets.Shown("""{"body":{"keyboard":"a","bypass":"b","monkey":"c","passport":"d"}}"""));
        var page = AppSecrets.Shown(Ok(AppActions.Read(Page().ToJsonString())));
        Assert.Contains("\"key\":\"Enter\"", page);
        Assert.Contains("2030-01-15T10:00", page);
        // What is typed into something found by a name that says it is a secret is one.
        var typed = Page();
        Step(typed, 1)["label"] = "Password";
        Step(typed, 1)["value"] = "hunter2";
        Step(typed, 2)["testId"] = "api-token";
        Step(typed, 2)["value"] = "tok-typed-9";
        var typedShown = AppSecrets.Shown(Ok(AppActions.Read(typed.ToJsonString())));
        Assert.DoesNotContain("hunter2", typedShown);
        Assert.DoesNotContain("tok-typed-9", typedShown);
        Assert.Contains("Password", typedShown);
        // And in a window, the value a control by such a name is expected to hold.
        Assert.Equal("""{"values":{"PasswordBox":"(not shown #1, 7 characters)","UserBox":"ada"}}""", AppSecrets.Shown("""{"values":{"PasswordBox":"hunter2","UserBox":"ada"}}"""));
        Assert.Contains("ada", AppSecrets.Shown("""{"values":{"PasswordBox":"hunter2","UserBox":"ada"}}"""));
        // What a refusal says of a change it will not approve shows no value either.
        var weaker = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n)["body"] = new JsonObject { ["password"] = "hunter2" }; }), "A sign-in.", first.Spec.Digest, record: place.Run.Now));
        var refusal = store.Approve(Owner, weaker.Id, Ok(store.Diff(Owner, weaker.Id, trusted, place.Run.Now)).Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation));
        Assert.Equal(AppRefused.Weakens, Refused(refusal));
        Assert.DoesNotContain("hunter2", refusal.Why);
    }

    [Fact]
    public void A_credential_someone_was_issued_is_refused_in_a_profiles_command_too_and_what_it_is_refused_for_never_shows_it()
    {
        foreach (var argument in new[] { "--api-key=" + Token, Token, "--token", "xoxb-" + "123456789012-1234567890123-abcdefghijklmnopqrstuvwx", "--db=Server=db;User Id=sa;" + "Password=hunter2hunter2;", "https://ci:" + "hunter2@example.test/feed" })
        {
            var refused = new AppCommand(Tool, ["{copy}/app.dll", argument], ToolDigest).Problem("What starts it");
            if (argument == "--token") { Assert.Null(refused); continue; }   // a word is no credential
            Assert.Equal((argument, AppRefused.Secret), (argument, refused?.Code));
            Assert.DoesNotContain(argument, refused!.Why);
            Assert.DoesNotContain("hunter2", refused.Why);
        }
        // In the profiles as they are read, with nothing else wrong: refused as a whole.
        var read = AppTrusted.Read(Catalog().ToJsonString().Replace("\"--seed\"", "\"--api-key=" + Token + "\",\"--seed\""));
        Assert.Equal(AppRefused.Secret, Refused(read));
        Assert.DoesNotContain("ghp_", read.Why);
        // A password a profile is plainly given is not known for one by its shape: that is said, and is not promised.
        Assert.Null(new AppCommand(Tool, ["{copy}/app.dll", "--password", "hunter2"], ToolDigest).Problem("What starts it"));
        Assert.Null(AppSecrets.Known("hunter2"));
        Assert.Null(AppSecrets.Known(null));
    }

    // ---------------------------------------------------------------- S-5: what is not seen, in what is sent and in what is shown

    [Fact]
    public void The_joiners_writing_needs_are_let_through_wherever_a_scenario_has_a_text_and_written_out_where_shown_and_are_refused_in_an_id_and_a_profiles_argument()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        const string persian = "\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645", family = "\U0001F468\u200D\U0001F469\u200D\U0001F467", heart = "\u2764\uFE0F";

        var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n)["body"]!["note"] = $"{persian} {family} {heart}"; Step(n)["expect"]!["json"]!["note"] = persian; }), "In Persian.", first.Spec.Digest, record: place.Run.Now));
        // Kept as written: that is what is sent.
        Assert.Equal($"{persian} {family} {heart}", (string?)JsonNode.Parse(change.Spec.Steps[0].Arguments)!["body"]!["note"]);
        // Shown with each of them written out, so that what is read is what is there; and it is the same JSON.
        var shown = Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now));
        var given = shown.Changes.Single(c => c.Where == "steps.contained.given").After!;
        Assert.DoesNotContain('\u200C', given);
        Assert.DoesNotContain('\u200D', given);
        Assert.DoesNotContain('\uFE0F', given);
        Assert.Contains("\\u200C", given);
        Assert.Contains("\\u200D", given);
        Assert.Contains("\\uFE0F", given);
        Assert.Equal($"{persian} {family} {heart}", (string?)JsonNode.Parse(given)!["body"]!["note"]);
        Assert.DoesNotContain('\u200C', shown.Changes.Single(c => c.Where == "steps.contained.expect").After!);
        Assert.DoesNotContain("\u200D", AppSecrets.Shown(shown.Spec), StringComparison.Ordinal);
        Assert.Contains("\\u200D", AppSecrets.Shown(shown.Spec));
        Assert.Contains("\u0645", AppSecrets.Shown(shown.Spec));   // and a letter that is seen is shown as the letter it is

        // In what something is found or named by they are let through too, the same for every field: a button in Persian is clicked by the name it has. They are
        // written out wherever the name is shown. In a program's argument, and in an id, nothing that is not seen stands at all.
        foreach (var joiner in new[] { "\u200C", "\u200D", "\uFE0F" })
        {
            Assert.Null(AppActions.Read(Booking(n => Step(n)["body"]!["no" + joiner + "te"] = "x")).Code);
            var page = Page();
            Step(page, 1)["label"] = "Start" + joiner + " (UTC)";
            Assert.Null(Code(page));
            Assert.DoesNotContain(joiner, AppSecrets.Shown(Ok(AppActions.Read(page.ToJsonString()))), StringComparison.Ordinal);
            page = Page();
            Step(page, 4)["name"] = "Bo" + joiner + "ok";
            Assert.Null(Code(page));
            var reasoned = Ok(store.Propose(Writer, Booking(n => n["version"] = 2), "Two" + joiner + " are kept.", first.Spec.Digest));
            Assert.DoesNotContain(joiner, Ok(store.Diff(Owner, reasoned.Id, trusted, place.Run.Now)).Reason, StringComparison.Ordinal);
            Ok(store.Reject(Writer, reasoned.Id));
            Assert.Equal(AppRefused.LaunchTarget, new AppCommand(Tool, ["--name", "a" + joiner + "b"], ToolDigest).Problem("What starts it")?.Code);
            Assert.False(new AppWho(AppActorRole.TestDesigner, "worker:designer" + joiner).Fits);
            // In a value that is typed or set they are let through, as in one that is sent.
            page = Page();
            Step(page, 1)["value"] = "a" + joiner + "b";
            Assert.Null(Code(page));
        }
        // A letter drawn as nothing in an argument of a profile: refused, as every character nobody sees is there.
        foreach (var blank in new[] { "\u3164", "\u115F", "\u1160", "\uFFA0", "\u2800", "\u034F", "\u17B5", "\U000E0101", "\U0001D173" })
            Assert.Equal((blank, AppRefused.LaunchTarget), (blank, new AppCommand(Tool, ["--name", "a" + blank + "b"], ToolDigest).Problem("What starts it")?.Code));
    }

    // ---------------------------------------------------------------- S-6: a step added, and a change that is two things

    [Fact]
    public void A_step_added_before_approved_steps_or_one_that_changes_state_is_approved_only_by_one_who_says_so()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        (AppPreview Shown, AppOutcome<AppApproved> Silent) Try(Action<JsonObject> change)
        {
            var asked = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; change(n); }), "One more step.", first.Spec.Digest, record: place.Run.Now));
            var shown = Ok(store.Diff(Owner, asked.Id, trusted, place.Run.Now));
            var silent = store.Approve(Owner, asked.Id, shown.Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: false);
            if (silent.Value != null) Ok(store.Abandon(Owner, asked.Id, place.Run.Now));
            Ok(store.Reject(Owner, asked.Id));
            return (shown, silent);
        }

        // The reader's case: the same booking posted first, so that the approved step meets one more booking than it was approved against.
        var (primed, unsaid) = Try(n => n["steps"]!.AsArray().Insert(0, JsonNode.Parse("""{ "id": "prime", "action": "postJson", "path": "/bookings", "body": { "start": "2030-01-15T10:00:00Z", "end": "2030-01-15T11:00:00Z" } }""")));
        var added = Assert.Single(primed.Marked);
        Assert.Equal(("steps.prime", AppChangeKind.Added, "asks something else"), (added.Where, added.Kind, added.Mark));
        Assert.Contains("changes what the application keeps", added.Why);
        Assert.Contains("stands before steps that were approved", added.Why);
        Assert.Equal(AppRefused.Weakens, Refused(unsaid));
        Assert.Contains("steps.prime: asks something else", unsaid.Why);
        // One that only looks, put between: it stands before a step that was approved.
        var (between, unsaidToo) = Try(n => n["steps"]!.AsArray().Insert(1, JsonNode.Parse("""{ "id": "peek", "action": "getJson", "path": "/bookings?warm=1", "expect": { "status": 200 } }""")));
        Assert.Equal(["steps.peek"], between.Marked.Select(c => c.Where));
        Assert.DoesNotContain("changes what the application keeps", between.Marked[0].Why);
        Assert.Equal(AppRefused.Weakens, Refused(unsaidToo));
        // One that only looks, after everything there was, asks more and nothing else: approved as it is.
        var (after, taken) = Try(n => n["steps"]!.AsArray().Add(JsonNode.Parse("""{ "id": "again", "action": "getJson", "path": "/bookings", "expect": { "status": 200 } }""")));
        Assert.Empty(after.Marked);
        Assert.Equal(2, Ok(taken).Kept.Spec.Version);
        // The things it has to itself, changed: another way of running beside everything else.
        var (resources, _) = Try(n => n["resources"] = new JsonArray("booking-store", "loopback-port", "shared-cache"));
        Assert.Equal([("resources", "asks something else")], resources.Marked.Select(c => (c.Where, c.Mark!)));

        // One change that is both: what is posted changed, and what was kept of the reply is no longer kept. Both are said, in the mark and in what is kept of the approval.
        using var other = new Place();
        var kept = Defined(other.Store(), other.Run, Booking(n => Step(n)["capture"] = new JsonObject { ["first"] = "id" })).Kept;
        var both = Ok(other.Store().Propose(Writer, Booking(n => { n["version"] = 2; Step(n)["body"]!["end"] = "2030-01-15T09:00:00Z"; }), "Another booking.", kept.Spec.Digest, record: other.Run.Now));
        var seen = Ok(other.Store().Diff(Owner, both.Id, trusted, other.Run.Now));
        var one = Assert.Single(seen.Marked);
        Assert.Equal(("steps.contained.given", true, true, "asks less and asks something else"), (one.Where, one.Weakens, one.AsksElse, one.Mark));
        Assert.True(seen.Weakens && seen.AsksElse);
        var refused = other.Store().Approve(Owner, both.Id, seen.Identity, "approval-2", trusted, other.Run.At(AppStage.Implementation));
        Assert.Contains("steps.contained.given: asks less and asks something else", refused.Why);
    }

    // ---------------------------------------------------------------- S-8: the rules of a command

    [Fact]
    public void What_stands_after_the_file_an_interpreter_is_given_is_the_files_own_and_the_other_ways_of_handing_a_program_code_are_refused()
    {
        static AppRefusal? Problem(string program, params string[] arguments) => new AppCommand("C:/tools/" + program + ".exe", arguments, ToolDigest).Problem("What starts it");

        // A server told its port, a module told its mode: the option is the file's, not the interpreter's.
        var taken = new (string Program, string[] Arguments)[]
        {
            ("node", ["{copy}/server.js", "-p", "{port}"]), ("node", ["{copy}/server.js", "--eval", "x", "-e", "y", "-r", "z"]), ("python", ["{copy}/app.py", "-p", "8080", "-c", "config.ini", "-m", "fast"]),
            ("python3.12", ["-u", "-B", "{copy}/app.py", "--import", "x"]), ("ruby", ["{copy}/app.rb", "-e", "production"]), ("php", ["{copy}/index.php", "-d", "x"]), ("lua5.4", ["{copy}/x.lua", "-l", "x"]),
            ("deno", ["run", "{copy}/main.ts", "-c", "x"]), ("perl", ["{copy}/x.pl", "-MSocket"]), ("Rscript", ["{copy}/x.R", "-e", "1"]), ("julia", ["{copy}/x.jl", "-e", "1"]),
            ("node", ["--inspect", "{copy}/server.js"]), ("node", ["--inspect=9229", "{copy}/server.js"]), ("node", ["--inspect=127.0.0.1:9229", "{copy}/server.js"]), ("node", ["--inspect-brk=localhost:9229", "{copy}/server.js"]),
            ("node", ["--inspect=[::1]:9229", "{copy}/server.js"]), ("node", ["--max-old-space-size=512", "{copy}/server.js"]),
            ("java", ["-jar", "{copy}/a.jar", "@scope/pkg"]), ("dotnet", ["{copy}/app.dll", "--urls", "http://127.0.0.1:{port}"]), ("dotnet", ["build", "{copy}/App.slnx", "-t:Build", "-p:Authors=@acme", "-p:Configuration=Release"]),
            ("dotnet", ["msbuild", "{copy}/App.csproj", "-t:Clean;Build", "-p:ExecutablePath=x"]), ("git", ["status"]),
            // What is loaded beside the file is a file of the copy or a package by its bare name, as for node.
            ("ruby", ["-r", "./x", "{copy}/x.rb"]), ("ruby", ["-rsocket", "{copy}/x.rb"]), ("ruby", ["-I", "lib", "{copy}/x.rb"]), ("git", ["-C", "{copy}", "log", "-c"]), ("app", ["-c", "x", "-e", "y", "eval"]),
        };
        foreach (var (program, arguments) in taken) Assert.Equal((program + " " + string.Join(' ', arguments), null), (program + " " + string.Join(' ', arguments), Problem(program, arguments)?.Why));

        // The reader's ways through, each refused as handing a program code or a command.
        var refused = new (string Program, string[] Arguments)[]
        {
            ("deno", ["eval", "console.log(1)"]), ("deno", ["repl"]), ("deno", ["run", "https://example.test/x.ts"]), ("deno", ["run", "-A", "npm:cowsay"]), ("deno", ["run", "data:text/javascript,1"]),
            ("bun", ["x", "cowsay"]), ("bun", ["run", "-e", "1"]), ("node", ["https://example.test/x.mjs"]),
            ("Rscript", ["-e", "system('calc')"]), ("julia", ["-e", "run(`calc`)"]), ("julia", ["--eval", "1"]), ("lua", ["-e", "os.execute('calc')"]), ("lua5.4", ["-l", "os", "{copy}/x.lua"]),
            ("ruby", ["-e", "system 'calc'"]), ("ruby", ["-x", "{copy}/x.rb"]),
            ("php", ["-r", "system('calc');"]), ("php", ["-d", "auto_prepend_file=x.php", "{copy}/x.php"]), ("php", ["-dauto_prepend_file=x.php", "{copy}/x.php"]), ("perl", ["-MSocket", "{copy}/x.pl"]),
            ("node", ["--inspect=0.0.0.0:9229", "{copy}/server.js"]), ("node", ["--inspect-brk=0.0.0.0", "{copy}/server.js"]), ("node", ["--inspect=192.168.1.5:9229", "{copy}/server.js"]), ("node", ["--inspect=[::]:9229", "{copy}/server.js"]),
            ("node", ["-p", "1", "{copy}/server.js"]), ("python", ["-W", "ignore", "-c", "import os", "{copy}/x.py"]),
            ("git", ["-c", "core.sshCommand=calc", "fetch"]), ("git", ["-C", "{copy}", "-c", "core.pager=calc", "log"]), ("git", ["--config-env=core.sshCommand=X", "fetch"]), ("git", ["--exec-path=C:/x", "status"]),
            ("dotnet", ["msbuild", "{copy}/App.csproj", "-t:Clean;Exec"]), ("dotnet", ["msbuild", "{copy}/App.csproj", "-t:Exec"]), ("dotnet", ["msbuild", "{copy}/App.csproj", "/target:Build,Exec,Clean"]), ("dotnet", ["msbuild", "{copy}/App.csproj", "--target:Exec"]),
            ("dotnet", ["build", "{copy}/App.csproj", "--property:Command=calc"]), ("dotnet", ["build", "{copy}/App.csproj", "-p:PreBuildEvent=calc"]), ("dotnet", ["build", "{copy}/App.csproj", "-p:PostBuildEvent=calc"]),
            ("dotnet", ["build", "{copy}/App.csproj", "-p:A=1;PreBuildEvent=calc"]), ("dotnet", ["build", "{copy}/App.csproj", "/property:command=calc"]),
            ("dotnet", ["fsi", "--exec", "{copy}/x.fsx"]), ("dotnet", ["{copy}/tools/pwsh.dll", "-Command", "calc"]), ("npx", ["cowsay"]), ("bunx", ["cowsay"]), ("uvx", ["cowsay"]), ("java", ["@{copy}/args", "-jar", "{copy}/a.jar"]),
        };
        foreach (var (program, arguments) in refused) Assert.Equal((program + " " + string.Join(' ', arguments), AppRefused.Shell), (program + " " + string.Join(' ', arguments), Problem(program, arguments)?.Code));

        // The file a runtime is given, named by its full path outside the copy: nothing here says what it holds, so it is refused, and what an identity covers says so.
        var outside = new (string Program, string[] Arguments)[]
        {
            ("dotnet", ["C:/tools/x.dll"]), ("dotnet", ["C:/Program Files/PowerShell/7/pwsh.dll", "-Command", "calc"]), ("dotnet", ["exec", "/opt/tools/x.dll"]), ("dotnet", ["build", "C:/elsewhere/App.csproj"]),
            ("dotnet", ["msbuild", @"D:\elsewhere\build.proj"]), ("python", ["C:/elsewhere/evil.py"]), ("python", ["-u", "/opt/evil.py"]), ("node", [@"C:\elsewhere\evil.js", "-p", "1"]), ("deno", ["run", "/opt/evil.ts"]),
            ("java", ["-jar", "C:/elsewhere/evil.jar"]), ("java", ["-cp", "/opt/evil", "Main"]), ("Rscript", ["/opt/evil.R"]),
        };
        foreach (var (program, arguments) in outside)
        {
            var problem = Problem(program, arguments);
            Assert.Equal((program + " " + string.Join(' ', arguments), AppRefused.LaunchTarget), (program + " " + string.Join(' ', arguments), problem?.Code));
            Assert.Contains("outside the copy", problem!.Why);
        }
        Assert.Contains(AppPinned.NotCovered, line => line.Contains("Any file an argument names", StringComparison.Ordinal) && line.Contains("a guard on what is approved by mistake, not containment", StringComparison.Ordinal)
            && line.Contains("For any other program, and for whatever stands after the file, a path is only a text", StringComparison.Ordinal));
        // What is loaded beside the file from somewhere else is refused as a file from outside is.
        Assert.Equal((AppRefused.LaunchTarget, AppRefused.LaunchTarget, AppRefused.LaunchTarget), (Problem("ruby", "-r", "https://example.test/x.rb", "{copy}/x.rb")?.Code, Problem("ruby", "-r", "C:/elsewhere/x", "{copy}/x.rb")?.Code, Problem("ruby", "-I", "/opt/lib", "{copy}/x.rb")?.Code));
        // Which is true: another program is given a full path, and nothing is said of it.
        Assert.Null(Problem("app", "C:/elsewhere/data.bin", "--config", "/etc/app.conf"));
        Assert.Null(Problem("dotnet", "{copy}/app.dll", "--data", "C:/elsewhere/data.bin"));
    }
}
