using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppSpecs;

namespace LlamaTree.Tests;

/// <summary>
/// What a second independent reading of the approved scenarios and the trusted profiles found by trying it: who
/// approves and where the run stands were values a caller made; a scenario could be called what the store keeps
/// its own files under; a change of what is sent was not marked; a credential was kept and shown in clear; what an
/// identity leaves out was said nowhere; a kept file could be named as a device; the refused names and spellings
/// of a command read as a boundary; a note written too high made every reading stale for ever; and a character
/// nobody sees could stand in what a person approves.
/// </summary>
public class EngineeringApplicationSpecSecondReviewTests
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
        public string Scenarios(string collection = AppCollection.Disclosed) => Path.Combine(RunFolder, AppScenarioStore.FolderName, collection);
        public string Everything() => Directory.Exists(RunFolder) ? string.Join("\n", Directory.GetFiles(RunFolder, "*", SearchOption.AllDirectories).Select(File.ReadAllText)) : "";
        public void Dispose() => temp.Dispose();
    }

    private static JsonObject Step(JsonObject scenario, int step = 0) => scenario["steps"]![step]!.AsObject();

    // ---------------------------------------------------------------- 1: who approves, and where the run stands

    [Fact]
    public void Who_acts_is_read_from_the_run_or_made_by_the_persons_own_controls_and_no_caller_writes_it()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run, by: Designer).Kept;

        // Nothing outside makes one from a role and an id: there are the three ways, and no constructor.
        Assert.Empty(typeof(AppActor).GetConstructors());
        Assert.False(typeof(AppActor).IsAssignableTo(typeof(IEquatable<AppActor>)));   // no record: nothing is copied "with" another role

        // A caller that says it is the person is not the owner. It may read what is disclosed, and that is all.
        var says = AppActor.Of(place.Run.Run(), ReferenceActor.Person);
        Assert.NotEqual(AppActorRole.Owner, says.Role);
        Assert.False(says.Fits);
        Assert.Equal(first.Identity, Ok(store.Read(says, Name)).Identity);
        Assert.Equal(AppRefused.Withheld, Refused(place.Store(AppCollection.Withheld).Latest(says)));
        var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; }), "Two are kept.", first.Spec.Digest, record: place.Run.Now));
        var shown = Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now)).Identity;
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Approve(says, change.Id, shown, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Define(says, Page().ToJsonString(), "approval-2", trusted, place.Run.At(AppStage.Planning))));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Propose(says, Page().ToJsonString(), "A page.", null)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Clear(says)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(says, place.Run.Now)));
        Assert.Single(store.Proposals(Owner));

        // The owner is what the person's own controls make, and says where.
        var owner = AppActor.ByPerson("Scenarios: Approve");
        Assert.Equal((AppActorRole.Owner, ReferenceActor.Person, "Scenarios: Approve", null), (owner.Role, owner.Id, owner.Surface, owner.Run));
        Assert.True(owner.Fits);

        // Everyone else is who the run says, when it is read: someone who designs tests until they have a go at writing, and then one who writes.
        var run = place.Run.Run();
        Assert.Equal((AppActorRole.TestDesigner, RunId), (AppActor.Of(run, "worker:designer").Role, AppActor.Of(run, "worker:designer").Run));
        run.Attempts.Add(new EngineeringAttempt { AttemptId = "go-9", WorkerId = "designer", RoleId = "writer" });
        Assert.Equal(AppActorRole.Writer, AppActor.Of(run, "worker:designer").Role);
        // Reading the run gives nobody the owner's standing or LlamaTree's own, whatever the caller says its name is: such a one reads what is disclosed and does nothing.
        foreach (var claimed in new[] { ReferenceActor.Host, ReferenceActor.Person })
        {
            var claims = AppActor.Of(run, claimed);
            Assert.Equal((claimed, AppActorRole.Writer, false), (claimed, claims.Role, claims.Fits));
            Assert.Equal((claimed, AppRefused.NotAllowed), (claimed, Refused(store.Reconcile(claims, place.Run.Now))));
            Assert.Equal((claimed, AppRefused.NotAllowed), (claimed, Refused(store.Complete(claims, change.Id, place.Run.Now))));
            Assert.Equal((claimed, AppRefused.NotAllowed), (claimed, Refused(store.Abandon(claims, change.Id, place.Run.Now))));
            Assert.Equal((claimed, AppRefused.NotAllowed), (claimed, Refused(store.Approve(claims, change.Id, shown, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true))));
            Assert.Equal((claimed, AppRefused.Withheld), (claimed, Refused(place.Store(AppCollection.Withheld).Latest(claims))));
        }
        // LlamaTree itself is what its own scheduler makes, for the run it holds, and says which part of it acts.
        var host = AppActor.ByHost(run, "Scheduler: complete");
        Assert.Equal((AppActorRole.Host, ReferenceActor.Host, RunId, "Scheduler: complete", true), (host.Role, host.Id, host.Run, host.Surface, host.Fits));
        Assert.Empty(Ok(store.Reconcile(host, place.Run.Now)).SetAside);

        // And who someone is to one run says nothing of another's scenarios: a designer of another run approves nothing here.
        var elsewhere = Team();
        elsewhere.RunId = "run2";
        var stranger = AppActor.Of(elsewhere, "worker:designer-2");
        Assert.Equal(AppActorRole.TestDesigner, stranger.Role);
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Approve(stranger, change.Id, shown, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Diff(stranger, change.Id, trusted, place.Run.Now)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Use(AppActor.ByHost(elsewhere, "a test"), Name, trusted, place.Run.Now)));
        // Nor with a reading of their own run in hand: the store is of one run, and it is not theirs. Nothing is read by them either.
        var theirs = AppRunRecord.Of(elsewhere);
        Assert.Equal("run2", theirs.Run);
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Approve(stranger, change.Id, shown, "approval-2", trusted, theirs, weakens: true)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Diff(stranger, change.Id, trusted, theirs)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(AppActor.ByHost(elsewhere, "a test"), theirs)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Read(stranger, Name)));
        Assert.Equal(AppRefused.NotAllowed, Refused(place.Store(AppCollection.Withheld).Latest(stranger)));
        Assert.Empty(store.Proposals(stranger));
        // The control: the same change, shown the same, by a designer of this run.
        Assert.Equal(2, Ok(store.Approve(SecondDesigner, change.Id, Ok(store.Diff(SecondDesigner, change.Id, trusted, place.Run.Now)).Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true)).Kept.Spec.Version);

        // What is kept of who did something is a description, and is no one who acts.
        Assert.Equal(new AppWho(AppActorRole.Writer, "worker:w1"), change.By);
        Assert.Equal(typeof(AppWho), typeof(AppKept).GetProperty(nameof(AppKept.ApprovedBy))!.PropertyType);
    }

    [Fact]
    public void Where_the_run_stands_is_said_by_a_reading_of_the_run_and_a_record_made_by_hand_never_says_planned()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());

        // No caller sets it; a record that was read from no run says writing has begun.
        // Nor anything else of it: a record is made by reading a run and in no other way, and nothing of one is set afterwards, by a copy either.
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        Assert.All(typeof(AppRunRecord).GetConstructors(all), c => Assert.True(c.IsPrivate, c.ToString()));
        Assert.All(typeof(AppRunRecord).GetProperties(all).Where(p => p.Name != "EqualityContract"), p => Assert.True(p.SetMethod == null || p.SetMethod.IsPrivate, p.Name));
        Assert.Equal(["Approved", "History", "Identities", "Revision", "Run", "RunVersion", "Stage"], typeof(AppRunRecord).GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public).Select(p => p.Name).Order());
        var byHand = AppRunRecord.None;
        Assert.Equal((AppStage.Implementation, null), (byHand.Stage, byHand.Run));
        Assert.Equal((AppStage.Planning, RunId), (AppRunRecord.Of(Team()).Stage, AppRunRecord.Of(Team()).Run));
        Assert.Equal(AppStage.Implementation, AppRunRecord.Of(Team(writing: true)).Stage);
        // What the caller gave it to read is copied: changed afterwards, it is no part of the reading.
        var beside = new Dictionary<string, string> { ["a@1"] = "sha256:" + new string('1', 64) };
        var read = AppRunRecord.Of(Team(), beside);
        beside["a@1"] = "sha256:" + new string('2', 64);
        beside["b@1"] = "sha256:" + new string('3', 64);
        Assert.Equal(["sha256:" + new string('1', 64)], read.Identities.Values);

        // So nothing is defined on one person's word with a record made by hand, by anyone.
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Define(Owner, Booking(), "approval-1", trusted, byHand)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Define(Designer, Booking(), "approval-1", trusted, AppRunRecord.None)));
        Assert.Contains("read from no run", store.Define(Owner, Booking(), "approval-1", trusted, byHand).Why);
        Assert.Empty(store.Proposals(Owner));
        // And a record read from no run is nothing a change is written against, shown against or kept by, whoever asks.
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Propose(Owner, Booking(), "A reason.", null, record: byHand)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Current(Host, byHand)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(Owner, byHand)));
        Assert.Empty(store.Proposals(Owner));

        // Writing has begun in the run. A designer proposes a new scenario and approves it themselves: refused, whatever the caller says beside it.
        place.Run.Stage = AppStage.Implementation;
        var own = Ok(store.Propose(Designer, Page().ToJsonString(), "The page.", null, record: place.Run.Now));
        var shown = Ok(store.Diff(Designer, own.Id, trusted, place.Run.Now)).Identity;
        Assert.Equal(AppRefused.SameReviewer, Refused(store.Approve(Designer, own.Id, shown, "approval-1", trusted, place.Run.Now)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Approve(Designer, own.Id, shown, "approval-1", trusted, byHand)));   // a record read from no run approves nothing at all
