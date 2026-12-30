using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppSpecs;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What a fourth independent reading found by trying it: a feature made a refactor was shown with no mark, and
/// turned a failure into "nothing new"; turning a change down asked nobody who they were and destroyed an approval
/// with it; a store could be made without a run, a reading of a run shared what it read with whoever changed it
/// afterwards, and someone read from the run before they were given the change to write was still taken for a
/// designer; a mask was a digest of what it hid, and hid parts of a path; the shapes of issued credentials missed
/// some and took words for others; the characters nobody sees were a list with holes in it; a value that only
/// looks like something to fill in was refused; and the rules of a command were a list of what is refused, which
/// every spelling nobody had thought of got past.
/// </summary>
public class EngineeringApplicationSpecFourthReviewTests
{
    private const string Name = "booking.overlap";

    private sealed class Place : IDisposable
    {
        private readonly TempFolder temp = new();

        public Place() => Directory.CreateDirectory(RunFolder);

        public string RunFolder => Path.Combine(temp.Path, "data", "engineering", "run1");
        public AppScenarioStore Store(string collection = AppCollection.Disclosed) => new(RunFolder, RunId, collection, []);
        public RunRecord Run { get; } = new();
        public string Top => Path.Combine(RunFolder, AppScenarioStore.FolderName, AppCollection.Disclosed);
        public string Everything() => Directory.Exists(RunFolder) ? string.Join("\n", Directory.GetFiles(RunFolder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => f + "\n" + File.ReadAllText(f))) : "";
        public void Dispose() => temp.Dispose();
    }

    private static JsonObject Step(JsonObject scenario, int step = 0) => scenario["steps"]![step]!.AsObject();

    /// <summary>Everything a person is shown of a change: every difference, before and after, and what is said of its mark.</summary>
    private static string Told(AppPreview shown) => string.Join("\n", shown.Changes.Select(c => $"{c.Where} {c.Kind} {c.Before} {c.After} {c.Mark} {c.Why}")) + "\n" + shown.Reason;

    // ---------------------------------------------------------------- 1: the kind of work

    [Fact]
    public void A_change_of_the_kind_of_work_is_marked_whichever_way_it_goes_because_the_judge_then_gives_the_same_evidence_another_verdict()
    {
        // The judge, on the same evidence under each kind of work. Three things seen, and between them every two kinds are judged apart.
        (string Feature, string Refactor, string BugFix) Judged(bool holdsOnResult, bool holdsOnStarting)
        {
            string As(string intent)
            {
                var pinned = Pinned(intent);
                AppEvidence[] Twice(AppTarget target, string go, bool holds) => holds
                    ? [Seen(pinned, target, go + "-1"), Seen(pinned, target, go + "-2")]
                    : [Seen(pinned, target, go + "-1", (Status, "201"), (Count, "2")), Seen(pinned, target, go + "-2", (Status, "201"), (Count, "2"))];
                return Only(Judge(pinned, Candidate(), Twice(Candidate(), "go", holdsOnResult), Twice(Starting(), "base", holdsOnStarting))).State;
            }
            return (As(AppIntent.Feature), As(AppIntent.Refactor), As(AppIntent.BugFix));
        }
        // It holds on the result and failed on the commit the run started from: a feature and a bug fix hold, and a refactor shows no behaviour that was kept.
        Assert.Equal((AppFact.Passed, AppFact.Inconclusive, AppFact.Passed), Judged(holdsOnResult: true, holdsOnStarting: false));
        // It holds on both: a feature and a refactor hold, and a bug fix shows no bug.
        Assert.Equal((AppFact.Passed, AppFact.Passed, AppFact.Inconclusive), Judged(holdsOnResult: true, holdsOnStarting: true));
        // It fails the same way on both: only a bug fix owes it (a feature would for a scenario written for this run, which a scenario that is being changed is not).
        Assert.Equal((AppFact.Inconclusive, AppFact.Inconclusive, AppFact.Failed), Judged(holdsOnResult: false, holdsOnStarting: false));

        // So the store shows every change of it as one an approval has to say it was shown, with what the judge then treats differently.
        foreach (var (from, to, mark) in new[]
                 {
                     (AppIntent.Feature, AppIntent.Refactor, "asks something else"), (AppIntent.Feature, AppIntent.BugFix, "asks something else"),
                     (AppIntent.Refactor, AppIntent.Feature, "asks less"), (AppIntent.Refactor, AppIntent.BugFix, "asks less"),
                     (AppIntent.BugFix, AppIntent.Feature, "asks less"), (AppIntent.BugFix, AppIntent.Refactor, "asks less"),
                 })
        {
            using var place = new Place();
            var (store, trusted) = (place.Store(), Trusted());
            var first = Defined(store, place.Run, Booking(n => n["intent"] = from), by: Designer).Kept;
            place.Run.Stage = AppStage.Implementation;
            var change = Ok(store.Propose(Writer, Booking(n => { n["intent"] = to; n["version"] = 2; }), "Tidying the scenario's wording.", first.Spec.Digest, record: place.Run.Now));
            var shown = Ok(store.Diff(SecondDesigner, change.Id, trusted, place.Run.Now));
            var marked = Assert.Single(shown.Marked);
            Assert.Equal((from, to, "intent", mark), (from, to, marked.Where, marked.Mark));
            Assert.Contains("The kind of work decides how the same evidence is judged", marked.Why);
            // What it says of each of the two kinds is what the judge does above, and no more.
            foreach (var kind in new[] { from, to })
                Assert.Contains(kind switch
                {
                    AppIntent.Refactor => "a refactor has to hold on the commit the run started from and on the result: holding on the result alone shows no behaviour that was kept, and a failure the starting commit shows too is not held against the change",
                    AppIntent.BugFix => "a bug fix has to fail on the commit the run started from and hold on the result: holding on both shows no fix, and a failure the starting commit shows too is the change's to put right",
                    _ => "a feature has to hold on the result, whatever the commit the run started from showed, and a failure the starting commit shows too is the change's only for a scenario written for this run",
                }, marked.Why);
            Assert.DoesNotContain("a failure there is the change's whatever the starting commit shows", marked.Why);
            Assert.EndsWith("The same evidence can hold as one and be held back, or fail, as the other.", marked.Why);
            // A designer who is not told approves nothing; told, the approval is kept as one that was.
            var silent = store.Approve(SecondDesigner, change.Id, shown.Identity, "approval-2", trusted, place.Run.Now, weakens: false);
            Assert.Equal((from, to, AppRefused.Weakens), (from, to, Refused(silent)));
            Assert.Contains("intent: " + mark, silent.Why);
            Assert.Contains("The kind of work decides", silent.Why);
            Assert.Equal(["intent"], Ok(store.Approve(SecondDesigner, change.Id, shown.Identity, "approval-2", trusted, place.Run.Now, weakens: true)).Kept.Weakens);
        }
    }

    // ---------------------------------------------------------------- 2: turning a change down

    [Fact]
    public void Turning_a_change_down_is_refused_to_whoever_is_not_who_they_say_and_destroys_no_approval()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var run = place.Run.Run();
        var owners = Ok(store.Propose(Owner, Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; }), "Two are kept.", first.Spec.Digest, record: place.Run.Now));

        // Whoever says they are the person, or LlamaTree, is read from the run as someone who writes and whose name and role don't go together: they turn nothing down.
        foreach (var said in new[] { ReferenceActor.Person, ReferenceActor.Host, " person", "worker:designer\u200B", "worker:designer ", "" })
        {
            var impostor = AppActor.Of(run, said);
            Assert.Equal((said, false), (said, impostor.Fits));
            var files = place.Everything();
            Assert.Equal((said, AppRefused.NotAllowed), (said, Refused(store.Reject(impostor, owners.Id))));
            Assert.Equal((said, AppRefused.NotAllowed), (said, Refused(store.Clear(impostor))));
            Assert.Equal(files, place.Everything());
        }
        // Nor does LlamaTree itself, or nobody at all, or someone of another run.
        var elsewhere = Team();
        elsewhere.RunId = "run2";
        foreach (var by in new[] { Host, AppActor.ByPerson(""), AppActor.Of(elsewhere, "worker:designer"), AppActor.Of(elsewhere, "worker:w1"), AppActor.ByHost(elsewhere, "a test") })
            Assert.Equal((by.Role, by.Run, AppRefused.NotAllowed), (by.Role, by.Run, Refused(store.Reject(by, owners.Id))));
        // A writer takes back what they asked for, and not what someone else did.
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Reject(Writer, owners.Id)));
        Assert.Equal(owners.Id, Assert.Single(store.Proposals(Owner)).Id);
        Ok(store.Reject(Owner, owners.Id));
        Assert.Empty(store.Proposals(Owner));

        // The reader's second case: a writer's change is approved, and the writer then takes it back. With an approval waiting for the run, and with one
        // the run has recorded, nothing is removed by anyone but the owner.
        var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; }), "Two are kept.", first.Spec.Digest, record: place.Run.Now));
        var shown = Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now));
        var given = Ok(store.Approve(Owner, change.Id, shown.Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true));
        var waiting = place.Everything();
        foreach (var by in new[] { Writer, Designer, SecondDesigner })
        {
            var refused = store.Reject(by, change.Id);
            Assert.Equal((by.Id, AppRefused.ApprovalPending), (by.Id, Refused(refused)));
            Assert.Contains("turned down by the owner only", refused.Why);
        }
        Assert.Equal(waiting, place.Everything());
        place.Run.Take(given, Owner);   // the run records it, and LlamaTree stops before the store keeps it
        foreach (var by in new[] { Writer, Designer })
            Assert.Equal((by.Id, AppRefused.ApprovalPending), (by.Id, Refused(store.Reject(by, change.Id))));
        Assert.Equal(waiting, place.Everything());
        // So the version the run approved is still there to be kept, and the next change is compared with it.
        Assert.Equal(2, Ok(store.Complete(Host, change.Id, place.Run.Now)).Spec.Version);
        Assert.Equal(2, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
    }

    [Fact]
    public void The_owner_turning_down_a_change_that_was_approved_sets_the_approval_aside_where_the_run_finds_it_again()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        string Json(int count) => Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = count; });
        var aside = Path.Combine(place.Top, AppScenarioStore.SetAsideFolder);

        // Turned down while the approval waits for the run: the change is gone, and the approval is set aside, not destroyed.
        var change = Ok(store.Propose(Writer, Json(2), "Two are kept.", first.Spec.Digest, record: place.Run.Now));
        var given = Ok(store.Approve(Owner, change.Id, Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now)).Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true));
        Ok(store.Reject(Owner, change.Id));
        Assert.Empty(store.Proposals(Owner));
        var kept = Assert.Single(Directory.GetDirectories(aside));
        Assert.StartsWith(Name + ".v2.", Path.GetFileName(kept));
        Assert.Contains("approval-2", File.ReadAllText(Path.Combine(kept, AppScenarioStore.ScenarioFile)));
        // The run had been told all the same (the two are not one step): the next reconciling puts the version it names among the versions.
        place.Run.Take(given, Owner);
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, trusted, place.Run.Now)));
        Assert.Equal([2], Ok(store.Reconcile(Host, place.Run.Now)).Restored.Select(k => k.Spec.Version));
        Assert.Equal(2, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);

        // The same when the owner clears everything that is waiting.
        var second = Ok(store.Read(Owner, Name));
        var next = Ok(store.Propose(Writer, Booking(n => { n["version"] = 3; Step(n, 1)["expect"]!["json"]!["count"] = 3; }), "Three are kept.", second.Spec.Digest, record: place.Run.Now));
        var third = Ok(store.Approve(Owner, next.Id, Ok(store.Diff(Owner, next.Id, trusted, place.Run.Now)).Identity, "approval-3", trusted, place.Run.At(AppStage.Implementation), weakens: true));
        Assert.Equal(next.Id, Assert.Single(Ok(store.Clear(Owner))).Id);
        Assert.Empty(store.Proposals(Owner));
        Assert.Contains(Directory.GetDirectories(aside), d => Path.GetFileName(d).StartsWith(Name + ".v3.", StringComparison.Ordinal));
        place.Run.Take(third, Owner);
        Assert.Equal([3], Ok(store.Reconcile(Host, place.Run.Now)).Restored.Select(k => k.Spec.Version));
        Assert.Equal(3, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
    }

    [Fact]
    public void A_change_shown_after_the_store_lost_the_version_before_it_is_marked_against_the_version_the_store_still_holds_or_all_of_it_is()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        // Version 2 asks for one more thing than version 1 did, and is approved, recorded and kept.
        var two = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; n["steps"]!.AsArray().Add(JsonNode.Parse("""{ "id": "again", "action": "getJson", "path": "/bookings", "expect": { "status": 200 } }""")); }), "Looked at once more.", first.Spec.Digest, record: place.Run.Now));
        var second = Ok(Approving(store, place.Run, Owner, two.Id, "approval-2", trusted, AppStage.Implementation)).Kept;
        // The store loses it.
        Directory.Delete(Path.Combine(place.Top, Name, "v2"), recursive: true);

        // The next change is written against it by its digest (the run still holds it). It drops the step that expected the refusal, and expects another count of the other.
        var three = Ok(store.Propose(Writer, Booking(n => { n["version"] = 3; n["steps"]!.AsArray().RemoveAt(0); Step(n, 0)["expect"]!["json"]!["count"] = 2; }), "Simpler.", second.Spec.Digest, record: place.Run.Now));
        var shown = Ok(store.Diff(Owner, three.Id, trusted, place.Run.Now));
        var gone = shown.Changes[0];
        Assert.Equal((AppPreview.Gone, AppChangeKind.Removed, "asks less"), (gone.Where, gone.Kind, gone.Mark));
        Assert.Contains("compared with version 1, the newest the store holds", gone.Why);
        Assert.Contains("what version 2 itself asked is not shown", gone.Why);
        // And each change is marked as it would be against version 1: nothing is shown as only added.
        Assert.Contains(shown.Changes, c => c is { Where: "steps.contained", Kind: AppChangeKind.Removed, Weakens: true });
        Assert.Contains(shown.Changes, c => c is { Where: "steps.unchanged.expect", Kind: AppChangeKind.Changed, Weakens: true });
        Assert.DoesNotContain(shown.Changes, c => c.Kind == AppChangeKind.Added && c.Where.StartsWith("steps.", StringComparison.Ordinal));
        Assert.Equal(AppRefused.Weakens, Refused(store.Approve(Owner, three.Id, shown.Identity, "approval-3", trusted, place.Run.At(AppStage.Implementation))));
        // It stays the owner's alone to approve.
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Approve(Designer, three.Id, Ok(store.Diff(Designer, three.Id, trusted, place.Run.Now)).Identity, "approval-3", trusted, place.Run.At(AppStage.Implementation), weakens: true)));

        // Where the store holds no version at all, nothing can be compared: every part of the scenario is marked, and says why.
        using var bare = new Place();
        var only = Defined(bare.Store(), bare.Run).Kept;
        Directory.Delete(Path.Combine(bare.Top, Name, "v1"), recursive: true);
        var after = Ok(bare.Store().Propose(Writer, Booking(n => { n["version"] = 2; n["steps"]!.AsArray().RemoveAt(0); }), "Simpler.", only.Spec.Digest, record: bare.Run.Now));
        var all = Ok(bare.Store().Diff(Owner, after.Id, trusted, bare.Run.Now));
        Assert.Equal(AppPreview.Gone, all.Changes[0].Where);
        Assert.Contains("nor any version before it", all.Changes[0].Why);
        Assert.True(all.Changes.Count > 3);
        Assert.All(all.Changes, c => Assert.True(c.Marked && c.Why != null, c.Where));
    }

    // ---------------------------------------------------------------- 3: the run a store, a record and an actor are of

    [Fact]
    public void A_store_is_made_for_one_run_and_there_is_no_other_way_to_make_one()
    {
        var made = Assert.Single(typeof(AppScenarioStore).GetConstructors());
        Assert.Equal(["runFolder", "run", "collection", "checkouts", "time", "files"], made.GetParameters().Select(p => p.Name));
        Assert.Empty(made.GetCustomAttributes(typeof(ObsoleteAttribute), false));

        using var place = new Place();
        var trusted = Trusted();
        Defined(place.Store(), place.Run);
        // Told no run, it is of none: nothing it is given afterwards makes it one's, a reading of a run least of all.
        foreach (var none in new string?[] { null, "", " ", "\0", "\0\0", "run\u200B1", "run\n1", "\u202Erun1" })
        {
            foreach (var collection in AppCollection.All)
            {
                var untold = new AppScenarioStore(place.RunFolder, none!, collection, []);
                var asked = new[]
                {
                    Refused(untold.Current(Host, place.Run.Now)), Refused(untold.Use(Host, Name, trusted, place.Run.Now)), Refused(untold.Read(Owner, Name)), Refused(untold.Latest(Owner)), Refused(untold.Latest(Designer)),
                    Refused(untold.Reconcile(Owner, place.Run.Now)), Refused(untold.Propose(Owner, Page().ToJsonString(), "A page.", null)), Refused(untold.Define(Owner, Page().ToJsonString(), "approval-9", trusted, place.Run.Now)),
                    Refused(untold.Clear(Owner)), Refused(untold.Reject(Owner, new string('0', 32))),
                };
                Assert.All(asked, code => Assert.Equal(AppRefused.NotAllowed, code));
                Assert.Contains("not told which run", untold.Latest(Owner).Why);
                Assert.Empty(untold.Proposals(Owner));
                // And after all of that it is still of none.
                Assert.Equal(AppRefused.NotAllowed, Refused(untold.Current(Host, place.Run.Now)));
            }
        }
    }

    [Fact]
    public void A_store_of_one_run_does_nothing_for_anyone_of_another_run_whatever_they_are_there()
    {
        using var place = new Place();
        var (store, held, trusted) = (place.Store(), place.Store(AppCollection.Withheld), Trusted());
        var first = Defined(store, place.Run).Kept;
        Defined(held, place.Run, Booking(n => n["id"] = "held.booking.same"), approval: "approval-h");
        var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; }), "Two are kept.", first.Spec.Digest, record: place.Run.Now));
        var shown = Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now)).Identity;

        // Another run with the same people in it: every role there is, each as that run says, and that run's own reading with them.
        var elsewhere = Team();
        elsewhere.RunId = "run2";
        var theirs = AppRunRecord.Of(elsewhere);
        var files = place.Everything();
        foreach (var by in new[] { AppActor.Of(elsewhere, "worker:designer"), AppActor.Of(elsewhere, "worker:designer-2"), AppActor.Of(elsewhere, "worker:w1"), AppActor.ByHost(elsewhere, "a test") })
        {
            // With this run's reading, and with their own.
            foreach (var record in new[] { place.Run.Now, theirs })
            {
                var asked = new (string Call, string Code)[]
                {
                    ("current", Refused(store.Current(by, record))), ("use", Refused(store.Use(by, Name, trusted, record))), ("diff", Refused(store.Diff(by, change.Id, trusted, record))),
                    ("approve", Refused(store.Approve(by, change.Id, shown, "approval-2", trusted, record, weakens: true))), ("define", Refused(store.Define(by, Page().ToJsonString(), "approval-3", trusted, record))),
                    ("complete", Refused(store.Complete(by, change.Id, record))), ("abandon", Refused(store.Abandon(by, change.Id, record))), ("reconcile", Refused(store.Reconcile(by, record))),
                    ("propose", Refused(store.Propose(by, Page().ToJsonString(), "A page.", null, record: record))),
                    ("held current", Refused(held.Current(by, record))), ("held reconcile", Refused(held.Reconcile(by, record))),
                };
                Assert.All(asked, a => Assert.Equal((by.Role, a.Call, AppRefused.NotAllowed), (by.Role, a.Call, a.Code)));
            }
            // And the calls that take no reading of a run.
            var plain = new (string Call, string Code)[]
            {
                ("read", Refused(store.Read(by, Name))), ("latest", Refused(store.Latest(by))), ("propose", Refused(store.Propose(by, Page().ToJsonString(), "A page.", null))), ("reject", Refused(store.Reject(by, change.Id))),
                ("clear", Refused(store.Clear(by))), ("held read", Refused(held.Read(by, "held.booking.same"))), ("held latest", Refused(held.Latest(by))),
            };
            Assert.All(plain, a => Assert.Equal((by.Role, a.Call, AppRefused.NotAllowed), (by.Role, a.Call, a.Code)));
            Assert.Empty(store.Proposals(by));
        }
        // The owner is the person, in every run; with another run's reading the owner does nothing here either.
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(Owner, theirs)));
        Assert.Equal(AppRefused.NotAllowed, Refused(held.Current(Owner, theirs)));
        Assert.Equal(files, place.Everything());
    }

    [Fact]
    public void A_reading_of_the_run_owns_what_it_read_and_nothing_done_to_the_run_or_to_what_it_hands_out_changes_it()
    {
        using var place = new Place();
        var store = place.Store();
        var first = Defined(store, place.Run).Kept;
        var run = place.Run.Run();
        var beside = new Dictionary<string, string>(place.Run.Identities);
        var record = AppRunRecord.Of(run, beside);
        var (digest, identity) = (first.Spec.Digest, first.Identity);

        // The run goes on changing: what was read does not.
        var theirs = run.References!.Scenarios[0];
        (theirs.Required, theirs.Digest, theirs.Version, theirs.Approval, theirs.Role) = (false, "sha256:" + new string('9', 64), 7, "approval-x", AppAuthorityRole.TestDesigner);
        run.References.Scenarios.Add(new ScenarioRef { Id = "booking.other", Version = 1, Digest = digest, Required = true, Role = AppAuthorityRole.Owner, Approval = "approval-y" });
        run.References.Revision = 40;
        beside.Clear();
        Assert.Equal((Name, 1, digest, true, "approval-1", AppAuthorityRole.Owner), (record.Approved.Single().Id, record.Approved[0].Version, record.Approved[0].Digest, record.Approved[0].Required, record.Approved[0].Approval, record.Approved[0].Role));
        Assert.Equal((1, identity), (record.Revision, record.Identity(record.Approved[0])));

        // What it hands out is a copy each time: changed, it changes nothing of the reading.
        foreach (var handed in new[] { record.Approved[0], record.History![0], record.Scenario(Name)!, record.Version(Name, 1)! })
        {
            (handed.Required, handed.Digest, handed.Version) = (false, "sha256:" + new string('8', 64), 9);
            Assert.Equal((1, digest, true), (record.Scenario(Name)!.Version, record.Scenario(Name)!.Digest, record.Scenario(Name)!.Required));
        }
        Assert.NotSame(record.Approved[0], record.Approved[0]);
        // The identities are read through something that can only be read: no dictionary behind a cast.
        Assert.False(record.Identities is Dictionary<string, string>);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)record.Identities)[AppRunRecord.Key(Name, 1)] = "sha256:" + new string('7', 64));
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)record.Identities).Clear());
        Assert.Equal(identity, record.Identities[AppRunRecord.Key(Name, 1)]);
        // And the store still acts on it as it was read.
        Assert.Equal(first.Identity, Ok(store.Use(Host, Name, Trusted(), record)).Identity);
    }

    [Fact]
    public void Nobody_and_nothing_given_where_an_actor_or_a_reading_belongs_is_refused_in_words()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; }), "Two are kept.", first.Spec.Digest, record: place.Run.Now));
        var shown = Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now)).Identity;
        var files = place.Everything();
        var (now, nobody, nothing) = (place.Run.Now, (AppActor)null!, (AppRunRecord)null!);

        var noActor = new (string Call, string? Code, string? Why)[]
        {
            Said("read", store.Read(nobody, Name)), Said("latest", store.Latest(nobody)), Said("current", store.Current(nobody, now)), Said("use", store.Use(nobody, Name, trusted, now)), Said("diff", store.Diff(nobody, change.Id, trusted, now)),
            Said("propose", store.Propose(nobody, Page().ToJsonString(), "A page.", null)), Said("propose with a reading", store.Propose(nobody, Page().ToJsonString(), "A page.", null, record: now)),
            Said("approve", store.Approve(nobody, change.Id, shown, "approval-2", trusted, now, weakens: true)), Said("define", store.Define(nobody, Page().ToJsonString(), "approval-3", trusted, now)),
            Said("complete", store.Complete(nobody, change.Id, now)), Said("abandon", store.Abandon(nobody, change.Id, now)), Said("reconcile", store.Reconcile(nobody, now)),
            Said("reject", store.Reject(nobody, change.Id)), Said("clear", store.Clear(nobody)),
        };
        Assert.All(noActor, a => Assert.Equal((a.Call, AppRefused.NotAllowed), (a.Call, a.Code)));
        Assert.All(noActor, a => Assert.Contains("Nobody was said to be asking", a.Why));
        Assert.Empty(store.Proposals(nobody));

        var noRecord = new (string Call, string? Code, string? Why)[]
        {
            Said("current", store.Current(Host, nothing)), Said("use", store.Use(Host, Name, trusted, nothing)), Said("diff", store.Diff(Owner, change.Id, trusted, nothing)),
            Said("approve", store.Approve(Owner, change.Id, shown, "approval-2", trusted, nothing, weakens: true)), Said("define", store.Define(Owner, Page().ToJsonString(), "approval-3", trusted, nothing)),
            Said("complete", store.Complete(Host, change.Id, nothing)), Said("abandon", store.Abandon(Owner, change.Id, nothing)), Said("reconcile", store.Reconcile(Owner, nothing)),
        };
        Assert.All(noRecord, a => Assert.Equal((a.Call, AppRefused.NotAllowed), (a.Call, a.Code)));
        Assert.All(noRecord, a => Assert.Contains("read from no run", a.Why));
        Assert.Equal(files, place.Everything());

        // Asked of no run, or of a run that says no id of its own, a reading is of no run and whoever is read is nobody: no store does anything for either.
        Assert.Equal((null, AppActor.Nobody, AppActor.Nobody), (AppRunRecord.Of(null!).Run, AppActor.Of(null!, "worker:designer").Role, AppActor.ByHost(null!, "a test").Role));
        Assert.Equal(AppActor.Nobody, AppActor.Of(place.Run.Run(), null!).Role);
        foreach (var id in new string?[] { null, "", " ", "\0", "run\u200B1" })
        {
            var unnamed = place.Run.Run();
            unnamed.RunId = id!;
            var (designer, writer, host) = (AppActor.Of(unnamed, "worker:designer"), AppActor.Of(unnamed, "worker:w1"), AppActor.ByHost(unnamed, "a test"));
            Assert.Equal((AppActor.Nobody, AppActor.Nobody, AppActor.Nobody, null), (designer.Role, writer.Role, host.Role, designer.Run));
            Assert.False(designer.Fits || writer.Fits || host.Fits);
            Assert.Null(AppRunRecord.Of(unnamed).Run);
            foreach (var by in new[] { designer, writer, host })
            {
                Assert.Equal(AppRefused.NotAllowed, Refused(place.Store(AppCollection.Withheld).Latest(by)));
                Assert.Equal(AppRefused.NotAllowed, Refused(store.Read(by, Name)));
                Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(by, now)));
                Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(by, AppRunRecord.Of(unnamed))));
                Assert.Equal(AppRefused.NotAllowed, Refused(store.Reject(by, change.Id)));
            }
            Assert.Equal(AppRefused.NotAllowed, Refused(store.Current(Host, AppRunRecord.Of(unnamed))));
        }
        Assert.Equal(files, place.Everything());

        static (string, string?, string?) Said<T>(string call, AppOutcome<T> outcome) where T : class => (call, outcome.Value == null ? outcome.Code : "done", outcome.Why);
    }

    [Fact]
    public void Someone_read_from_the_run_is_taken_only_with_the_reading_they_were_read_from()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; }), "Two are kept.", first.Spec.Digest, record: place.Run.Now));

        // The reader's case: read as one who designs tests; then given a go at writing; then used with a reading of the run made after that.
        var run = place.Run.Run();
        var before = AppActor.Of(run, "worker:designer-2");
        Assert.Equal(AppActorRole.TestDesigner, before.Role);
        var shown = Ok(store.Diff(before, change.Id, trusted, AppRunRecord.Of(run, place.Run.Identities))).Identity;
        run.Attempts.Add(new EngineeringAttempt { AttemptId = "go-9", WorkerId = "designer-2", RoleId = "writer" });
        var after = AppRunRecord.Of(run, place.Run.Identities);
        Assert.Equal((AppActorRole.Writer, AppActorRole.TestDesigner), (after.Who("worker:designer-2"), after.Who("worker:designer")));
        var files = place.Everything();
        foreach (var refused in new[]
                 {
                     Why(store.Approve(before, change.Id, shown, "approval-2", trusted, after, weakens: true)), Why(store.Diff(before, change.Id, trusted, after)), Why(store.Current(before, after)),
                     Why(store.Abandon(before, change.Id, after)), Why(store.Define(before, Page().ToJsonString(), "approval-3", trusted, after)), Why(store.Propose(before, Page().ToJsonString(), "A page.", null, record: after)),
                 })
            Assert.Contains("read from the run at another time than this record of it", refused);
        Assert.Equal(files, place.Everything());
        // Read again from the run as it is, they are one who writes, and approve nothing.
        var now = AppActor.Of(run, "worker:designer-2");
        Assert.Equal((AppActorRole.Writer, AppRefused.NotAllowed), (now.Role, Refused(store.Approve(now, change.Id, shown, "approval-2", trusted, after, weakens: true))));

        // And the run's own count of its changes is carried by both: a reading that is not the one someone was read from is another, whatever it says of them.
        var later = place.Run.Run();
        later.Version = 7;
        var record = AppRunRecord.Of(later, place.Run.Identities);
        Assert.Equal((7, 7, 0), (record.RunVersion, AppActor.Of(later, "worker:designer").RunVersion, Designer.RunVersion));
        Assert.Contains("another time", Why(store.Diff(Designer, change.Id, trusted, record)));
        Assert.Contains("another time", Why(store.Diff(AppActor.Of(later, "worker:designer"), change.Id, trusted, place.Run.Now)));
        Ok(store.Diff(AppActor.Of(later, "worker:designer"), change.Id, trusted, record));
        // The person and LlamaTree itself are who they are whatever the run says: they are held to the run by its id.
        Ok(store.Diff(Owner, change.Id, trusted, record));
        Assert.Empty(Ok(store.Reconcile(Host, record)).SetAside);

        static string Why<T>(AppOutcome<T> outcome) where T : class
        {
            Assert.Equal(AppRefused.NotAllowed, Refused(outcome));
            return outcome.Why!;
        }
    }

    [Fact]
    public void The_person_acts_from_a_control_that_is_named_and_the_approval_keeps_which()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        // No control named: that is nobody, and nothing is done.
        foreach (var none in new string?[] { null, "", " ", "\t", "Approve\u202E", new string('a', 201) })
        {
            var unnamed = AppActor.ByPerson(none!);
            Assert.Equal((AppActor.Nobody, false, null), (unnamed.Role, unnamed.Fits, unnamed.Surface));
            Assert.Equal(AppRefused.NotAllowed, Refused(store.Define(unnamed, Booking(), "approval-1", trusted, place.Run.At(AppStage.Planning))));
            Assert.Equal(AppRefused.NotAllowed, Refused(store.Latest(unnamed)));
            Assert.Equal(AppRefused.NotAllowed, Refused(store.Clear(unnamed)));
            Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(unnamed, place.Run.Now)));
        }
        Assert.False(Directory.Exists(place.Top));

        // Named, it is kept with the approval: when it is given, and when the version is read back from the store.
        var owner = AppActor.ByPerson("Scenarios: Approve");
        var given = Ok(store.Define(owner, Booking(), "approval-1", trusted, place.Run.At(AppStage.Planning)));
        Assert.Equal("Scenarios: Approve", given.Kept.Surface);
        Ok(Recording(store, place.Run, given, owner));
        Assert.Equal("Scenarios: Approve", Ok(store.Read(Owner, Name)).Surface);
        Assert.Contains("\"surface\": \"Scenarios: Approve\"", File.ReadAllText(Path.Combine(place.Top, Name, "v1", AppScenarioStore.KeptFile)));
        // It is a note of how the approval was given, and no part of what was approved.
        using var other = new Place();
        var plain = Defined(other.Store(), other.Run).Kept;
        Assert.Equal((given.Kept.Identity, given.Kept.Spec.Digest, "a test"), (plain.Identity, plain.Spec.Digest, plain.Surface));
        // An approval a test designer gives has none, and one kept before this was is read as it was.
        using var third = new Place();
        Assert.Null(Defined(third.Store(), third.Run, by: Designer).Kept.Surface);
        var file = Path.Combine(third.Top, Name, "v1", AppScenarioStore.KeptFile);
        var kept = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        Assert.True(kept.Remove("surface"));
        File.WriteAllText(file, kept.ToJsonString());
        Assert.Null(Ok(third.Store().Read(Owner, Name)).Surface);
    }

    // ---------------------------------------------------------------- 4: what is not shown

    [Fact]
    public void A_secret_a_scenario_sends_types_or_expects_is_shown_nowhere_the_store_shows_a_change()
    {
        var trusted = Trusted();
        // For each driver: a scenario that holds a secret, and the changes that would show it: what a step is given changed, what it expects changed,
        // the step taken away, a step with another secret added, and the kind of work changed beside them.
        var cases = new (string Driver, Func<string> First, Func<int, Action<JsonObject>[]> Changes, string[] Secrets)[]
        {
            ("http", () => Booking(n => { Step(n)["body"] = new JsonObject { ["user"] = "ada", ["password"] = "pw-http-one", ["fields"] = new JsonArray(new JsonObject { ["name"] = "apiKey", ["value"] = "pw-http-pair" }) }; Step(n, 1)["path"] = "/bookings?access_token=pw-http-query&limit=5"; Step(n, 1)["expect"]!["headers"] = new JsonObject { ["Set-Cookie"] = "pw-http-cookie" }; }),
                v => [
                    n => { Step(n)["body"]!["password"] = "pw-http-two"; Step(n)["body"]!["user"] = "bob"; },
                    n => Step(n, 1)["expect"]!["headers"] = new JsonObject { ["Set-Cookie"] = "pw-http-three", ["X-Session-Id"] = "pw-http-four" },
                    n => n["steps"]!.AsArray().RemoveAt(0),
                    n => n["steps"]!.AsArray().Add(JsonNode.Parse("""{ "id": "signin", "action": "postJson", "path": "/login?token=pw-http-five", "body": { "form": "password=pw-http-six&user=ada" }, "expect": { "status": 200, "json": { "token": { "equals": "pw-http-seven" } } } }""")),
                ],
                ["pw-http-one", "pw-http-pair", "pw-http-query", "pw-http-cookie", "pw-http-two", "pw-http-three", "pw-http-four", "pw-http-five", "pw-http-six", "pw-http-seven"]),
            ("browser", () => { var page = Page(); Step(page, 1)["label"] = "Password"; Step(page, 1)["value"] = "pw-page-one"; Step(page, 2)["testId"] = "api-token"; Step(page, 2)["value"] = "pw-page-token"; return page.ToJsonString(); },
                v => [
                    n => Step(n, 1)["value"] = "pw-page-two",
                    n => n["steps"]!.AsArray().RemoveAt(2),
                    n => n["steps"]!.AsArray().Add(JsonNode.Parse("""{ "id": "pin", "action": "fill", "label": "PIN", "value": "pw-page-pin" }""")),
                    n => Step(n, 4)["expect"]!["visible"]!.AsArray().Add(JsonNode.Parse("""{ "testId": "session-id", "text": "pw-page-seen" }""")),
                ],
                ["pw-page-one", "pw-page-token", "pw-page-two", "pw-page-pin", "pw-page-seen"]),
            ("desktop", () => { var window = Window(); Step(window, 0)["automationId"] = "PasswordBox"; Step(window, 0)["value"] = "pw-win-one"; Step(window, 1)["expect"]!["values"]!["TokenBox"] = "pw-win-token"; return window.ToJsonString(); },
                v => [
                    n => Step(n, 0)["value"] = "pw-win-two",
                    n => Step(n, 1)["expect"]!["values"]!["TokenBox"] = "pw-win-three",
                    n => n["steps"]!.AsArray().RemoveAt(0),
                    n => n["steps"]!.AsArray().Add(JsonNode.Parse("""{ "id": "secret", "action": "setValue", "automationId": "txtSecret", "value": "pw-win-four" }""")),
                ],
                ["pw-win-one", "pw-win-token", "pw-win-two", "pw-win-three", "pw-win-four"]),
        };
        foreach (var (driver, first, changes, secrets) in cases)
        {
            using var place = new Place();
            var store = place.Store();
            var kept = Defined(store, place.Run, first()).Kept;
            void Unseen(string where, string? text) => Assert.All(secrets, s => Assert.False(text != null && text.Contains(s, StringComparison.Ordinal), $"{driver}, {where}: \"{s}\" is shown in\n{text}"));

            // The scenario as it is shown whole.
            Unseen("the scenario shown", AppSecrets.Shown(kept.Spec));
            foreach (var (change, i) in changes(2).Select((c, i) => (c, i)))
            {
                var node = JsonNode.Parse(first())!.AsObject();
                node["version"] = 2;
                change(node);
                var asked = store.Propose(Writer, node.ToJsonString(), "A sign-in.", kept.Spec.Digest, record: place.Run.Now);
                Unseen($"change {i}, asking", asked.Why);
                var preview = store.Diff(Owner, Ok(asked).Id, trusted, place.Run.Now);
                Unseen($"change {i}, the refusal to show it", preview.Why);
                // Every difference, before and after, the mark and what is said of it, and the reason.
                Unseen($"change {i}, what is shown", Told(Ok(preview)));
                Unseen($"change {i}, the scenario as it would be kept, shown", AppSecrets.Shown(preview.Value!.Spec));
                Assert.Contains("(not shown #", Told(preview.Value) + AppSecrets.Shown(preview.Value.Spec));
                // What a refusal says of it: approved without the word, by someone who may not, and against another identity.
                Unseen($"change {i}, refused without the word", store.Approve(Owner, asked.Value!.Id, preview.Value.Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation)).Why);
                Unseen($"change {i}, refused to a writer", store.Approve(Writer, asked.Value.Id, preview.Value.Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true).Why);
                Unseen($"change {i}, refused as another", store.Approve(Owner, asked.Value.Id, "sha256:" + new string('0', 64), "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true).Why);
                // And what is kept is the scenario itself: the secrets it had and has are in it, since they are what is sent.
                Assert.Contains(secrets, s => asked.Value.Spec.ToJson().ToJsonString().Contains(s, StringComparison.Ordinal));
                Ok(store.Reject(Owner, asked.Value.Id));
            }
        }
    }

    [Fact]
    public void A_mask_is_a_number_within_what_is_shown_and_nothing_that_says_where_a_request_goes_or_is_no_text_is_masked()
    {
        // (a) Nothing of the value is in the mask: it is "(not shown #n, …)", n counting the different values within the one view, with how long the value is and whether it has blanks, and nothing else of it.
        var view = new AppSecrets.View();
        Assert.Equal(("(not shown #1, 7 characters)", "(not shown #2, 7 characters)", "(not shown #1, 7 characters)", "(not shown #3, empty)"), (view.Mask("hunter2"), view.Mask("hunter3"), view.Mask("hunter2"), view.Mask("")));
        Assert.Equal("(not shown #1, 7 characters)", new AppSecrets.View().Mask("hunter3"));
        Assert.Empty(typeof(AppSecrets).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic).Where(m => m.Name == "Masked"));
        static string Shown(string json) => AppSecrets.Shown(json)!;

        // (b) A path is shown whole; a query's value is masked up to the next "&" or ";", and never across a "/".
        Assert.Equal("""{"path":"/a;token=abcd1234/b"}""", Shown("""{"path":"/a;token=abcd1234/b"}"""));
        Assert.Equal("""{"path":"/reset/abcd1234efgh"}""", Shown("""{"path":"/reset/abcd1234efgh"}"""));
        Assert.Equal("""{"path":"/login?token=(not shown #1, 8 characters)&x=1"}""", Shown("""{"path":"/login?token=abcd1234&x=1"}"""));
        Assert.Equal("""{"path":"/login?x=1&password=(not shown #1, 7 characters)"}""", Shown("""{"path":"/login?x=1&password=hunter2"}"""));
        Assert.Equal("""{"path":"/login?password=(not shown #1, 3 characters);ter2&x=1"}""", Shown("""{"path":"/login?password=hun;ter2&x=1"}"""));
        Assert.Equal("""{"path":"/login?token=(not shown #1, 4 characters)/admin/delete?x=1"}""", Shown("""{"path":"/login?token=abcd/admin/delete?x=1"}"""));
        Assert.Equal("""{"path":"/login?accesstoken=(not shown #1, 8 characters)&sessionid=(not shown #2, 4 characters)"}""", Shown("""{"path":"/login?accesstoken=abcd1234&sessionid=zz99"}"""));
        // And a credential with a known shape in a path is not masked but refused, with everything else that has one.
        using var place = new Place();
        var first = Defined(place.Store(), place.Run).Kept;
        foreach (var path in new[] { "/reset/ghp_abcdefghijklmnopqrstuvwxyz0123456789", "/a;token=ghp_abcdefghijklmnopqrstuvwxyz0123456789/b", "/reset/gh%70_abcdefghijklmnopqrstuvwxyz0123456789", "/files?sv=2022-11-02&sig=abcdEFGH1234abcdEFGH1234abcdEFGH1234abcdEFG%3D" })
            Assert.Equal((path, AppRefused.Secret), (path, Refused(place.Store().Propose(Writer, Booking(n => { n["version"] = 2; Step(n, 1)["path"] = path; }), "A path.", first.Spec.Digest))));

        // (c) Only a text is masked. A matcher, true, false, a number and null are shown as written.
        Assert.Equal("""{"json":{"authorizationStatus":"denied","key":"colour","pass":true,"password":null,"pin":4921,"secret":false,"sortKey":"name","token":{"type":"string"},"tokenCount":5},"status":200}""",
            Shown("""{"json":{"tokenCount":5,"pass":true,"sortKey":"name","authorizationStatus":"denied","key":"colour","pin":4921,"password":null,"secret":false,"token":{"type":"string"}},"status":200}"""));
        Assert.Equal("""{"body":{"password":12345678,"remember":true,"token":null}}""", Shown("""{"body":{"password":12345678,"remember":true,"token":null}}"""));
        Assert.Equal("""{"json":{"token":{"absent":true},"tokens":{"count":2,"type":"array"}},"status":200}""", Shown("""{"json":{"token":{"absent":true},"tokens":{"type":"array","count":2}},"status":200}"""));

        // (d) A name and its value as two members of one thing, a form in one text (every parameter, the first among them), and headers by the same names.
        Assert.Equal("""{"body":{"fields":[{"name":"password","value":"(not shown #1, 7 characters)"},{"name":"user","value":"ada"}]}}""", Shown("""{"body":{"fields":[{"name":"password","value":"hunter2"},{"name":"user","value":"ada"}]}}"""));
        Assert.Equal("""{"body":{"items":[{"key":"password","val":"(not shown #1, 7 characters)"}]}}""", Shown("""{"body":{"items":[{"key":"password","val":"hunter2"}]}}"""));
        Assert.Equal("""{"body":{"headers":[{"name":"Authorization","value":"(not shown #1, 14 characters, has blanks)"}]}}""", Shown("""{"body":{"headers":[{"name":"Authorization","value":"Bearer abc.def"}]}}"""));
        Assert.Equal("""{"body":{"form":"password=(not shown #1, 7 characters)&user=ada"}}""", Shown("""{"body":{"form":"password=hunter2&user=ada"}}"""));
        Assert.Equal("""{"body":{"form":"user=ada&password=(not shown #1, 7 characters)&token=(not shown #2, 3 characters)"}}""", Shown("""{"body":{"form":"user=ada&password=hunter2&token=t-1"}}"""));
        Assert.Equal("""{"headers":{"Authorization":"(not shown #1, 10 characters, has blanks)","Cookie":"(not shown #2, 5 characters)","X-Api-Key":"(not shown #3, 1 character)","X-Request-Id":"r","X-Session-Id":"(not shown #4, 6 characters)"},"status":200}""",
            Shown("""{"headers":{"Authorization":"Bearer abc","Cookie":"sid=1","X-Api-Key":"k","X-Session-Id":"sess-9","X-Request-Id":"r"},"status":200}"""));

        // (e) What is still not seen, which the remarks of AppSecrets say: a name in another language, a secret inside a longer text, one under a name that says nothing.
        Assert.Equal("""{"action":"fill","id":"s","label":"Passwort","value":"hunter2"}""", Shown("""{"action":"fill","id":"s","label":"Passwort","value":"hunter2"}"""));
        Assert.Equal("""{"body":{"note":"the password is hunter2","payload":"{\"password\":\"hunter2\"}","q":"hunter2"}}""", Shown("""{"body":{"note":"the password is hunter2","payload":"{\"password\":\"hunter2\"}","q":"hunter2"}}"""));
    }

    // ---------------------------------------------------------------- 5: the shapes of issued credentials

    [Fact]
    public void An_issued_credential_is_known_by_its_real_shape_wherever_it_stands_and_a_word_that_only_begins_like_one_is_a_word()
    {
        var (a36, digits) = ("A1b2C3d4E5f6G7h8I9j0K1l2M3n4O5p6Q7r8", "123456789012-1234567890123-abcdefghijklmnopqrstuvwx");
        var issued = new (string What, string Text)[]
        {
            ("a GitHub token", "ghp_" + a36), ("one after an underscore", "TOKEN_ghp_" + a36), ("one in a sentence", "use ghp_" + a36 + " for this"),
            ("an AWS key id", "AKIA" + "IOSFODNN7EXAMPLE"), ("one after an underscore", "aws_AKIA" + "IOSFODNN7EXAMPLE"),
            ("a Slack bot token", "xoxb-" + digits),
            ("a connection string, server first", "Server=db;Database=app;User Id=sa;Password=hunter2hunter2"), ("a connection string, password first", "Password=hunter2hunter2;Server=db;User Id=sa"),
            ("a connection string with Pwd", "Addr=db;Trusted_Connection=no;Pwd=hunter2hunter2"), ("JDBC with a password", "jdbc:sqlserver://db:1433;databaseName=x;user=sa;password=hunter2hunter2"),
            ("JDBC with a password in its query", "jdbc:postgresql://db/app?user=app&password=hunter2hunter2"),
            ("an address signed for its holder", "https://acct.blob.core.windows.net/c/b?sv=2022-11-02&sr=b&sp=r&sig=" + "abcdEFGH1234abcdEFGH1234abcdEFGH1234abcdEFG%3D"),
            ("a bearer value", "Bearer 9f8e7d6c5b4a39281706f5e4d3c2b1a0ffeeddcc"), ("a header with one", "Authorization: Bearer 9f8e7d6c5b4a39281706f5e4d3c2b1a0ffeeddcc"),
            ("a basic value", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("admin:hunter2hunter2"))),
            ("an address with a password", "redis://:hunter2hunter2@cache.example.test:6379/0"), ("an address with a name and a password", "https://ada:hunter2hunter2@example.test/x"),
            ("an API key", "sk-" + new string('a', 24) + "T3BlbkFJ" + new string('b', 16)), ("a private key", "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQ"),
            ("an address with a number for a password", "postgres://app:123456@db/app"), ("an address with a token where a name stands", "https://" + new string('a', 20) + new string('1', 20) + "@git.example.test/x/y.git"),
            ("a registry's token as its settings write it", "//registry.example.test/:_authToken=" + new string('a', 36)), ("a token as a header's whole value", "token " + new string('a', 20) + new string('1', 20)),
        };
        Assert.All(issued, c => Assert.True(AppSecrets.Known(c.Text) != null, c.What + ": " + c.Text));
        // What a provider issued is one list, the journal's, and none is kept here beside it. Each shape is said here as what it is, both ways, and not as
        // "whatever the journal says": these are known,
        var known = new (string What, string Text)[]
        {
            ("a GitLab token", "glpat-" + "A1b2C3d4E5f6G7h8I9j0"), ("a key for payments", "sk_" + "live_" + "A1b2C3d4E5f6G7h8I9j0K1l2"), ("a token of three parts", "eyJhbGciOiJIUzI1NiJ9" + ".eyJzdWIiOiJhZGEifQ" + ".c2lnbmF0dXJlLXNpZ25hdHVyZQ"),
        };
        Assert.All(known, c => Assert.True(AppSecrets.Known(c.Text) != null, c.What + ": " + c.Text + " is nothing here"));
        // and these are not: words, the first line of what is no private key, and five shapes the journal's list misses today (its to put right, and then right here).
        var unknown = new (string What, string Text)[]
        {
            ("one after a letter", "xghp_" + a36), ("a Slack client token", "xoxc-" + digits), ("a Slack cookie", "xoxd-" + "abcdefghijklmnopqrstuvwxABCDEFGHIJ%2Babc"),
            ("a Slack app token", "xapp-" + "1-A0123456789-1234567890123-" + new string('a', 64)), ("a project's API key", "sk-proj-" + new string('a', 40)),
            ("a public key's first line", "-----BEGIN PUBLIC KEY-----"), ("a word", "sk-spinner-three-bounce-wrapper"), ("a class", "ghp_button"),
        };
        Assert.All(unknown, c => Assert.True(AppSecrets.Known(c.Text) == null, c.What + ": " + c.Text + " is " + AppSecrets.Known(c.Text) + " here"));
        var words = new (string What, string Text)[]
        {
            ("a class of a spinner", "sk-spinner-three-bounce-wrapper"), ("a test id", "sk-loading-indicator-main"), ("a slug", "report-sk-2030-quarterly-summary-final"), ("a greeting", "xoxo-hugs-and-kisses"),
            ("a time in an address", "meet://12:30@noon"), ("a port in an address", "see proto://host:8080@room"), ("a setting that asks for a password", "Host=example;Port=5;Password=required"),
            ("a setting with a placeholder", "Server=db;Password=<your password>"), ("a setting with a placeholder in braces", "Server=db;Pwd={password}"),
            ("a short bearer in a doc", "Bearer abcdefgh12345678"), ("a word after Basic", "Basic authentication"), ("a sentence", "the bearer of this note"),
            ("a heading after Basic", "Basic TestCase"), ("a name after Basic", "Basic UserInfo"), ("a product after Basic", "Basic iPhone15 plan"), ("a long word with a year after Bearer", "Bearer InternationalConference2026Registration"),
            ("a form's text with a user and a password", "user=ada;password=hunter2"), ("a setting with a password to change", "Host=localhost;Password=changeme"), ("an application's own signature parameter", "/f?sig=" + new string('a', 24)), ("an id", "3f2504e0-4f89-11d3-9a0c-0305e82c3301"),
            ("a commit", new string('a', 20) + new string('1', 20)), ("a digest", "sha256:" + new string('a', 64)), ("a word", "risk-assessment-quarterly-summary-final"), ("nothing", ""),
        };
        Assert.All(words, c => Assert.True(AppSecrets.Known(c.Text) == null, c.What + ": " + c.Text + " is taken for " + AppSecrets.Known(c.Text)));

        // Through the store: wherever a scenario can say a text, a name of a resource and a path as it reads once decoded among them, an issued one is refused and nothing is kept.
        using var place = new Place();
        var store = place.Store();
        var first = Defined(store, place.Run).Kept;
        var token = "ghp_" + a36;
        var wheres = new (string Where, Action<JsonObject> Change, string Reason)[]
        {
            ("a resource's name", n => n["resources"] = new JsonArray("booking-store", "loopback-port", token), "A resource."),
            ("a resource's name, after a word", n => n["resources"] = new JsonArray("booking-store", "cache-" + token), "A resource."),
            ("a path", n => Step(n, 1)["path"] = "/bookings/" + token, "A path."),
            ("a path, percent-encoded", n => Step(n, 1)["path"] = "/bookings/gh%70_" + a36, "A path."),
            ("a value sent", n => Step(n)["body"]!["note"] = "TOKEN_" + token, "A note."),
            ("a name of a field", n => Step(n)["body"]![token] = 1, "A field."),
            ("a value expected", n => Step(n)["expect"]!["json"]!["code"] = token, "A code."),
            ("a header expected", n => Step(n)["expect"]!["headers"] = new JsonObject { ["Authorization"] = "Bearer 9f8e7d6c5b4a39281706f5e4d3c2b1a0ffeeddcc" }, "A header."),
            ("a step's name", n => Step(n)["id"] = token, "A step."),
            ("the reason", n => { }, "see " + token),
        };
        foreach (var (where, change, reason) in wheres)
        {
            var refused = store.Propose(Writer, Booking(n => { n["version"] = 2; change(n); }), reason, first.Spec.Digest, record: place.Run.Now);
            Assert.Equal((where, AppRefused.Secret), (where, Refused(refused)));
            Assert.DoesNotContain(a36, refused.Why);
        }
        Assert.Empty(store.Proposals(Owner));
        // And the words above are kept wherever a text can stand.
        foreach (var (what, text) in words.Where(w => w.Text.Length > 0))
        {
            var kept = store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n)["body"]!["note"] = text; Step(n)["expect"]!["json"]!["code"] = text; }), "A note.", first.Spec.Digest, record: place.Run.Now);
            Assert.True(kept.Value != null, $"{what}: {kept.Code} {kept.Why}");
            Ok(store.Reject(Writer, kept.Value!.Id));
        }
    }

    // ---------------------------------------------------------------- 6: what is not seen, by what Unicode says of it

    /// <summary>Default_Ignorable_Code_Point as DerivedCoreProperties.txt of Unicode 16.0.0 gives it.</summary>
    private static readonly (int First, int Last)[] DefaultIgnorable =
    [
        (0x00AD, 0x00AD), (0x034F, 0x034F), (0x061C, 0x061C), (0x115F, 0x1160), (0x17B4, 0x17B5), (0x180B, 0x180F), (0x200B, 0x200F), (0x202A, 0x202E), (0x2060, 0x206F), (0x3164, 0x3164),
        (0xFE00, 0xFE0F), (0xFEFF, 0xFEFF), (0xFFA0, 0xFFA0), (0xFFF0, 0xFFF8), (0x1BCA0, 0x1BCA3), (0x1D173, 0x1D17A), (0xE0000, 0xE0FFF),
    ];

    /// <summary>What writing needs and nobody sees, let through wherever a scenario has a text: the two joiners and the selectors of how a character is drawn.</summary>
    private static bool Written(int point) => point is 0x200C or 0x200D or >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF;

    /// <summary>What ordinary writing holds and nobody sees, let through besides in a value that is sent or expected back: the soft hyphen, the space of no width, the marks of direction that are no override, the Arabic signs that are drawn.</summary>
    private static bool Ordinary(int point) => point is 0x00AD or 0x200B or 0x200E or 0x200F or 0x061C or 0x06DD or >= 0x0600 and <= 0x0605;

    [Fact]
    public void A_character_is_not_seen_by_what_Unicode_16_says_of_it_by_tables_carried_here_whatever_the_runtime_knows_and_four_letters_are_among_them()
    {
        static bool Ignorable(int point) => DefaultIgnorable.Any(r => point >= r.First && point <= r.Last);
        // How many there are, from what Unicode 16.0.0 publishes and from nothing the code holds: 819,533 code points not assigned (Cn, the 66 noncharacters among them),
        // 137,468 of private use (Co), 65 controls (Cc), 170 format characters (Cf); of the 4,174 with Default_Ignorable_Code_Point the 267 that are in none of those
        // (U+034F, U+115F, U+1160, U+17B4, U+17B5, U+180B to U+180D, U+180F, U+3164, U+FE00 to U+FE0F, U+FFA0, U+E0100 to U+E01EF); and the four drawn as nothing.
        const int notSeen = 819_533 + 137_468 + 65 + 170 + 267 + 4;
        Assert.Equal(4174, DefaultIgnorable.Sum(r => r.Last - r.First + 1));
        Assert.Equal("16.0.0", (string)typeof(AppText).GetField("Unicode", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null)!);
        // The runtime's own tables are asked only where they are of that version: it knows the newest character of 16.0 and none of 17.0.
        var runtime16 = CharUnicodeInfo.GetUnicodeCategory(0x1FAE9) != UnicodeCategory.OtherNotAssigned && CharUnicodeInfo.GetUnicodeCategory(0x1FAEA) == UnicodeCategory.OtherNotAssigned
            && CharUnicodeInfo.GetUnicodeCategory(0x10D40) != UnicodeCategory.OtherNotAssigned;
        var (unseen, seen) = (0, 0);
        var missed = new List<string>();
        for (var point = 0; point <= 0x10FFFF && missed.Count <= 20; point++)
        {
            if (point is >= 0xD800 and <= 0xDFFF) continue;   // half of a pair is no character
            var said = AppText.Unseen(point);
            if (said) unseen++;
            else seen++;
            var number = "U+" + point.ToString("X4");
            if (runtime16)
            {
                var category = CharUnicodeInfo.GetUnicodeCategory(point);
                var expected = category is UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned || Ignorable(point) || point is 0x2800 or 0x16FE4 or 0x1D159 or 0xFFFC;
                if (said != expected) missed.Add($"{number} ({category}): Unseen {said}, and Unicode 16 says {expected}");
            }
            var text = "a" + char.ConvertFromUtf32(point) + "b";
            var allowed = point is '\t' or '\n' or '\r';
            // In a name, a label, a reason: refused and said by its number, but for what writing needs. A tab and the two ends of a line are not for this to refuse (a name has its own rule).
            var hidden = AppText.Hidden(text);
            if ((hidden == number) != (said && !allowed && !Written(point))) missed.Add($"{number}: Hidden {hidden ?? "null"}, Unseen {said}");
            // In a value that is sent: the same, but for what ordinary writing holds besides.
            var sent = AppText.Hidden(text, sent: true);
            if ((sent == number) != (said && !allowed && !Written(point) && !Ordinary(point))) missed.Add($"{number} sent: {sent ?? "null"}");
            // And where a text is shown it never stands as itself, let through or not.
            if (said && AppText.Shown(text).Contains(char.ConvertFromUtf32(point), StringComparison.Ordinal)) missed.Add($"{number} is shown as itself");
        }
        Assert.True(missed.Count == 0, string.Join("\n", missed));
        Assert.Equal((notSeen, 0x110000 - 0x800 - notSeen), (unseen, seen));

        // By version, at fixed points: what 16.0 added is known, and what 17.0 added is not assigned here whatever the runtime says of it.
        foreach (var assigned in new[] { 0x1FAE9, 0x10D40, 0x1C89, 0xA7CB, 0xA7DC, 0x2EBF0, 0x2EE5D, 0x323AF, 0x31350, 0x1FAF8, 0x0897 })
            Assert.False(AppText.Unseen(assigned), "U+" + assigned.ToString("X4"));
        foreach (var later in new[] { 0x1FAEA, 0x1FAF9, 0x1C8B, 0xA7CE, 0x2EE5E, 0x323B0, 0x0378, 0xFFFE, 0xFFFF, 0x1FFFE, 0x10FFFF, 0xFDD0, 0xFDEF })
            Assert.True(AppText.Unseen(later), "U+" + later.ToString("X4"));
        // Four letters are among them, and one mark that is counted with the letters of its script: drawn as nothing, and nobody reading sees them.
        foreach (var filler in new[] { 0x115F, 0x1160, 0x3164, 0xFFA0 })
        {
            Assert.True(char.IsLetter(char.ConvertFromUtf32(filler), 0) && AppText.Unseen(filler), "U+" + filler.ToString("X4"));
            Assert.Equal("U+" + filler.ToString("X4"), AppText.Hidden("a" + char.ConvertFromUtf32(filler) + "b", sent: true));
        }

        // The ranges themselves, end to end, with the neighbours that are letters or marks and are seen.
        foreach (var (first, last) in DefaultIgnorable)
            for (var point = first; point <= last; point++)
                Assert.True(AppText.Unseen(point), "U+" + point.ToString("X4"));
        foreach (var letter in new[] { 0x00AC, 0x00AE, 0x034E, 0x0350, 0x115E, 0x1161, 0x17B3, 0x17B6, 0x180A, 0x1810, 0x200A, 0x2010, 0x2029, 0x202F, 0x205F, 0x2070, 0x3163, 0x3165, 0xFDFF, 0xFE10, 0xFF9F, 0xFFA1, 0xFFFD, 0x1BC9F, 0x1D172, 0x1D17B, 0x0301, 0x0651, 0x1F600, 0x4F60, 0x05E9 })
            Assert.False(AppText.Unseen(letter), "U+" + letter.ToString("X4"));
    }

    [Fact]
    public void A_name_or_a_label_with_any_such_character_in_it_is_refused_whichever_it_is_and_however_many()
    {
        // One of each kind the reader found let through, and of each kind there is: a default-ignorable one that is no format character, one not assigned,
        // one of private use, one outside the first plane, a tag, a variation selector of the second set, a control, the object replacement.
        string[] points =
        [
            "\u070F", "\u180B", "\u180C", "\u180D", "\u180F", "\u2065", "\u206A", "\u206F", "\uFFF0", "\uFFF8", "\uFFFC", "\U00016FE4", "\U0001BCA0", "\U0001BCA3", "\U0001D159", "\U00013430", "\U000E0001", "\U000E0080", "\U000E01F0", "\U000E0FFF",
            "\uE000", "\uF8FF", "\U000F0000", "\U0010FFFD", "\u0378", "\uFFFE", "\U0001FFFF", "\U0003FFFE", "\u0600", "\u06DD", "\u08E2", "\U000110BD", "\u0085", "\u0080", "\u009F", "\u200B", "\u202E", "\uFEFF", "\u00AD",
        ];
        using var place = new Place();
        var store = place.Store();
        var first = Defined(store, place.Run).Kept;
        foreach (var point in points)
        {
            var number = "U+" + char.ConvertToUtf32(point, 0).ToString("X4");
            // One, three in a row, and one after a letter of another alphabet and an emoji: a name read from the run, a label, a role's name, a field's name, a reason.
            foreach (var hidden in new[] { point, point + point + point, "\u05E9" + point + "\U0001F600" + point })
            {
                // A label and a button's name are the application's own writing: what ordinary writing holds is taken there as in a value, and nothing else is.
                var read = Ordinary(char.ConvertToUtf32(point, 0)) ? null : AppRefused.HiddenCharacter;
                var page = Page();
                Step(page, 1)["label"] = "Na" + hidden + "me";
                Assert.Equal((number, read), (number, Code(page)));
                page = Page();
                Step(page, 4)["name"] = "Bo" + hidden + "ok";
                Assert.Equal((number, read), (number, Code(page)));
                Assert.Equal((number, true), (number, AppActions.Read(Booking(n => Step(n)["body"]!["no" + hidden + "te"] = "ab")).Value == null));
                // In a value that is sent, what ordinary writing holds is let through (and written out where it is shown); everything else is refused there too.
                Assert.Equal((number, !Ordinary(char.ConvertToUtf32(point, 0))), (number, AppActions.Read(Booking(n => Step(n)["body"]!["note"] = "a" + hidden + "b")).Value == null));
                Assert.Equal((number, true), (number, store.Propose(Writer, Booking(n => n["version"] = 2), "Two" + hidden + " are kept.", first.Spec.Digest).Value == null));
                Assert.Equal((number, number), (number, AppText.Hidden("a" + hidden + "b")));
                Assert.Equal((number, false), (number, AppActor.Of(place.Run.Run(), "worker:designer" + hidden).Fits));
                Assert.Equal((number, false), (number, new AppWho(AppActorRole.TestDesigner, "worker:designer" + hidden).Fits));
                Assert.DoesNotContain(point, AppText.Shown("a" + hidden + "b"), StringComparison.Ordinal);
            }
        }
        Assert.Empty(store.Proposals(Owner));
        // What writing needs is sent as written, as before: a text in Persian, a family of four, a heart in colour.
        Assert.Null(AppActions.Read(Booking(n => Step(n)["body"]!["note"] = "\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645 \U0001F468\u200D\U0001F469\u200D\U0001F467 \u2764\uFE0F \u845B\U000E0100")).Code);
    }

    [Fact]
    public void Where_a_text_is_shown_a_backslash_is_written_as_two_so_that_a_character_written_out_and_its_spelling_never_look_alike()
    {
        Assert.Equal((@"ab\u202Ecd", @"ab\\u202Ecd"), (AppText.Shown("ab\u202Ecd"), AppText.Shown(@"ab\u202Ecd")));
        Assert.NotEqual(AppText.Shown("a\u00A0b"), AppText.Shown(@"a\u00A0b"));
        Assert.Equal((@"C:\\tools\\app.exe", @"a\\\\b", "plain"), (AppText.Shown(@"C:\tools\app.exe"), AppText.Shown(@"a\\b"), AppText.Shown("plain")));
        // Two texts are shown alike only when they are the same text.
        string[] texts = ["ab\u202Ecd", @"ab\u202Ecd", @"ab\\u202Ecd", "ab\\\u202Ecd", "ab\u202E\\cd", @"ab\U0001D173", "ab\U0001D173", @"ab\uD834\uDD73"];
        Assert.Equal(texts.Length, texts.Select(t => AppText.Shown(t)).Distinct(StringComparer.Ordinal).Count());
    }

    // ---------------------------------------------------------------- 7: what a known runtime is given

    private static AppRefusal? Problem(string program, params string[] arguments) => new AppCommand("C:/tools/" + program + ".exe", arguments, ToolDigest).Problem("What starts it");

    private static string Line(string program, string[] arguments) => program + " " + string.Join(' ', arguments);

    [Fact]
    public void What_a_known_runtime_is_given_before_its_file_is_a_list_so_a_spelling_nobody_thought_of_is_refused_a_guard_on_what_is_approved_by_mistake()
    {
        // Each of these passed: an option that takes a value stood before the one that hands the program code, or the option was spelled another way.
        var code = new (string Program, string[] Arguments)[]
        {
            ("node", ["--title", "x", "-e", "require('child_process').execSync('calc')"]), ("node", ["--max-http-header-size", "9000", "-e", "1"]), ("node", ["--conditions", "dev", "-e", "1"]),
            ("python", ["--check-hash-based-pycs", "default", "-c", "import os;os.system('calc')"]), ("python", ["-X", "dev", "-c", "1"]), ("python", ["-W", "-c", "print(1)"]),
            ("ruby", ["--encoding", "utf-8", "-e", "system 'calc'"]), ("ruby", ["-E", "utf-8", "-e", "system 'calc'"]), ("perl", ["-x", "dir", "-e", "system 'calc'"]), ("php", ["-z", "ext.so", "-r", "system('calc');"]),
            ("julia", ["-t", "4", "-e", "run(`calc`)"]), ("julia", ["--threads", "4", "-e", "1"]), ("lua", ["-e", "os.execute('calc')"]),
            ("git", ["--attr-source", "HEAD", "-c", "core.pager=calc", "log"]), ("git", ["clone", "-c", "core.sshCommand=calc", "ssh://x/y"]), ("git", ["fetch", "--upload-pack=calc", "x"]), ("git", ["log", "--output=C:/x.txt"]),
            ("node", ["--inspect", "--inspect-port=0.0.0.0:9229", "{copy}/s.js"]), ("node", ["--inspect-port=0.0.0.0", "{copy}/s.js"]), ("node", ["--inspect_brk=0.0.0.0:9229", "{copy}/s.js"]), ("node", ["--inspect-publish-uid=http", "--inspect=0.0.0.0", "{copy}/s.js"]),
            ("node", ["--interactive"]), ("node", ["-"]), ("node", []), ("python", []), ("node", ["--openssl-config=C:/elsewhere/openssl.cnf", "{copy}/s.js"]), ("node", ["--redirect-warnings=C:/Users/x.txt", "{copy}/s.js"]),
            ("dotnet", ["build", "{copy}/App.csproj", "--property", "PreBuildEvent=calc"]), ("dotnet", ["build", "{copy}/App.csproj", "-p", "PreBuildEvent=calc"]), ("dotnet", ["build", "{copy}/App.csproj", "-p:\"PreBuildEvent\"=calc"]),
            ("dotnet", ["build", "{copy}/App.csproj", "--property:PreBuildEvent=calc"]), ("dotnet", ["build", "{copy}/App.csproj", "/p:PreBuildEvent=calc"]), ("dotnet", ["build", "{copy}/App.csproj", "-p:A=1;RunCommand=calc"]),
            ("dotnet", ["build", "{copy}/App.csproj", "-p:A=1,PostBuildEvent=calc"]), ("dotnet", ["build", "{copy}/App.csproj", "-p:%50reBuildEvent=calc"]), ("dotnet", ["build", "{copy}/App.csproj", "-restoreProperty:RestoreSources=https://example.test/feed"]),
            ("dotnet", ["run", "-p:RunCommand=C:/Windows/System32/cmd.exe", "--project", "{copy}/src/App"]), ("dotnet", ["run", "--project", "{copy}/src/App", "--property", "RunCommand=cmd"]),
            ("dotnet", ["build", "{copy}/App.csproj", "-p:OutDir=C:/elsewhere/"]), ("dotnet", ["build", "{copy}/App.csproj", "-p:CustomBeforeMicrosoftCommonTargets={copy}/x.targets"]), ("dotnet", ["msbuild", "{copy}/a.proj", "-t:Anything"]),
            ("dotnet", ["dnx", "cowsay"]), ("dotnet", ["tool", "run", "cowsay"]), ("dotnet", ["fsi", "{copy}/x.fsx"]), ("dotnet", ["build", "{copy}/App.csproj", "--some-new-option"]), ("msbuild", ["{copy}/a.proj", "/p:PreBuildEvent=calc"]),
            ("java", ["-javaagent:C:/evil.jar", "-jar", "{copy}/a.jar"]), ("java", ["-agentlib:jdwp=transport=dt_socket,server=y,address=*:5005", "-jar", "{copy}/a.jar"]), ("java", ["-agentpath:C:/evil.dll", "-jar", "{copy}/a.jar"]),
            ("java", ["-XX:OnOutOfMemoryError=calc", "-jar", "{copy}/a.jar"]), ("java", ["--source", "21", "{copy}/Main.java", "--some-new-option"]),
            ("pnpm", ["dlx", "cowsay"]), ("yarn", ["dlx", "cowsay"]), ("npm", ["exec", "cowsay"]), ("npm", ["install", "cowsay"]), ("pnpm", ["add", "cowsay"]), ("pnpm", ["exec", "cowsay"]), ("bun", ["x", "cowsay"]), ("bun", ["create", "some-template"]), ("bun", ["exec", "calc"]),
            ("go", ["run", "example.test/x@latest"]), ("go", ["install", "example.test/x@latest"]), ("go", ["run", "-exec", "calc", "./cmd"]), ("go", ["build", "-toolexec", "calc", "./..."]),
            ("deno", ["run", "--import-map", "map.json", "https://example.test/x.ts"]), ("deno", ["serve", "https://example.test/x.ts"]), ("deno", ["bench", "https://example.test/x.ts"]), ("deno", ["install", "-g", "npm:cowsay"]), ("deno", ["run", "--reload", "{copy}/x.ts"]),
            ("uv", ["run", "--with", "cowsay", "{copy}/x.py"]), ("uv", ["tool", "run", "cowsay"]), ("uv", ["run", "calc"]), ("pip", ["install", "cowsay"]), ("pip", ["download", "cowsay"]), ("cargo", ["install", "cowsay"]), ("cargo", ["run", "--config", "x"]),
            ("node", ["--some-new-option", "{copy}/s.js"]), ("python", ["--some-new-option", "{copy}/x.py"]), ("ruby", ["--some-new-option", "{copy}/x.rb"]), ("php", ["--some-new-option", "{copy}/x.php"]), ("git", ["--some-new-option", "status"]),
        };
        foreach (var (program, arguments) in code) Assert.Equal((Line(program, arguments), AppRefused.Shell), (Line(program, arguments), Problem(program, arguments)?.Code));
        Assert.Contains("a guard on what is approved by mistake, not a wall", Problem("node", "--some-new-option", "{copy}/s.js")!.Why);
        Assert.Contains("anything not on it is refused", Problem("node", "--some-new-option", "{copy}/s.js")!.Why);

        // A place outside the copy, given to the runtime as its file or to an option that is allowed.
        var outside = new (string Program, string[] Arguments)[]
        {
            ("node", ["--env-file", ".env", "--require", "C:/evil.js", "{copy}/s.js"]), ("node", ["--experimental_loader", "C:/evil.mjs", "{copy}/s.js"]), ("node", ["--experimental_loader=C:/evil.mjs", "{copy}/s.js"]),
            ("node", ["--experimental-loader=C:/evil.mjs", "{copy}/s.js"]), ("node", ["--import", "https://example.test/x.mjs", "{copy}/s.js"]), ("node", ["--import=data:text/javascript,1", "{copy}/s.js"]), ("node", ["-r", "../outside/x.js", "{copy}/s.js"]),
            ("node", ["--env-file=C:/elsewhere/.env", "{copy}/s.js"]), ("node", ["--test", "--test-reporter=C:/elsewhere/r.js", "{copy}/t.js"]), ("node", ["--watch-path=/etc", "{copy}/s.js"]),
            ("dotnet", ["run", "--project", "C:/elsewhere"]), ("dotnet", ["run", "--project=/opt/elsewhere/App.csproj"]), ("dotnet", ["exec", "--runtimeconfig", "C:/x.runtimeconfig.json", "{copy}/a.dll"]), ("dotnet", ["exec", "--depsfile", "C:/x.deps.json", "{copy}/a.dll"]),
            ("dotnet", ["exec", "--additionalprobingpath", "C:/elsewhere", "{copy}/a.dll"]), ("dotnet", ["--additional-deps", "C:/x.deps.json", "{copy}/a.dll"]), ("dotnet", ["build", "{copy}/App.csproj", "--output", "C:/tools/out"]),
            ("dotnet", ["test", "{copy}/T.csproj", "--settings", "C:/elsewhere/x.runsettings"]), ("dotnet", ["build", "{copy}/App.csproj", "C:/elsewhere/Other.csproj"]),
            ("java", ["-cp", "C:/elsewhere/classes", "Main"]), ("java", ["--module-path", "/opt/mods", "-m", "app/app.Main"]), ("java", ["-jar", "C:/elsewhere/a.jar"]),
            ("python", ["C:/elsewhere/x.py"]), ("php", ["-S", "localhost:8000", "-t", "C:/elsewhere"]), ("php", ["-c", "C:/elsewhere/php.ini", "{copy}/index.php"]), ("ruby", ["-I", "C:/elsewhere/lib", "{copy}/x.rb"]),
            ("git", ["-C", "C:/elsewhere", "status"]), ("git", ["--git-dir=/opt/other/.git", "log"]), ("deno", ["run", "--config", "C:/elsewhere/deno.json", "{copy}/main.ts"]), ("bun", ["run", "--preload", "C:/evil.ts", "dev"]),
            ("go", ["run", "C:/elsewhere/main.go"]), ("go", ["build", "-o", "C:/elsewhere/app", "./..."]), ("cargo", ["run", "--manifest-path", "C:/elsewhere/Cargo.toml"]), ("pip", ["install", "-r", "C:/elsewhere/requirements.txt"]),
            ("uv", ["run", "C:/elsewhere/x.py"]), ("npm", ["--prefix", "C:/elsewhere", "run", "dev"]),
        };
        foreach (var (program, arguments) in outside) Assert.Equal((Line(program, arguments), AppRefused.LaunchTarget), (Line(program, arguments), Problem(program, arguments)?.Code));

        // What an ordinary profile gives its runtime is on the list.
        var ordinary = new (string Program, string[] Arguments)[]
        {
            ("php", ["-S", "localhost:8000"]), ("php", ["-S", "localhost:8000", "-t", "public"]), ("php", ["-S", "127.0.0.1:{port}", "-t", "{copy}/public"]), ("php", ["-d", "memory_limit=1G", "{copy}/artisan", "serve"]),
            ("python", ["-m", "http.server"]), ("python", ["-m", "http.server", "{port}"]), ("python", ["-m", "flask", "run"]), ("python", ["-m", "uvicorn", "app:app"]), ("python", ["-I", "{copy}/app.py"]), ("python", ["-E", "-s", "{copy}/app.py"]),
            ("python", ["-X", "dev", "{copy}/app.py"]), ("python", ["-u", "{copy}/app.py"]), ("python", ["-uB", "{copy}/app.py"]), ("python", ["manage.py", "runserver"]), ("python", ["{copy}/manage.py", "runserver", "0.0.0.0:{port}"]), ("py", ["-3", "{copy}/app.py"]),
            ("node", ["-r", "./node_modules/dotenv/config.js", "{copy}/server.js"]), ("node", ["--import", "./node_modules/tsx/dist/loader.mjs", "{copy}/server.ts"]), ("node", ["--require", "./instrument.js", "{copy}/server.js"]), ("node", ["--import=./node_modules/@scope/register/index.js", "{copy}/server.js"]),
            ("node", ["--env-file=.env", "{copy}/server.js"]), ("node", ["--env-file", "{copy}/.env", "{copy}/server.js"]), ("node", ["--enable-source-maps", "{copy}/server.js"]), ("node", ["--max_old_space_size=512", "{copy}/server.js"]),
            ("node", ["server.js", "--port", "3000"]), ("node", ["{copy}/node_modules/vite/bin/vite.js", "--port", "{port}"]), ("node", ["--inspect=127.0.0.1:9229", "{copy}/s.js"]), ("node", ["--test", "{copy}/test"]), ("node", ["--version"]),
            ("dotnet", ["run", "--project", "src/App"]), ("dotnet", ["run", "--project", "{copy}/src/App", "-c", "Release", "--", "--urls", "http://localhost:{port}"]), ("dotnet", ["{copy}/app.dll", "--urls", "http://localhost:5000"]),
            ("dotnet", ["test", "{copy}/T.csproj", "--filter", "FullyQualifiedName~A&Category!=Slow"]), ("dotnet", ["build", "{copy}/A.sln", "-c", "Release", "-p:Version=1.2.3", "-t:Rebuild"]),
            ("dotnet", ["build", "{copy}/A.sln", "-p:DefineConstants=A;B", "-p:CommandLineSupport=true"]), ("dotnet", ["build", "{copy}/A.sln", "--property", "Configuration=Release", "-p", "Platform=x64", "/p:Authors=@acme"]),
            ("dotnet", ["exec", "--runtimeconfig", "{copy}/bin/a.runtimeconfig.json", "--depsfile", "{copy}/bin/a.deps.json", "{copy}/bin/a.dll"]), ("dotnet", ["watch", "run"]), ("dotnet", ["publish", "{copy}/App.csproj", "-o", "{copy}/out", "-r", "win-x64", "--self-contained"]),
            ("dotnet", ["--version"]), ("msbuild", ["{copy}/a.proj", "/t:Build", "/p:Configuration=Release", "/m"]),
            ("java", ["-jar", "app.jar"]), ("java", ["-Dserver.port={port}", "-Xmx512m", "-jar", "{copy}/app.jar", "--spring.profiles.active=test"]), ("java", ["-cp", "{copy}/classes;{copy}/lib/*", "Main"]), ("java", ["-XX:+UseG1GC", "-jar", "{copy}/app.jar"]),
            ("ruby", ["{copy}/bin/rails", "server", "-p", "{port}"]), ("ruby", ["-w", "{copy}/app.rb"]), ("ruby", ["-Ilib", "{copy}/app.rb"]), ("perl", ["-Ilib", "{copy}/app.pl"]), ("perl", ["-T", "{copy}/app.pl"]),
            ("julia", ["--project=.", "{copy}/app.jl"]), ("julia", ["-p", "4", "{copy}/app.jl"]), ("Rscript", ["--vanilla", "{copy}/app.R"]),
            ("git", ["-C", "{copy}", "status"]), ("git", ["show", "HEAD@{1}"]), ("git", ["--no-pager", "log", "-n", "5"]),
            ("deno", ["run", "-A", "{copy}/main.ts"]), ("deno", ["run", "--allow-net", "-c", "deno.json", "{copy}/main.ts"]), ("deno", ["run", "-E", "-N", "{copy}/main.ts"]), ("bun", ["run", "{copy}/index.ts"]), ("bun", ["install"]), ("bun", ["test"]),
            ("npm", ["start"]), ("npm", ["ci"]), ("npm", ["install", "--no-audit"]), ("pnpm", ["install", "--frozen-lockfile"]), ("yarn", ["install", "--immutable"]),
            ("go", ["run", "./cmd/server", "-addr", ":{port}"]), ("go", ["build", "-o", "{copy}/bin/app", "./..."]), ("go", ["build", "-ldflags", "-s -w", "./cmd/server"]), ("go", ["test", "./...", "-run", "TestBooking"]), ("go", ["version"]),
            ("cargo", ["run", "--release"]), ("cargo", ["run", "--bin", "server", "--", "--port", "{port}"]), ("cargo", ["test"]), ("pip", ["install", "-r", "requirements.txt"]), ("pip", ["install", "-e", "."]), ("uv", ["sync", "--frozen"]), ("uv", ["run", "{copy}/app.py"]),
            // A program that is on no list is given whatever its profile says, since nothing is known of what it means there.
            ("app", ["--config", "{\"a\":1}"]), ("app", ["--mention", "@team"]), ("app", ["--format", "{0}: {1}"]), ("app", ["--log-format", "%Y%m%d"]), ("app", ["--message", "Please wait.."]), ("app", ["--range", "1..5"]),
            ("app", ["--price", "$(5)"]), ("app", ["--css-class", "sk-spinner-three-bounce-wrapper"]), ("app", ["--dsn", "Server=db;Database=app;Trusted_Connection=True;"]), ("app", ["-e", "x", "-c", "y", "--eval", "z"]),
        };
        foreach (var (program, arguments) in ordinary) Assert.Equal((Line(program, arguments), null), (Line(program, arguments), Problem(program, arguments)?.Why));
    }

    [Fact]
    public void The_rules_of_a_command_are_a_guard_on_what_is_approved_by_mistake_not_containment_a_profile_runs_the_candidates_code()
    {
        // These run whatever the copy says, which is the candidate's: its own file, its build, a script of its package.json, a task. That is what a profile is for,
        // and none is refused. What that code reaches is the session's to contain.
        var runs = new (string Program, string[] Arguments)[]
        {
            ("node", ["{copy}/server.js"]), ("python", ["{copy}/app.py"]), ("dotnet", ["run", "--project", "{copy}/src/App"]), ("dotnet", ["build", "{copy}/App.slnx"]), ("dotnet", ["exec", "{copy}/anything.dll"]),
            ("java", ["-jar", "{copy}/app.jar"]), ("npm", ["run", "dev"]), ("npm", ["run", "anything-the-copy-says"]), ("pnpm", ["run", "dev"]), ("yarn", ["run", "dev"]), ("bun", ["run", "dev"]), ("deno", ["task", "dev"]),
            ("npm", ["install"]), ("go", ["run", "."]), ("cargo", ["run"]), ("node", ["-r", "./anything.js", "{copy}/server.js"]),
        };
        foreach (var (program, arguments) in runs) Assert.Equal((Line(program, arguments), null), (Line(program, arguments), Problem(program, arguments)?.Why));

        // Said where whoever approves a profile, and whoever reads what an identity covers, will read it.
        Assert.Contains(AppPinned.NotCovered, line => line.Contains("a guard on what is approved by mistake, not containment", StringComparison.Ordinal));
        Assert.Contains(AppPinned.NotCovered, line => line.Contains("What the candidate's own code does", StringComparison.Ordinal) && line.Contains("Containment is the session's", StringComparison.Ordinal)
            && line.Contains("where the session has none there is none", StringComparison.Ordinal));
        Assert.Contains(AppPinned.NotCovered, line => line.Contains("For any other program, and for whatever stands after the file, a path is only a text", StringComparison.Ordinal));
        // And what stands after the file is the file's own, whatever it looks like.
        Assert.Null(Problem("node", "{copy}/server.js", "-e", "x", "--require", "C:/elsewhere.js", "--inspect=0.0.0.0"));
        Assert.Null(Problem("dotnet", "{copy}/app.dll", "--open-with", "C:/Windows/explorer.exe"));
        Assert.Null(Problem("some-launcher-nobody-listed", "-c", "anything at all", "C:/elsewhere/x"));
    }

    // ---------------------------------------------------------------- 8: a step added that changes what the application keeps

    [Fact]
    public void A_step_added_after_everything_that_was_approved_is_marked_when_it_changes_what_the_application_keeps_for_each_driver()
    {
        var trusted = Trusted();
        var drivers = new (string Driver, Func<string> First, string Acts, string Looks)[]
        {
            ("http", () => Booking(), """{ "id": "more", "action": "postJson", "path": "/bookings", "body": { "start": "2030-01-16T10:00:00Z", "end": "2030-01-16T11:00:00Z" } }""",
                """{ "id": "more", "action": "getJson", "path": "/bookings", "expect": { "status": 200 } }"""),
            ("browser", () => Page().ToJsonString(), """{ "id": "more", "action": "click", "role": "button", "name": "Book" }""", """{ "id": "more", "action": "observe", "expect": { "visible": [{ "role": "heading", "name": "Bookings" }] } }"""),
            ("desktop", () => Window().ToJsonString(), """{ "id": "more", "action": "invoke", "automationId": "BookingSubmit" }""", """{ "id": "more", "action": "observe", "expect": { "visible": ["BookingList"] } }"""),
        };
        foreach (var (driver, first, acts, looks) in drivers)
        {
            using var place = new Place();
            var store = place.Store();
            var kept = Defined(store, place.Run, first()).Kept;
            (AppPreview Shown, AppOutcome<AppApproved> Silent) Try(string step)
            {
                var node = JsonNode.Parse(first())!.AsObject();
                node["version"] = 2;
                node["steps"]!.AsArray().Add(JsonNode.Parse(step));   // after every step there was
                var asked = Ok(store.Propose(Writer, node.ToJsonString(), "One more step.", kept.Spec.Digest, record: place.Run.Now));
                var shown = Ok(store.Diff(Owner, asked.Id, trusted, place.Run.Now));
                var silent = store.Approve(Owner, asked.Id, shown.Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: false);
                if (silent.Value != null) Ok(store.Abandon(Owner, asked.Id, place.Run.Now));
                Ok(store.Reject(Owner, asked.Id));
                return (shown, silent);
            }

            // It stands before nothing that was approved: it is marked for what it does alone.
            var (changed, unsaid) = Try(acts);
            var added = Assert.Single(changed.Marked);
            Assert.Equal((driver, "steps.more", AppChangeKind.Added, "asks something else", "It changes what the application keeps."), (driver, added.Where, added.Kind, added.Mark, added.Why));
            Assert.Equal((driver, AppRefused.Weakens), (driver, Refused(unsaid)));
            Assert.Contains("steps.more: asks something else", unsaid.Why);
            Assert.Contains("It changes what the application keeps.", unsaid.Why);
            // The control: one that only looks, in the same place, asks more and nothing else.
            var (looked, taken) = Try(looks);
            Assert.Empty(looked.Marked);
            Assert.Equal((driver, 2), (driver, Ok(taken).Kept.Spec.Version));
        }
    }
}