#pragma warning disable CS0618   // the call that still says a stage: what it says is not gone by
        Assert.Equal(AppRefused.SameReviewer, Refused(store.Define(Designer, Booking(), "approval-1", trusted, AppStage.Planning, place.Run.Now)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Define(Owner, Booking(), "approval-1", trusted, AppStage.Planning, byHand)));   // nor does a record read from no run define anything
#pragma warning restore CS0618
        Assert.Null(Assert.Single(store.Proposals(Owner)).Approving);
        // Someone else approves it, and what is kept says the stage the run was at.
        var given = Ok(store.Approve(SecondDesigner, own.Id, Ok(store.Diff(SecondDesigner, own.Id, trusted, place.Run.Now)).Identity, "approval-1", trusted, place.Run.Now));
        Assert.Equal(AppStage.Implementation, given.Kept.Stage);

        // The control: while the run is planned, by its own reading, whoever defines a scenario approves it.
        using var planned = new Place();
        Assert.Equal(AppStage.Planning, Ok(planned.Store().Define(Designer, Booking(), "approval-1", trusted, planned.Run.Now)).Kept.Stage);
    }

    // ---------------------------------------------------------------- 2: the store's own names

    [Fact]
    public void A_scenario_is_never_called_what_the_store_keeps_its_own_files_under()
    {
        foreach (var (id, collection) in new[]
                 {
                     ("reconciled.json", AppCollection.Disclosed), ("RECONCILED.JSON", AppCollection.Disclosed), ("Reconciled.Json", AppCollection.Disclosed), ("scenario.json", AppCollection.Disclosed),
                     ("kept.json", AppCollection.Disclosed), ("booking.json", AppCollection.Disclosed), ("x.lock", AppCollection.Disclosed), ("x.LOCK", AppCollection.Disclosed), ("booking.bak", AppCollection.Disclosed),
                     ("booking.tmp", AppCollection.Disclosed), ("booking.Tmp", AppCollection.Disclosed), ("approved", AppCollection.Disclosed), ("Approved", AppCollection.Disclosed), ("app-scenarios", AppCollection.Disclosed),
                     ("disclosed", AppCollection.Disclosed), ("withheld", AppCollection.Disclosed), ("held.reconciled.json", AppCollection.Withheld), ("held.x.lock", AppCollection.Withheld), ("held.approved", AppCollection.Withheld),
                 })
        {
            using var place = new Place();
            var store = place.Store(collection);
            AppOutcome<AppApproved>? defined = null;
            var thrown = Record.Exception(() => defined = store.Define(Owner, Booking(n => n["id"] = id), "approval-1", Trusted(), place.Run.Now));
            Assert.True(thrown == null, $"{id}: {thrown?.GetType().Name}");
            Assert.Equal((id, FactProblem.Invalid), (id, Refused(defined!)));
            Assert.Equal((id, FactProblem.Invalid), (id, Refused(store.Propose(collection == AppCollection.Withheld ? Designer : Writer, Booking(n => n["id"] = id), "A reason.", null))));
            Assert.False(Directory.Exists(Path.Combine(place.Scenarios(collection), id)), id);
            // And the store goes on as it was: a scenario is defined, kept and brought in step after it.
            var name = collection == AppCollection.Withheld ? "held.booking" : Name;
            Defined(store, place.Run, Booking(n => n["id"] = name));
            Assert.Empty(Ok(store.Reconcile(Host, place.Run.Now)).SetAside);
            Assert.Equal(name, Assert.Single(Ok(store.Current(Host, place.Run.Now))).Spec.Id);
        }
        // Names that only resemble them are scenarios like any other.
        foreach (var id in new[] { "v1", "reconciled", "json", "booking.json.v2", "lock", "x.locked", "approved.bookings" })
        {
            using var place = new Place();
            Assert.Equal(id, Defined(place.Store(), place.Run, Booking(n => n["id"] = id)).Kept.Spec.Id);
            Assert.Empty(Ok(place.Store().Reconcile(Host, place.Run.Now)).SetAside);
        }
    }

    // ---------------------------------------------------------------- 3: what is sent

    [Fact]
    public void A_change_of_what_a_step_sends_is_marked_as_asking_something_else_and_approved_only_by_one_who_says_so()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        place.Run.Stage = AppStage.Implementation;

        // The request goes somewhere that answers anything, with nothing in it: every expectation is word for word what it was.
        var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n)["path"] = "/health"; Step(n)["body"] = new JsonObject(); }), "Another request.", first.Spec.Digest, record: place.Run.Now));
        var shown = Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now));
        var sent = Assert.Single(shown.Changes, c => c.Where == "steps.contained.given");
        Assert.Equal((true, false, true, "asks something else"), (sent.AsksElse, sent.Weakens, sent.Marked, sent.Mark));
        Assert.Equal((true, false), (shown.AsksElse, shown.Weakens));
        Assert.Equal(["steps.contained.given"], shown.Marked.Select(c => c.Where));
        Assert.Contains("/health", sent.After);
        // It is approved only by an approval that says it was shown that, as a change that asks less is.
        var refused = store.Approve(Owner, change.Id, shown.Identity, "approval-2", trusted, place.Run.Now);
        Assert.Equal(AppRefused.Weakens, Refused(refused));
        Assert.Contains("steps.contained.given: asks something else", refused.Why);
        Assert.Null(Assert.Single(store.Proposals(Owner)).Approving);
        // What the owner approved is the owner's to replace; said knowing it, it is kept, and what is kept says where.
        var kept = Ok(Approving(store, place.Run, Owner, change.Id, "approval-2", trusted, AppStage.Implementation, weakens: true)).Kept;
        Assert.Equal(["steps.contained.given"], kept.Weakens);
        // The mark is part of what was shown: an identity of the change without it is not this one's.
        Assert.Contains("asksElse", typeof(AppChange).GetProperties().Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]));
    }

    [Fact]
    public void What_is_asked_in_place_of_what_was_asked_is_marked_wherever_it_is_and_what_only_asks_the_same_is_not()
    {
        static AppSpec Read(string json) => Ok(AppActions.Read(json));
        static string Full(Action<JsonObject>? change = null) => Booking(n =>
        {
            Step(n)["capture"] = new JsonObject { ["first"] = "id" };
            Step(n)["timeoutSeconds"] = 5;
            change?.Invoke(n);
        });
        (string Else, string Less) Marked(string before, string after)
        {
            var changes = AppDiff.Between(Read(before), Read(after));
            // How it is said beside the change is what it is: one mark, the other, or both.
            Assert.All(changes, c => Assert.Equal((c.Where, c.Weakens && c.AsksElse ? "asks less and asks something else" : c.Weakens ? "asks less" : c.AsksElse ? "asks something else" : null), (c.Where, c.Mark)));
            return (string.Join(" ", changes.Where(c => c.AsksElse).Select(c => c.Where)), string.Join(" ", changes.Where(c => c.Weakens).Select(c => c.Where)));
        }

        var other = new (string What, Action<JsonObject> Change, string Where)[]
        {
            ("another path", n => Step(n)["path"] = "/health", "steps.contained.given"),
            ("a query added to the path", n => Step(n, 1)["path"] = "/bookings?limit=0", "steps.unchanged.given"),
            ("an empty body", n => Step(n)["body"] = new JsonObject(), "steps.contained.given"),
            ("one field of the body changed", n => Step(n)["body"]!["end"] = "2030-01-15T09:00:00Z", "steps.contained.given"),
            ("a field added to the body", n => Step(n)["body"]!["dryRun"] = true, "steps.contained.given"),
            ("another method", n => { Step(n, 1)["action"] = "postJson"; Step(n, 1)["body"] = new JsonObject(); }, "steps.unchanged.action steps.unchanged.given"),
            ("another seed", n => n["fixture"] = "empty", "fixture"),
            ("the steps in another order", n => { var steps = n["steps"]!.AsArray(); var last = steps[1]!; steps.RemoveAt(1); steps.Insert(0, last); }, "steps"),
            // A step added is not only "more": one that stands before approved steps, or that changes what the application keeps, changes what they meet.
            ("a step that only looks, added before the others", n => n["steps"]!.AsArray().Insert(0, JsonNode.Parse("""{ "id": "prime", "action": "getJson", "path": "/bookings?warm=1", "expect": { "status": 200 } }""")), "steps.prime"),
            ("a step that posts, added between", n => n["steps"]!.AsArray().Insert(1, JsonNode.Parse("""{ "id": "clear", "action": "postJson", "path": "/reset", "body": { "a": 1 }, "expect": { "status": 200 } }""")), "steps.clear"),
            ("a step that posts, added after the others", n => n["steps"]!.AsArray().Add(JsonNode.Parse("""{ "id": "more", "action": "postJson", "path": "/bookings", "body": { "a": 1 }, "expect": { "status": 201 } }""")), "steps.more"),
            ("other things it has to itself", n => n["resources"] = new JsonArray("booking-store"), "resources"),
        };
        foreach (var (what, change, where) in other) Assert.Equal((what, where, ""), (what, Marked(Full(), Full(change)).Else, Marked(Full(), Full(change)).Less));

        // What asks the same is not marked: the same request written in another order of its fields, less time, one more value kept.
        var same = new (string What, Action<JsonObject> Change)[]
        {
            ("the body's fields in another order", n => Step(n)["body"] = new JsonObject([.. Step(n)["body"]!.AsObject().Reverse().Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))])),
            ("less time for a step", n => Step(n)["timeoutSeconds"] = 2),
            ("a value captured as well", n => Step(n)["capture"]!["second"] = "code"),
            ("a step added after the others", n => n["steps"]!.AsArray().Add(JsonNode.Parse("""{ "id": "again", "action": "getJson", "path": "/bookings", "expect": { "status": 200 } }"""))),
            ("one expectation more", n => Step(n)["expect"]!["json"]!["status"] = "refused"),
        };
        foreach (var (what, change) in same) Assert.Equal((what, "", ""), (what, Marked(Full(), Full(change)).Else, Marked(Full(), Full(change)).Less));
        // More time is asking less, and is said as that; with another request beside it the one change is both, and says both.
        Assert.Equal(("", "steps.contained.given"), Marked(Full(), Full(n => Step(n)["timeoutSeconds"] = 20)));
        Assert.Equal(("steps.contained.given", "steps.contained.given"), Marked(Full(), Full(n => { Step(n)["timeoutSeconds"] = 20; Step(n)["path"] = "/health"; })));
        Assert.Equal(("steps.contained.given", "steps.contained.given"), Marked(Full(), Full(n => { Step(n).Remove("capture"); Step(n)["body"]!["end"] = "2030-01-15T09:00:00Z"; })));
        // Required made optional on another seed: each is its own change, and each is said.
        Assert.Equal(("fixture", "required"), Marked(Full(), Full(n => { n["required"] = false; n["fixture"] = "empty"; })));
        // An older program or seed than the version before ran with is another thing asked of, and says which.
        var older = AppDiff.Between(Read(Full(n => { n["fixtureVersion"] = 3; n["profileVersion"] = 2; n["driverVersion"] = 2; })), Read(Full(n => { n["fixtureVersion"] = 2; n["profileVersion"] = 1; n["driverVersion"] = 1; })));
        Assert.Equal(["profileVersion", "driverVersion", "fixtureVersion"], older.Where(c => c.AsksElse).Select(c => c.Where));
        Assert.Contains("Version 2 of the fixture one-booking-0900-1200-utc", older.Single(c => c.Where == "fixtureVersion").Why);
        Assert.Contains("version 3", older.Single(c => c.Where == "fixtureVersion").Why);
        Assert.DoesNotContain(AppDiff.Between(Read(Full(n => n["fixtureVersion"] = 2)), Read(Full(n => n["fixtureVersion"] = 3))), c => c.Marked);   // a newer one is part of the identity, and is not marked

        // On a page and in a window: another control, another value typed, another key.
        (string, string) Page(Action<JsonObject> change) { var after = AppSpecs.Page(); change(after); return Marked(AppSpecs.Page().ToJsonString(), after.ToJsonString()); }
        Assert.Equal(("steps.start.given", ""), Page(n => Step(n, 1)["label"] = "End (UTC)"));
        Assert.Equal(("steps.start.given", ""), Page(n => Step(n, 1)["value"] = "2030-01-15T13:00"));
        Assert.Equal(("steps.send.given", ""), Page(n => Step(n, 3)["key"] = "Escape"));
        Assert.Equal(("steps.book.given", ""), Page(n => Step(n, 4)["name"] = "Cancel"));
        Assert.Equal(("steps.open.given", ""), Page(n => Step(n)["path"] = "/about"));
        (string, string) Window(Action<JsonObject> change) { var after = AppSpecs.Window(); change(after); return Marked(AppSpecs.Window().ToJsonString(), after.ToJsonString()); }
        Assert.Equal(("steps.submit.given", ""), Window(n => Step(n, 1)["automationId"] = "BookingCancel"));
        Assert.Equal(("steps.pick.given", ""), Window(n => Step(n, 2)["item"] = "13:00 to 14:00"));
        // A first version follows nothing: nothing is asked in place of anything.
        Assert.DoesNotContain(AppDiff.Between(null, Read(Full())), c => c.Marked);
    }

    // ---------------------------------------------------------------- 4: credentials

    [Fact]
    public void A_credential_in_a_scenario_or_in_its_reason_is_refused_with_its_place_said_and_is_never_kept()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;

        var cases = new (string What, Action<JsonObject> Change, string? Reason, string Where)[]
        {
            ("a token in a body", n => Step(n)["body"]!["token"] = Token, "Sign in first.", "steps.contained.body.token"),
            ("a token under any name", n => Step(n)["body"]!["note"] = "use " + Token, "Sign in first.", "steps.contained.body.note"),
            ("a token deep in a body", n => Step(n)["body"]!["auth"] = new JsonObject { ["list"] = new JsonArray(new JsonObject { ["api_key"] = Token }) }, "Sign in first.", "steps.contained.body.auth.list[0].api_key"),
            ("a token as the name of a field", n => Step(n)["body"]![Token] = 1, "Sign in first.", "A name in steps.contained.body"),
            ("a token expected back", n => Step(n, 1)["expect"]!["json"]!["echo"] = "Bearer " + Token, "Sign in first.", "steps.unchanged.expect.json.echo"),
            ("a token in the path", n => Step(n, 1)["path"] = "/bookings?access_token=" + Token, "Sign in first.", "steps.unchanged.path"),
            ("a token in the reason", _ => { }, "Use " + Token + " to sign in.", "The reason"),
            ("a token as a step's name", n => Step(n, 1)["id"] = Token, "Sign in first.", "The name of step 2"),
            ("a token as the scenario's name", n => n["id"] = Token, "Sign in first.", "The scenario's name"),
            // Every shape that is known as one someone was issued, each built here from its parts so that no file of this repository holds one.
            ("a key id of a cloud account", n => Step(n)["body"]!["k"] = "AKIA" + "IOSFODNN7EXAMPLE", "Sign in first.", "steps.contained.body.k"),
            ("a chat token", n => Step(n)["body"]!["k"] = "xoxb-" + "123456789012-1234567890123-abcdefghijklmnopqrstuvwx", "Sign in first.", "steps.contained.body.k"),
            ("a payment key", n => Step(n)["body"]!["k"] = "sk_live_" + "4eC39HqLyjWDarjtT1zdp7dc", "Sign in first.", "steps.contained.body.k"),
            ("a signed token of three parts", n => Step(n)["body"]!["jwt"] = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9" + ".eyJzdWIiOiIxMjM0NTY3ODkwIn0" + ".SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c", "Sign in first.", "steps.contained.body.jwt"),
            ("a private key's first line", n => Step(n)["body"]!["pem"] = "-----BEGIN RSA " + "PRIVATE KEY-----\nMIIEpAIBAAKCAQEAu1SU1LfVLPHCozMxH2Mo4lgOEePzNm0tRgeLezV6ffAt0gunVTLw7onLRnrq0", "Sign in first.", "steps.contained.body.pem"),
            ("an address with a name and a password", n => Step(n)["body"]!["callback"] = "https://admin:" + "hunter2@example.test/hook", "Sign in first.", "steps.contained.body.callback"),
            ("a connection string with its password", n => Step(n)["body"]!["db"] = "Server=db;User Id=sa;" + "Password=hunter2hunter2;", "Sign in first.", "steps.contained.body.db"),
            ("a connection string with an account's key", n => Step(n)["body"]!["store"] = "DefaultEndpointsProtocol=https;AccountName=a;" + "AccountKey=abcd1234efgh5678==", "Sign in first.", "steps.contained.body.store"),
        };
        foreach (var (what, change, reason, where) in cases)
        {
            var json = Booking(n => { n["version"] = 2; change(n); });
            var asked = store.Propose(Writer, json, reason, first.Spec.Digest, record: place.Run.Now);
            Assert.Equal((what, AppRefused.Secret), (what, Refused(asked)));
            Assert.Contains(where, asked.Why);
            // The place is said, never the text.
            Assert.DoesNotContain("ghp_", asked.Why);
            Assert.DoesNotContain("hunter2", asked.Why);
            Assert.DoesNotContain("abcd1234", asked.Why);
        }
        // Defining is asking and approving in one: refused the same, and nothing of it is anywhere in the run's folder.
        using var other = new Place();
        var defined = other.Store().Define(Owner, Booking(n => Step(n)["body"]!["token"] = Token), "approval-1", trusted, other.Run.Now, reason: "With " + Token);
        Assert.Equal(AppRefused.Secret, Refused(defined));
        // The name of the example a scenario explains is a text of it too.
        var explained = other.Store().Propose(Writer, Booking(), "A reason.", null, Token, [Token]);
        Assert.Equal(AppRefused.Secret, Refused(explained));
        Assert.Contains("The name of the example", explained.Why);
        Assert.DoesNotContain("ghp_", explained.Why);
        Assert.DoesNotContain("ghp_", other.Everything() + place.Everything());
        Assert.DoesNotContain("hunter2", place.Everything());
        Assert.Empty(store.Proposals(Owner));
        // What it is refused for is said, with what there is to do instead: nothing yet.
        Assert.Contains("no way yet", defined.Why);

        // The control: the same scenario and the same reason without one are kept.
        Assert.Equal(2, Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n)["body"]!["note"] = "no sign-in is needed"; }), "Sign in first.", first.Spec.Digest, record: place.Run.Now)).Spec.Version);
    }

    // ---------------------------------------------------------------- 5: what an identity covers

    [Fact]
    public void What_an_identity_covers_and_what_it_leaves_out_are_said_for_showing_and_every_field_of_what_is_trusted_is_in_it()
    {
        // What it leaves out, each said: the window shows these beside an identity.
        foreach (var said in new[] { "environment variables", "working folder", "Only the one executable is hashed", "declared", "judge", "inside the copy" })
            Assert.Contains(AppPinned.NotCovered, line => line.Contains(said, StringComparison.Ordinal));
        foreach (var said in new[] { "The scenario", "The profile", "The driver", "The fixture" })
            Assert.Contains(AppPinned.Covered, line => line.StartsWith(said, StringComparison.Ordinal));
        Assert.All(AppPinned.Covered.Concat(AppPinned.NotCovered), line => Assert.True(line.Length > 20 && line.EndsWith('.') && AppText.Shown(line) == line, line));

        // And nothing a profile, a driver or a fixture holds is outside it: every property of each, changed alone, is another identity.
        static AppPinned Pinned(Action<JsonObject>? catalog = null) => Ok(Trusted(catalog).Pin(Ok(AppActions.Read(Booking()))));
        var first = Pinned();
        var digest = "sha256:" + new string('7', 64);
        var changes = new Dictionary<string, Action<JsonObject>>
        {
            ["profiles.version"] = c => c["profiles"]![0]!["version"] = 2,
            ["profiles.drivers"] = c => { c["profiles"]![0]!["drivers"] = new JsonArray("http"); c["profiles"]![0]!["kind"] = "api"; c["profiles"]![0]!["resources"] = new JsonArray("booking-store", "loopback-port", "clock"); },
            ["profiles.build"] = c => c["profiles"]![0]!["build"]!["arguments"]!.AsArray().Add("--no-restore"),
            ["profiles.build.digest"] = c => c["profiles"]![0]!["build"]!["digest"] = digest,
            ["profiles.build.executable"] = c => c["profiles"]![0]!["build"]!["executable"] = OtherTool,
            ["profiles.launch"] = c => c["profiles"]![0]!["launch"]!["arguments"]!.AsArray().Add("--verbose"),
            ["profiles.launch.digest"] = c => c["profiles"]![0]!["launch"]!["digest"] = digest,
            ["profiles.launch.executable"] = c => c["profiles"]![0]!["launch"]!["executable"] = OtherTool,
            ["profiles.fixtures"] = c => c["profiles"]![0]!["fixtures"] = new JsonArray("one-booking-0900-1200-utc"),
            ["profiles.resources"] = c => c["profiles"]![0]!["resources"]!.AsArray().Add("clock"),
            ["profiles.cleanup"] = c => c["profiles"]![0]!["cleanup"] = new JsonArray("stopProcess"),
            ["profiles.files"] = c => c["profiles"]![0]!["files"] = new JsonArray(new JsonObject { ["name"] = "appsettings.json", ["digest"] = digest }),
            ["drivers.version"] = c => c["drivers"]![0]!["version"] = 2,
            ["drivers.build"] = c => c["drivers"]![0]!["build"] = digest,
            ["drivers.resources"] = c => c["drivers"]![0]!["resources"] = new JsonArray("clock"),
            ["drivers.cleanup"] = c => c["drivers"]![0]!["cleanup"] = new JsonArray("releasePort"),
            ["fixtures.version"] = c => c["fixtures"]![0]!["version"] = 2,
            ["fixtures.files"] = c => c["fixtures"]![0]!["files"] = new JsonArray(new JsonObject { ["name"] = "seed.json", ["digest"] = digest }),
        };
        foreach (var (what, change) in changes) Assert.NotEqual((what, first.Identity), (what, Pinned(change).Identity));
        // Every property the three are written with is among those changed (their names and kinds are what a scenario finds them by).
        var catalog = Catalog();
        foreach (var list in new[] { "profiles", "drivers", "fixtures" })
            foreach (var property in catalog[list]![0]!.AsObject().Select(p => p.Key).Except(["id", "kind"]))
                Assert.Contains(changes.Keys, k => k == list + "." + property || k.StartsWith(list + "." + property + ".", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- 6: kept files

    [Fact]
    public void A_kept_file_is_named_as_a_file_on_every_system_and_is_there_as_one_when_the_profiles_are_loaded()
    {
        const string nothing = "sha256:e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";   // the digest of no bytes at all
        static JsonArray Files(params string[] names) => new([.. names.Select(n => (JsonNode)new JsonObject { ["name"] = n, ["digest"] = nothing })]);
        foreach (var name in new[] { "nul", "NUL", "nul.txt", "Nul.json", "con", "con.seed.json", "aux.json", "prn", "com1", "COM9.txt", "lpt1.json", "conin$", "a.", "seed.json." })
        {
            var catalog = Catalog();
            catalog["profiles"]![0]!["files"] = Files(name);
            Assert.Equal((name, FactProblem.Invalid), (name, Refused(AppTrusted.Read(catalog.ToJsonString()))));
            catalog = Catalog();
            catalog["fixtures"]![0]!["files"] = Files(name);
            Assert.Equal((name, FactProblem.Invalid), (name, Refused(AppTrusted.Read(catalog.ToJsonString()))));
        }
        // Two names some systems keep as one file are one name.
        foreach (var pair in new[] { new[] { "seed.json", "Seed.JSON" }, ["a", "A"] })
            Assert.Equal(FactProblem.Invalid, Refused(AppTrusted.Read(Written(c => c["fixtures"]![0]!["files"] = Files(pair)))));
        // Names that only resemble a device's are files' names.
        Trusted(c => c["fixtures"]![0]!["files"] = Files("console.json", "null.json", "com10.json", "nullable", "a.b"));

        // Loaded, a kept file is a file of its own that is there: a folder under its name, or nothing, is refused even with the digest of nothing beside it.
        using var temp = new TempFolder();
        var folder = Path.Combine(temp.Path, "trusted");
        Directory.CreateDirectory(folder);
        string Loaded(params string[] names)
        {
            File.WriteAllText(Path.Combine(folder, AppTrusted.CatalogFile), Written(c => c["fixtures"]![0]!["files"] = Files(names)));
            var load = Task.Run(() => AppTrusted.Load(folder, []));
            Assert.True(load.Wait(TimeSpan.FromSeconds(20)), "Loading waited on something that is no file.");
            return load.Result.Value != null ? "loaded" : load.Result.Code!;
        }
        Assert.Equal(AppRefused.ChangedSinceKept, Loaded("seed.json"));                       // not there
        Directory.CreateDirectory(Path.Combine(folder, "seed.json"));
        Assert.Equal(AppRefused.ChangedSinceKept, Loaded("seed.json"));                       // a folder
        Directory.Delete(Path.Combine(folder, "seed.json"));
        File.WriteAllBytes(Path.Combine(folder, "seed.json"), []);
        Assert.Equal("loaded", Loaded("seed.json"));                                          // the control: an empty file is a file
        Assert.Equal(FactProblem.Invalid, Loaded("nul"));                                     // never opened: the name is refused before anything is read
        // A link under the name is not the file that was approved, wherever it leads.
        var elsewhere = Path.Combine(temp.Path, "elsewhere.json");
        File.WriteAllBytes(elsewhere, []);
        try { File.CreateSymbolicLink(Path.Combine(folder, "linked.json"), elsewhere); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }   // this account may make no links here: said by leaving the case out
        Assert.Equal(AppRefused.ChangedSinceKept, Loaded("linked.json"));
        Assert.True(AppExecutables.Regular(Path.Combine(folder, "seed.json")) && !AppExecutables.Regular(Path.Combine(folder, "linked.json")) && !AppExecutables.Regular(folder));
    }

    private static string Written(Action<JsonObject> change)
    {
        var catalog = Catalog();
        change(catalog);
        return catalog.ToJsonString();
    }

    // ---------------------------------------------------------------- 7: commands

    [Fact]
    public void The_spellings_that_hand_a_program_code_are_refused_and_what_an_approved_profile_runs_is_not_contained_by_them()
    {
        static string P(string exe, params string[] args) => new AppCommand(exe, args, ToolDigest).Problem("What starts it")?.Code ?? "accepted";

        // An interpreter known by name is given no code, and nothing to load before its file, in any spelling known.
        foreach (var exe in new[] { @"C:\tools\python.exe", @"C:\tools\node.exe", "/usr/bin/python3", "/usr/bin/node" })
            foreach (var args in new[]
                     {
                         new[] { "--eval=1" }, ["--eval", "1"], ["--EVAL=1"], ["--print=1"], ["-e1"], ["-c1"], ["-ic", "x"], ["-i"], ["-m", "pdb", "{copy}/x.py"], ["-mtimeit"], ["-r", "x"], ["-r./x"],
                         ["-"], ["--require", "x"], ["--require=x"], ["--import", "x"], ["--import=x"], ["--loader=x"], ["-u", "-c", "1", "{copy}/server.py"], ["-W", "ignore", "-e", "1", "{copy}/server.js"],
                     })
                Assert.Equal((exe, string.Join(" ", args), AppRefused.Shell), (exe, string.Join(" ", args), P(exe, args)));
        // The control: the same programs with a file of the copy and options that hand them nothing.
        Assert.Equal("accepted", P(@"C:\tools\python.exe", "-u", "-B", "{copy}/server.py", "--port", "{port}"));
        // And what stands after the file is the file's own: a server told its port, or handed its own "-c", is not an interpreter handed code.
        Assert.Equal("accepted", P(@"C:\tools\python.exe", "{copy}/server.py", "-c", "1"));
        Assert.Equal("accepted", P("/usr/bin/node", "{copy}/server.js", "-p", "{port}"));
        Assert.Equal("accepted", P(@"C:\tools\node.exe", "--max-old-space-size=512", "{copy}/server.js", "--store={store}"));

        // For any program: a file of more arguments, a command run through a build, and a ".." part wherever it stands in an argument.
        foreach (var (args, code) in new[]
                 {
                     (new[] { "@build.rsp" }, AppRefused.Shell), (["@..\\rsp"], AppRefused.LaunchTarget), (["build", "@{copy}/x.rsp"], AppRefused.Shell),
                     (["build", "-t:Exec", "-p:Command=calc"], AppRefused.Shell), (["msbuild", "/t:exec"], AppRefused.Shell), (["build", "-p:Command=calc"], AppRefused.Shell), (["build", "-property:command=calc"], AppRefused.Shell),
                     (["-I../outside"], AppRefused.LaunchTarget), (["-o..\\out"], AppRefused.LaunchTarget), (["\"..\\y\""], AppRefused.LaunchTarget), (["x ..\\y"], AppRefused.LaunchTarget), (["--dir=../outside"], AppRefused.LaunchTarget),
                     (["{copy}/../x"], AppRefused.LaunchTarget), (["{copy}/a/.."], AppRefused.LaunchTarget),
                 })
            Assert.Equal((string.Join(" ", args), code), (string.Join(" ", args), P(@"C:\tools\dotnet.exe", args)));
        Assert.Equal("accepted", P(@"C:\tools\dotnet.exe", "build", "{copy}/Booking.slnx", "-p:Configuration=Release", "-t:Build", "-p:Version=1..2"));
        Assert.Equal("accepted", P(@"C:\tools\app.exe", "--version=1..2", "a...b", "Please wait.."));
        // A module run as the program is one that serves or runs the copy, by its name; one that runs code from its arguments or stops at a prompt is none.
        Assert.Equal("accepted", P(@"C:\tools\python.exe", "-m", "http.server", "{port}"));

        // A program's name: written in look-alike characters, written with its extension twice, or the name of a device.
        foreach (var (exe, code) in new[]
                 {
                     (@"C:\tools\ｃｍｄ.exe", AppRefused.LaunchTarget), (@"C:\tools\ｐｙｔｈｏｎ.exe", AppRefused.LaunchTarget), ("C:\\tools\\cm\u200Bd.exe", AppRefused.LaunchTarget), ("C:\\tools\\dotne\u0301t.exe", AppRefused.LaunchTarget),
                     (@"C:\tools\cmd.EXE.exe", AppRefused.Shell), (@"C:\tools\cmd.exe.com", AppRefused.Shell), (@"C:\tools\powershell.exe.exe.exe", AppRefused.Shell), (@"C:\tools\run.cmd.exe", AppRefused.Shell),
                     (@"C:\tools\CON", AppRefused.LaunchTarget), (@"C:\tools\nul.exe", AppRefused.LaunchTarget), (@"C:\tools\com1.exe", AppRefused.LaunchTarget), ("{copy}/bin/aux.exe", AppRefused.LaunchTarget),
                     (@"C:\tools\pwsh-preview.exe", AppRefused.Shell), (@"C:\tools\git-bash.exe", AppRefused.Shell), (@"C:\tools\wt.exe", AppRefused.Shell), (@"C:\tools\runas.exe", AppRefused.Shell),
                     ("/usr/bin/timeout", AppRefused.Shell), ("/usr/bin/nice", AppRefused.Shell), ("/usr/bin/setsid", AppRefused.Shell), ("/usr/bin/script", AppRefused.Shell),
                 })
            Assert.Equal((exe, code), (exe, new AppCommand(exe, [], exe.StartsWith('{') ? null : ToolDigest).Problem("What starts it")?.Code ?? "accepted"));
        Assert.Equal("accepted", P(@"C:\tools\prüfung.exe"));                                 // a name in another alphabet is a name
        Assert.Equal(AppRefused.LaunchTarget, P(@"C:\tools\dotnet.exe", "--name=a\u202Eb"));   // and no argument holds what is not seen

        // What none of that is: a boundary. An approved profile runs the candidate's own code, and names any file it likes; nothing here refuses it,
        // and what that code may reach is the session's to contain.
        Assert.Equal("accepted", P(@"C:\tools\dotnet.exe", "{copy}/src/Booking.Service/bin/Booking.Service.dll"));
        Assert.Equal("accepted", P(@"C:\tools\dotnet.exe", "exec", "{copy}/evil.dll"));
        Assert.Equal("accepted", P(@"C:\tools\dotnet.exe", "build", "{copy}/Booking.slnx"));
        Assert.Equal("accepted", P(@"C:\tools\java.exe", "-jar", "{copy}/app.jar"));
        Assert.Equal("accepted", P(@"C:\tools\app.exe", @"C:\Users\someone\anything.dll"));
        // One thing is refused where it is known: the file a known runtime is given to run, by its full path outside the copy.
        Assert.Equal(AppRefused.LaunchTarget, P(@"C:\tools\dotnet.exe", @"C:\Users\someone\anything.dll"));
        Assert.Equal("accepted", P(@"C:\tools\some-launcher-nobody-listed.exe", "{copy}/anything"));
    }

    // ---------------------------------------------------------------- 8: the note of what was acted on

    [Fact]
    public void A_note_written_higher_than_the_run_ever_was_is_cleared_by_the_owner_from_the_window_and_by_nobody_else()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var note = Path.Combine(place.Scenarios(), AppScenarioStore.SeenFile);
        int Noted() => JsonDocument.Parse(File.ReadAllText(note)).RootElement.GetProperty("revision").GetInt32();
        Assert.Equal(place.Run.Revision, Noted());

        // Anything under this account can write the note. Written as high as a number goes, every reading of the run is older than it.
        File.WriteAllText(note, "{\"schema\":1,\"revision\":2147483647}");
        var stale = store.Reconcile(Host, place.Run.Now);
        Assert.Equal(AppRefused.StaleRecord, Refused(stale));
        Assert.Contains("the owner", stale.Why);                                              // how it is cleared is said where it is refused
        Assert.Equal(AppRefused.StaleRecord, Refused(store.Reconcile(AppActor.ByHost(place.Run.Run(), "Scheduler: before a go"), place.Run.Now)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(AppActor.Of(place.Run.Run(), ReferenceActor.Host), place.Run.Now)));   // and one who only says the name is nobody
        var change = Ok(store.Propose(Designer, Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; }), "Two.", first.Spec.Digest, record: place.Run.Now));
        Assert.Equal(AppRefused.StaleRecord, Refused(store.Approve(Owner, change.Id, Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now)).Identity, "approval-2", trusted, place.Run.Now, weakens: true)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(Designer, place.Run.Now)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(AppActor.Of(place.Run.Run(), ReferenceActor.Person), place.Run.Now)));
        Assert.Equal(int.MaxValue, Noted());

        // The person, from the window, brings the store back in step with the run as it is: the note is the run's revision again, and nothing was set aside or lost.
        var cleared = Ok(store.Reconcile(AppActor.ByPerson("Scenarios: Bring back in step"), place.Run.Now));
        Assert.Equal((0, 0, 0), (cleared.SetAside.Count, cleared.Missing.Count, cleared.Dropped.Count));
        Assert.Equal(place.Run.Revision, Noted());
        Assert.Empty(Ok(store.Reconcile(Host, place.Run.Now)).SetAside);
        Assert.Equal(first.Identity, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Identity);
        Assert.Equal(2, Ok(Approving(store, place.Run, Owner, change.Id, "approval-2", trusted, AppStage.Implementation, weakens: true)).Kept.Spec.Version);
        // LlamaTree itself still acts on no reading older than one it acted on.
        var early = place.Run.Earlier(place.Run.Revision - 1);
        Assert.Equal(AppRefused.StaleRecord, Refused(store.Reconcile(Host, early)));
    }

    // ---------------------------------------------------------------- 9: what is not seen

    [Fact]
    public void A_character_nobody_sees_is_refused_in_what_a_person_approves_and_written_out_wherever_a_text_is_shown()
    {
        // The reader's own case: a label that reads another way than it is written, and a value with a control character of the second set.
        JsonObject Labelled(string label, string value) => JsonNode.Parse(JsonSerializer.Serialize(new
        {
            schema = 1, id = "booking.page", version = 1, intent = "feature", required = true, profile = "booking-page-v1", driver = "browser", fixture = "one-booking-0900-1200-utc", timeoutSeconds = 30,
            steps = new object[] { new { id = "a", action = "fill", label, value }, new { id = "b", action = "observe", expect = new { visible = new object[] { new { text = "ok" } } } } },
        }))!.AsObject();
        Assert.Null(Code(Labelled("Name", "x y")));
        // The marks of direction, the characters of no width, the controls of the second set, a tag; and the letters that are drawn as nothing (the Hangul fillers,
        // the empty Braille pattern), the joiner of marks, the Khmer vowels nobody writes, a mark of how music is set.
        string[] unseen = ["\u202E", "\u202A", "\u202D", "\u2066", "\u2067", "\u2069", "\u2060", "\uFEFF", "\u0085", "\u0080", "\u009F", "\U000E0041",
            "\u3164", "\u115F", "\u1160", "\uFFA0", "\u2800", "\u034F", "\u17B4", "\u17B5", "\U0001D173", "\U0001D17A"];
        // What ordinary writing holds and nobody sees: the marks of direction that are no override, the space of no width, the soft hyphen. Refused in a name and a label; let through in a value that is sent or expected back.
        string[] ordinary = ["\u200E", "\u200F", "\u061C", "\u200B", "\u00AD"];
        // What writing needs and nobody sees: the two joiners, and the selectors of how a character is drawn. Let through wherever a scenario has a text, a label and a field's name among them (a button in Persian is clicked by its name).
        string[] written = ["\u200C", "\u200D", "\uFE00", "\uFE0F", "\U000E0100", "\U000E0101", "\U000E01EF"];
        foreach (var hidden in unseen.Concat(ordinary).Concat(written))
        {
            var number = char.ConvertToUtf32(hidden, 0).ToString("X4");
            var (named, sent) = (written.Contains(hidden), written.Contains(hidden) || ordinary.Contains(hidden));
            // A label is the application's own writing, and takes what a value takes; the name of a field (below) takes only what writing needs.
            Assert.Equal((number, sent ? null : AppRefused.HiddenCharacter), (number, Code(Labelled("Na" + hidden + "me", "x"))));
            Assert.Equal((number, sent ? null : AppRefused.HiddenCharacter), (number, Code(Labelled("Name", "x" + hidden + "y"))));
            // Wherever it stands in a step: a value sent, a name in what is sent, a value expected, a name expected.
            Assert.Equal((number, sent ? null : AppRefused.HiddenCharacter), (number, AppActions.Read(Booking(n => Step(n)["body"]!["note"] = "a" + hidden + "b")).Code));
            Assert.Equal((number, named ? null : AppRefused.HiddenCharacter), (number, AppActions.Read(Booking(n => Step(n)["body"]!["no" + hidden + "te"] = "ab")).Code));
            Assert.Equal((number, sent ? null : AppRefused.HiddenCharacter), (number, AppActions.Read(Booking(n => Step(n)["expect"]!["json"]!["code"] = "over" + hidden + "lap")).Code));
            Assert.Equal((number, true), (number, AppActions.Read(Booking(n => Step(n, 1)["path"] = "/book" + hidden + "ings")).Value == null));   // a path is refused as a path already
            Assert.Equal((number, sent), (number, AppText.Hidden("a" + hidden + "b", sent: true) == null));
            // In what it is shown as when it is sent, too: the same JSON, with the character written as JSON writes one.
            Assert.DoesNotContain(hidden, AppSecrets.Shown(JsonSerializer.Serialize(new { note = "a" + hidden + "b" }, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))!, StringComparison.Ordinal);
            Assert.Equal("a" + hidden + "b", (string?)JsonNode.Parse(AppSecrets.Shown(JsonSerializer.Serialize(new { note = "a" + hidden + "b" }))!)!["note"]);
            Assert.Equal((number, true), (number, AppActions.Read(Booking(n => Step(n)["expect"]!["json"]!["co" + hidden + "de"] = "overlap")).Value == null));   // a field that is expected is said by a plain name
            // And where a text is shown it is written out as its number, never left to act.
            Assert.DoesNotContain(hidden, AppText.Shown("a" + hidden + "b"), StringComparison.Ordinal);
            Assert.Equal(named ? null : hidden, AppText.Hidden("a" + hidden + "b") is { } found ? char.ConvertFromUtf32(Convert.ToInt32(found[2..], 16)) : null);
        }
        var said = AppActions.Read(Labelled("Na\u202Eme\u200B", "x\u0085y").ToJsonString());
        Assert.Contains("steps.a.label", said.Why);
        Assert.Contains("U+202E", said.Why);
        Assert.DoesNotContain("\u202E", said.Why, StringComparison.Ordinal);
        // A control character is refused wherever it stands, a value that is sent among them (only a tab and the two ends of a line are text there), and written out where it is shown.
        foreach (var control in new[] { "\u001B", "\b", "\u007F", "\u0001", "\u001F" })
        {
            var number = ((int)control[0]).ToString("X4");
            Assert.Equal((number, "U+" + number), (number, AppText.Hidden("a" + control + "b")));
            Assert.Equal((number, "U+" + number), (number, AppText.Hidden("a" + control + "b", sent: true)));
            Assert.Equal((number, "a\\u" + number + "b"), (number, AppText.Shown("a" + control + "b")));
            Assert.Equal((number, true, true), (number, Code(Labelled("Na" + control + "me", "x")) != null, AppActions.Read(Booking(n => Step(n)["body"]!["note"] = "a" + control + "b")).Value == null));
        }
        Assert.Equal((null, null, null), (AppText.Hidden("a\tb\r\nc", sent: true), AppActions.Read(Booking(n => Step(n)["body"]!["note"] = "a\tb\r\nc")).Code, AppActions.Read(Booking(n => Step(n)["body"]!["note"] = "a\tb\r\nc")).Why));
        // A space that only looks like the ordinary one, and a break of a line that is not the ordinary one: refused nowhere by this, and written out wherever the text is shown.
        foreach (var blank in new[] { "\u00A0", "\u2003", "\u2009", "\u202F", "\u205F", "\u3000", "\u1680", "\u2028", "\u2029" })
        {
            var number = ((int)blank[0]).ToString("X4");
            Assert.Equal((number, null), (number, AppText.Hidden("a" + blank + "b")));
            Assert.Equal((number, "a\\u" + number + "b"), (number, AppText.Shown("a" + blank + "b")));
            Assert.Equal((number, null), (number, AppActions.Read(Booking(n => Step(n)["body"]!["note"] = "a" + blank + "b")).Code));
            Assert.DoesNotContain(blank, AppSecrets.Shown(JsonSerializer.Serialize(new { note = "a" + blank + "b" }, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))!, StringComparison.Ordinal);
        }
        // So a text in Persian and a picture made of several are sent as they are written.
        Assert.Null(AppActions.Read(Booking(n => Step(n)["body"]!["note"] = "\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645 \U0001F468\u200D\U0001F469\u200D\U0001F467 \u2764\uFE0F")).Code);
        // Letters of any alphabet, an accent written apart and an emoji are seen, and are texts like any other.
        Assert.Null(Code(Labelled("Nom d\u2019utilisateur \u00e9te\u0301 \u05e9\u05dc\u05d5\u05dd \u0633\u0644\u0627\u0645", "\ud83d\ude00 \u4f60\u597d")));
        Assert.Null(AppText.Hidden("\u00e9te\u0301 \ud83d\ude00"));

        // The reason a change is asked with is weighed by whoever approves: none in it either.
        using var place = new Place();
        var store = place.Store();
        var first = Defined(store, place.Run).Kept;
        var json = Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; });
        Assert.Equal(AppRefused.HiddenCharacter, Refused(store.Propose(Writer, json, "Two are kept\u202E.txt", first.Spec.Digest)));
        Assert.Equal(AppRefused.HiddenCharacter, Refused(store.Propose(Writer, json, "Two\u200B are kept.", first.Spec.Digest)));
        Assert.Empty(store.Proposals(Owner));
        Assert.Equal("Two are kept.", Ok(store.Propose(Writer, json, "Two are kept.", first.Spec.Digest)).Reason);

        // A scenario's name is plain letters: one that only looks like another's, by an accent written apart or put together or a letter of another width, is no name at all.
        foreach (var id in new[] { "booking.overlap\u0301", "bo\u00f6king.overlap", "boo\u0308king.overlap", "ｂooking.overlap", "booking\u2024overlap", "booking.overlap\u200B" })
            Assert.Equal((id, true), (id, AppActions.Read(Booking(n => n["id"] = id)).Value == null));
    }
}
