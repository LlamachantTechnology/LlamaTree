using System.Reflection;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppSpecs;

namespace LlamaTree.Tests;

/// <summary>
/// The scenarios approved for a run's running application, as they are kept: each version whole, never written
/// over and known by its digest, outside the repository and every worktree; changed only by a proposal with a
/// reason that someone other than its writer approves, against the version it was written for; with what a change
/// invalidates said as data, the cases held back kept apart from the disclosed ones, and a required scenario
/// staying required whatever the machine lacks.
/// </summary>
public class EngineeringApplicationSpecStoreTests
{
    private const string Name = "booking.overlap";

    /// <summary>A repository, a worktree and, apart from both, a run's folder in LlamaTree's data folder.</summary>
    private sealed class Place : IDisposable
    {
        private readonly TempFolder temp = new();

        public Place()
        {
            foreach (var folder in new[] { Repo, Worktree, RunFolder }) Directory.CreateDirectory(folder);
        }

        public string Root => temp.Path;
        public string Repo => Path.Combine(temp.Path, "repo");
        public string Worktree => Path.Combine(temp.Path, "repo-eng-1");
        public string RunFolder => Path.Combine(temp.Path, "data", "engineering", "run1");
        public string[] Checkouts => [Repo, Worktree];

        public AppScenarioStore Store(string collection = AppCollection.Disclosed) => new(RunFolder, RunId, collection, Checkouts);

        /// <summary>What the run these scenarios are of has recorded.</summary>
        public RunRecord Run { get; } = new();

        public string Version(string id, int version, string collection = AppCollection.Disclosed) => Path.Combine(RunFolder, AppScenarioStore.FolderName, collection, id, "v" + version);

        public void Dispose() => temp.Dispose();
    }

    /// <summary>The booking scenario's next version, expecting another count.</summary>
    private static string Counting(int count, int version = 2, Action<JsonObject>? more = null) => Booking(n =>
    {
        n["version"] = version;
        n["steps"]![1]!["expect"]!["json"]!["count"] = count;
        more?.Invoke(n);
    });

    private static AppApproved Defined(Place place, string? json = null, AppActor? by = null, string collection = AppCollection.Disclosed) => AppSpecs.Defined(place.Store(collection), place.Run, json, by);

    /// <summary>A change approved in the order it is made in, the approver saying it was shown what asks less.</summary>
    private static AppOutcome<AppApproved> Approve(Place place, AppActor by, AppProposal change, string approval, string stage = AppStage.Implementation, bool weakens = true, AppScenarioStore? store = null) =>
        Approving(store ?? place.Store(change.Collection), place.Run, by, change.Id, approval, Trusted(), stage, weakens);

    private static string Shown(AppScenarioStore store, AppProposal change, AppRunRecord record) => Ok(store.Diff(Owner, change.Id, Trusted(), record)).Identity;

    // ---------------------------------------------------------------- kept whole, by digest

    [Fact]
    public void The_plans_scenario_is_kept_and_read_back_with_the_same_identity()
    {
        using var place = new Place();
        var store = place.Store();

        var approved = Defined(place);

        var kept = approved.Kept;
        Assert.True(kept.Spec.Pinned);
        Assert.Equal((Name, 1, AppAuthorityRole.Owner, "approval-1"), (kept.Spec.Id, kept.Spec.Version, kept.Spec.Authority!.Role, kept.Spec.Authority.Approval));
        // It is the plan's scenario as every ticket's fixtures have it pinned, by digest.
        Assert.Equal(FactFixtures.Spec(FactFixtures.PinnedSpec).Digest, kept.Spec.Digest);
        Assert.Equal(AppPinned.IdentityOf(kept.Spec.Digest, kept.Environment), kept.Identity);
        Assert.Equal((AppCollection.Disclosed, null, AppStage.Planning, true), (kept.Collection, kept.Base, kept.Stage, kept.Required));
        Assert.Equal((Owner.Who, Owner.Who), (kept.ProposedBy, kept.ApprovedBy));
        // What the run is told of it names the same content.
        Assert.Equal((Name, 1, kept.Spec.Digest, true, AppAuthorityRole.Owner, "approval-1"), (approved.Reference.Id, approved.Reference.Version, approved.Reference.Digest, approved.Reference.Required, approved.Reference.Role, approved.Reference.Approval));
        // Everything in a first version is new.
        Assert.All(approved.Changes, c => Assert.Equal(AppChangeKind.Added, c.Kind));
        Assert.Contains(approved.Changes, c => c.Where == "steps.contained");

        // Read back by another window, by anyone the disclosed scenarios are given to: the same scenario, digest for digest.
        foreach (var reader in new[] { Owner, Designer, Writer, Host })
        {
            var again = Ok(place.Store().Read(reader, Name));
            Assert.Equal((kept.Spec.Digest, kept.Environment, kept.Identity, kept.At), (again.Spec.Digest, again.Environment, again.Identity, again.At));
            Assert.Equal(kept.Spec.ToJson().ToJsonString(), again.Spec.ToJson().ToJsonString());
        }
        Assert.Equal(kept.Identity, Assert.Single(Ok(store.Current(Host, place.Run.Now))).Identity);
        Assert.Equal(kept.Identity, Assert.Single(Ok(store.Latest(Writer))).Identity);
        // The file itself is a scenario as every reader of scenarios reads one, pinned and approved.
        var file = FactFixtures.Whole(AppSpec.Read(File.ReadAllText(Path.Combine(place.Version(Name, 1), AppScenarioStore.ScenarioFile))));
        Assert.True(file.Pinned);
        Assert.Equal((kept.Spec.Digest, kept.Spec.Digest), (file.Digest, file.Authority!.Digest));
        // And it is what would be run: held against the trusted profiles as they are now, it is the same thing.
        var use = Ok(store.Use(Host, Name, Trusted(), place.Run.Now));
        Assert.Equal((kept.Identity, kept.Environment, "approval-1"), (use.Identity, use.Environment, use.Spec.Authority!.Approval));
        Assert.Equal(Tool, Ok(Trusted().Launch(use.Spec, new Dictionary<string, string> { ["copy"] = Path.Combine(place.Root, "c"), ["store"] = Path.Combine(place.Root, "s"), ["port"] = "1" })).Executable);
        // Defined again elsewhere from the same text, it is the same identity: nothing of when or where is in it.
        using var elsewhere = new Place();
        Assert.Equal(kept.Identity, Defined(elsewhere).Kept.Identity);
    }

    [Fact]
    public void A_stale_editor_and_an_older_approval_are_rejected_and_no_version_is_ever_written_over()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(place).Kept;
        var bytes = File.ReadAllBytes(Path.Combine(place.Version(Name, 1), AppScenarioStore.ScenarioFile));

        // Two editors read version 1 and each write a change against it.
        var one = Ok(store.Propose(Designer, Counting(2), "The seed is one booking and the adjacent one is kept: two.", first.Spec.Digest));
        var other = Ok(store.Propose(Writer, Counting(3), "I count three.", first.Spec.Digest));
        Assert.Equal((first.Spec.Digest, 2, false), (one.Base, one.Spec.Version, one.Spec.Pinned));
        Assert.Equal(new[] { one.Id, other.Id }.Order(), store.Proposals(Owner).Select(p => p.Id).Order());

        // An approval is of one content: one given for what another change was shown as, for the version before, or for the change's own digest without what it runs with, approves nothing.
        Assert.Equal(AppRefused.ApprovalMismatch, Refused(store.Approve(Owner, one.Id, Shown(store, other, place.Run.Now), "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true)));
        Assert.Equal(AppRefused.ApprovalMismatch, Refused(store.Approve(Owner, one.Id, first.Identity, "approval-1", trusted, place.Run.At(AppStage.Implementation), weakens: true)));
        Assert.Equal(AppRefused.ApprovalMismatch, Refused(store.Approve(Owner, one.Id, one.Digest, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true)));
        Assert.Equal(AppRefused.UnknownProposal, Refused(store.Approve(Owner, new string('0', 32), Shown(store, one, place.Run.Now), "approval-2", trusted, place.Run.At(AppStage.Implementation))));
        Assert.Equal(AppRefused.UnknownProposal, Refused(store.Approve(Owner, "..", Shown(store, one, place.Run.Now), "approval-2", trusted, place.Run.At(AppStage.Implementation))));
        Assert.False(Directory.Exists(place.Version(Name, 2)));

        var second = Ok(Approve(place, Owner, one, "approval-2")).Kept;
        Assert.Equal((2, first.Spec.Digest, one.Reason, Designer.Who, Owner.Who, AppStage.Implementation), (second.Spec.Version, second.Base, second.Reason, second.ProposedBy, second.ApprovedBy, second.Stage));
        Assert.NotEqual(first.Identity, second.Identity);

        // The other editor's change was written against version 1, which is no longer the approved one: at saving, it is refused.
        Assert.Equal(AppRefused.StaleEditor, Refused(Approve(place, Owner, other, "approval-3")));
        Assert.Equal(AppRefused.StaleEditor, Refused(Approve(place, Designer, other, "approval-3")));
        // So is a new change from an editor who still has version 1, or none, before them; and one that isn't the next version.
        Assert.Equal(AppRefused.StaleEditor, Refused(store.Propose(Designer, Counting(4, 3), "Four.", first.Spec.Digest)));
        Assert.Equal(AppRefused.StaleEditor, Refused(store.Propose(Designer, Counting(4, 3), "Four.", null)));
        Assert.Equal(AppRefused.StaleEditor, Refused(store.Propose(Designer, Counting(4, 3), "Four.", second.Identity)));   // the scenario's digest, and no other
        Assert.Equal(AppRefused.StaleVersion, Refused(store.Propose(Designer, Counting(4, 2), "Four.", second.Spec.Digest)));
        Assert.Equal(AppRefused.StaleVersion, Refused(store.Propose(Designer, Counting(4, 4), "Four.", second.Spec.Digest)));
        Assert.Equal(AppRefused.StaleVersion, Refused(store.Propose(Designer, Counting(4, 1), "Four.", second.Spec.Digest)));
        Assert.False(Directory.Exists(place.Version(Name, 3)));

        // Version 1 is as it was written, to the byte, and is still read as itself; the newest is version 2.
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(place.Version(Name, 1), AppScenarioStore.ScenarioFile)));
        Assert.Equal(first.Identity, Ok(store.Read(Owner, Name, 1)).Identity);
        Assert.Equal(second.Identity, Ok(store.Read(Owner, Name)).Identity);
        Assert.Equal(AppRefused.UnknownScenario, Refused(store.Read(Owner, Name, 3)));
        // The approval of version 1 carried onto version 2's content is an approval of something else.
        Assert.NotNull((second.Spec with { Authority = first.Spec.Authority }).Problem);
        // Whoever asked for a change may take it back; a writer takes back nobody else's.
        var third = Ok(store.Propose(Designer, Counting(4, 3), "Four.", second.Spec.Digest));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Reject(Writer, third.Id)));
        Ok(store.Reject(Writer, other.Id));
        Ok(store.Reject(Owner, third.Id));
        Assert.Empty(store.Proposals(Owner));
        Assert.Equal(second.Identity, Ok(store.Read(Owner, Name)).Identity);
    }

    [Fact]
    public async Task Of_two_changes_approved_at_once_in_two_windows_one_is_kept_and_the_other_is_told_it_is_stale()
    {
        using var place = new Place();
        var first = Defined(place).Kept;
        var changes = new[] { Designer, SecondDesigner }.Select((by, i) => Ok(place.Store().Propose(by, Counting(2 + i), "Another count.", first.Spec.Digest))).ToList();
        var shown = changes.Select(c => Shown(place.Store(), c, place.Run.Now)).ToList();
        using var together = new Barrier(2);

        var answers = await Task.WhenAll(changes.Select((change, i) => Task.Run(() =>
        {
            var window = place.Store();
            together.SignalAndWait(TimeSpan.FromSeconds(30));
            return window.Approve(Owner, change.Id, shown[i], "approval-" + (i + 2), Trusted(), place.Run.At(AppStage.Implementation), weakens: true);
        })));

        // One approval of a scenario waits for the run at a time: the other window is told so, and nothing is among the versions yet.
        var given = Assert.Single(answers, a => a.Value != null).Value!;
        Assert.Equal(AppRefused.ApprovalPending, Assert.Single(answers, a => a.Value == null).Code);
        Assert.False(Directory.Exists(place.Version(Name, 2)));
        var kept = Ok(Recording(place.Store(), place.Run, given, Owner)).Kept;
        // Once it is kept, the other change was written against a version that is no longer the approved one.
        var late = changes.Single(c => c.Id != kept.Proposal);
        Assert.Equal(AppRefused.StaleEditor, Refused(place.Store().Approve(Owner, late.Id, shown[changes.IndexOf(late)], "approval-9", Trusted(), place.Run.At(AppStage.Implementation), weakens: true)));
        Assert.Equal((2, kept.Identity), (Ok(place.Store().Read(Owner, Name)).Spec.Version, Ok(place.Store().Read(Owner, Name)).Identity));
        Assert.False(Directory.Exists(place.Version(Name, 3)));
    }

    [Fact]
    public void What_is_kept_and_then_changed_by_hand_is_not_used_and_nothing_earlier_is_used_in_its_place()
    {
        using var place = new Place();
        var store = place.Store();
        var first = Defined(place).Kept;
        var change = Ok(store.Propose(Designer, Counting(2), "Two.", first.Spec.Digest));
        Ok(Approve(place, Owner, change, "approval-2"));
        var (scenario, kept) = (Path.Combine(place.Version(Name, 2), AppScenarioStore.ScenarioFile), Path.Combine(place.Version(Name, 2), AppScenarioStore.KeptFile));
        var (written, envelope) = (File.ReadAllText(scenario), File.ReadAllText(kept));
        Assert.Contains("\"count\": 2", written);

        void Refuses()
        {
            Assert.Equal(AppRefused.ChangedSinceKept, Refused(store.Read(Owner, Name)));
            Assert.Equal(AppRefused.ChangedSinceKept, Refused(store.Current(Host, place.Run.Now)));          // not left out quietly, and version 1 doesn't come back
            Assert.Equal(AppRefused.ChangedSinceKept, Refused(store.Latest(Host)));
            Assert.Equal(AppRefused.ChangedSinceKept, Refused(store.Use(Host, Name, Trusted(), place.Run.Now)));
            Assert.Equal(AppRefused.ChangedSinceKept, Refused(store.Propose(Designer, Counting(5, 3), "Five.", first.Spec.Digest)));
        }

        File.WriteAllText(scenario, written.Replace("\"count\": 2", "\"count\": 1"));          // an expectation eased after it was approved
        Refuses();
        File.WriteAllText(scenario, written.Replace("\"required\": true", "\"required\": false"));
        Refuses();
        File.WriteAllText(scenario, Counting(2));                                               // the same scenario, unpinned and unapproved
        Refuses();
        File.WriteAllText(scenario, written.Replace("\"path\": \"/bookings\"", "\"path\": \"//example.invalid/bookings\""));   // or one its driver would refuse
        Refuses();
        File.WriteAllText(scenario, written);
        File.WriteAllText(kept, envelope.Replace(Ok(store.Read(Owner, Name)).Identity, "sha256:" + new string('0', 64)));
        Refuses();
        File.WriteAllText(kept, envelope.Replace("\"stage\"", "\"note\": \"edited\", \"stage\""));
        Refuses();
        File.Delete(kept);
        Refuses();
        File.WriteAllText(kept, envelope);
        Assert.Equal(2, Ok(store.Read(Owner, Name)).Spec.Version);
    }

    [Fact]
    public void A_scenario_approved_with_one_program_is_not_run_with_another_under_the_same_version()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Defined(place).Kept;
        string No(Action<JsonObject> change) => Refused(store.Use(Host, Name, Trusted(change), place.Run.Now));

        Assert.Equal(kept.Identity, Ok(store.Use(Host, Name, Trusted(), place.Run.Now)).Identity);
        Assert.Equal(AppRefused.EnvironmentChanged, No(c => c["profiles"]![0]!["launch"]!["executable"] = OtherTool));
        Assert.Equal(AppRefused.EnvironmentChanged, No(c => c["profiles"]![0]!["launch"]!["digest"] = "sha256:" + new string('c', 64)));   // the same path with other contents
        Assert.Equal(AppRefused.EnvironmentChanged, No(c => c["profiles"]![0]!["launch"]!["arguments"]!.AsArray().Add("--no-rules")));
        Assert.Equal(AppRefused.EnvironmentChanged, No(c => c["drivers"]![0]!["build"] = "sha256:" + new string('7', 64)));
        Assert.Equal(AppRefused.EnvironmentChanged, No(c => c["fixtures"]![0]!["files"] = new JsonArray(new JsonObject { ["name"] = "seed.json", ["digest"] = "sha256:" + new string('a', 64) })));
        Assert.Equal(AppRefused.UnknownDriver, No(c => c["drivers"]!.AsArray().RemoveAt(0)));
        Assert.Equal(AppRefused.UnknownVersion, No(c => c["profiles"]![0]!["version"] = 2));   // and a newer version is never slipped in under an approval of the older
    }

    // ---------------------------------------------------------------- who may do what

    [Fact]
    public void A_writer_may_propose_a_change_with_a_reason_and_can_accept_nothing()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());

        // A writer defines nothing, and proposes only with a reason.
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Define(Writer, Booking(), "approval-1", trusted, place.Run.At(AppStage.Planning), "The rule needs a scenario.")));
        Assert.Equal(AppRefused.ReasonRequired, Refused(store.Propose(Writer, Booking(), null, null)));
        Assert.Equal(AppRefused.ReasonRequired, Refused(store.Propose(Writer, Booking(), "   ", null)));
        Assert.Equal(AppRefused.ReasonRequired, Refused(store.Propose(Writer, Booking(), new string('a', AppScenarioStore.MaxReason + 1), null)));
        // What it proposes is read as strictly as anything, and says nothing of who approved it.
        Assert.Equal(AppRefused.InspectorExpression, Refused(store.Propose(Writer, Booking(n => n["steps"]![1]!["selector"] = "#count"), "Easier to find.", null)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Propose(Writer, FactFixtures.Text(FactFixtures.PinnedSpec), "It is approved already, see.", null)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Propose(Host, Booking(), "LlamaTree thinks so.", null)));

        var proposed = Ok(store.Propose(Writer, Booking(), "The overlap rule has no scenario yet.", null));
        Assert.Equal((Writer.Who, "The overlap rule has no scenario yet.", null), (proposed.By, proposed.Reason, proposed.Base));
        // Proposed is not approved: nothing is among the approved scenarios, and the writer has no way to put it there.
        Assert.Equal(AppRefused.UnknownScenario, Refused(store.Read(Host, Name)));
        Assert.Empty(Ok(store.Current(Host, place.Run.Now)));
        Assert.Empty(Ok(store.Latest(Host)));
        Assert.False(Directory.Exists(Path.Combine(place.RunFolder, AppScenarioStore.FolderName, AppCollection.Disclosed, Name)));
        // Nor has anyone who is not the owner or a test designer, whoever they say they are: a caller that says it is the person is not the owner, and the lead and a worker nobody knows write.
        foreach (var by in new[] { Writer, Host, Actor(ReferenceActor.Person), Actor(EngineeringScheduler.Lead), Actor("worker:nobody"), Actor(""), AppActor.Of(Team(writing: true), "worker:w1") })
        {
            Assert.Equal((by.Who, AppRefused.NotAllowed), (by.Who, Refused(store.Approve(by, proposed.Id, Shown(store, proposed, place.Run.Now), "approval-1", trusted, place.Run.At(AppStage.Implementation)))));
            Assert.Equal(AppRefused.NotAllowed, Refused(store.Define(by, Page().ToJsonString(), "approval-1", trusted, place.Run.At(AppStage.Planning))));
        }
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Complete(Writer, proposed.Id, place.Run.Now)));
        Assert.Equal(AppRefused.UnknownScenario, Refused(store.Read(Host, Name)));

        // Someone who designs tests approves what the writer proposed, and it is that approval that is kept.
        var first = Ok(Approve(place, Designer, proposed, "approval-1")).Kept;
        Assert.Equal((Writer.Who, Designer.Who, AppAuthorityRole.TestDesigner), (first.ProposedBy, first.ApprovedBy, first.Spec.Authority!.Role));
        Assert.Empty(store.Proposals(Owner));

        // A change by a test designer says why, and is approved by someone else: another designer, or the owner.
        Assert.Equal(AppRefused.ReasonRequired, Refused(store.Propose(Designer, Counting(2), null, first.Spec.Digest)));
        var change = Ok(store.Propose(Designer, Counting(2), "Two are kept once the adjacent one is in.", first.Spec.Digest));
        Assert.Equal(AppRefused.SameReviewer, Refused(Approve(place, Designer, change, "approval-2", AppStage.Planning)));
        Assert.Equal(AppRefused.SameReviewer, Refused(Approve(place, Designer, change, "approval-2")));
        var second = Ok(Approve(place, SecondDesigner, change, "approval-2")).Kept;
        Assert.Equal((Designer.Who, SecondDesigner.Who, AppAuthorityRole.TestDesigner), (second.ProposedBy, second.ApprovedBy, second.Spec.Authority!.Role));
        // The owner's own change is no different.
        var own = Ok(store.Propose(Owner, Counting(3, 3), "Three, after the second adjacent one.", second.Spec.Digest));
        Assert.Equal(AppRefused.SameReviewer, Refused(Approve(place, Owner, own, "approval-3")));
        Assert.Equal(3, Ok(Approve(place, Designer, own, "approval-3")).Kept.Spec.Version);
    }

    [Fact]
    public async Task Scenarios_are_defined_while_the_run_is_planned_and_frozen_once_writing_has_begun()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        await using var run = new EngineeringCoordinator(Journals.NewRun(), Journals.Scheduler(), save: null);
        var side = new Dictionary<string, string>();   // what the run's side keeps of what each approval runs with
        AppRunRecord Recorded() => AppRunRecord.Of(run.Run, side);

        // Who someone is to a run's scenarios is read from the run, by the rule the run approves by.
        Assert.Equal(AppStage.Planning, AppStage.Of(run.Run));
        Assert.Equal((Designer.Who, Host.Who), (AppActor.Of(run.Run, "worker:designer").Who, AppActor.ByHost(run.Run, "a test").Who));
        Assert.NotEqual(AppActorRole.Host, AppActor.Of(run.Run, ReferenceActor.Host).Role);       // nor is LlamaTree itself: that is made by its own scheduler
        Assert.NotEqual(AppActorRole.Owner, AppActor.Of(run.Run, ReferenceActor.Person).Role);   // the owner is made by the person's own controls, never read from a word
        Assert.Equal(AppActorRole.Writer, AppActor.Of(run.Run, EngineeringScheduler.Lead).Role);
        Assert.Equal(AppActorRole.Writer, AppActor.Of(run.Run, "worker:nobody").Role);

        // While the run is planned, the owner or a test designer defines a scenario and that is its approval.
        Assert.Equal(AppStage.Planning, Recorded().Stage);
        var defined = Ok(store.Define(AppActor.Of(run.Run, "worker:designer"), Booking(), "approval-1", trusted, Recorded()));
        var first = defined.Kept;
        Assert.Equal((AppStage.Planning, AppAuthorityRole.TestDesigner), (first.Stage, first.Spec.Authority!.Role));
        // The run is told, by whoever approved; and only then is it among what is approved.
        Assert.Equal(AppRefused.UnknownScenario, Refused(store.Read(Host, Name)));
        Journals.Ok(await run.SendAsync(new ApproveScenario("approve-1", "worker:designer", defined.Revision, defined.Reference)));
        side.Add(defined.Identity.Key, defined.Identity.Value);
        Assert.Equal(first.Identity, Ok(store.Complete(Host, first.Proposal, Recorded())).Identity);
        Assert.Equal(first.Identity, Ok(store.Use(Host, Name, trusted, Recorded())).Identity);

        Journals.Ok(await run.SendAsync(new SubmitPlan("p1", 0, Journals.Plan("a"))));
        Assert.Equal(AppStage.Implementation, AppStage.Of(run.Run));
        Assert.Equal(AppActorRole.Writer, AppActor.Of(run.Run, "worker:" + Journals.Go(run.Run).WorkerId).Role);

        // Once writing has begun, nothing is added on one person's word: it is proposed, and someone else approves it. The stage is the run's own
        // (a go was had at the plan's task), read with its record: nothing the caller says beside it is gone by.
        Assert.Equal(AppStage.Implementation, Recorded().Stage);
        var page = Page().ToJsonString();
#pragma warning disable CS0618
        Assert.Equal(AppRefused.SameReviewer, Refused(store.Define(Owner, page, "approval-2", trusted, AppStage.Planning, Recorded())));
        Assert.Equal(AppRefused.SameReviewer, Refused(store.Define(AppActor.Of(run.Run, "worker:designer"), page, "approval-2", trusted, AppStage.Planning, Recorded())));
#pragma warning restore CS0618
        Assert.Equal(AppRefused.SameReviewer, Refused(store.Define(Owner, page, "approval-2", trusted, Recorded())));
        Assert.Empty(store.Proposals(Owner));
        var added = Ok(store.Propose(Designer, page, "The page says booked when the service refused.", null));
        Assert.Equal(AppRefused.SameReviewer, Refused(store.Approve(AppActor.Of(run.Run, "worker:designer"), added.Id, Shown(store, added, Recorded()), "approval-2", trusted, Recorded())));
        Assert.Equal(AppStage.Implementation, Ok(store.Approve(Owner, added.Id, Shown(store, added, Recorded()), "approval-2", trusted, Recorded())).Kept.Stage);
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Define(Writer, Window().ToJsonString(), "approval-3", trusted, Recorded())));
    }

    [Fact]
    public void The_difference_between_two_versions_is_given_for_showing_and_says_what_asks_less()
    {
        using var place = new Place();
        var store = place.Store();
        var first = Defined(place).Kept;

        var change = Ok(store.Propose(Designer, Counting(2), "Two.", first.Spec.Digest));
        var preview = Ok(store.Diff(Owner, change.Id, Trusted(), place.Run.Now));
        var shown = preview.Changes;
        Assert.Equal((1, "Two.", true, false, 1), (preview.FromVersion, preview.Reason, preview.Weakens, preview.EasesRequired, preview.Spec.ProfileVersion));
        // With the versions it would run with filled in as an approval would, only what was changed differs.
        Assert.Equal(["version", "steps.unchanged.expect"], shown.Select(c => c.Where));
        var expectation = shown.Single(c => c.Where == "steps.unchanged.expect");
        // Another count is accepted where the first was the only one: it asks something else in place of what was asked, and is marked.
        Assert.Equal((AppChangeKind.Changed, """{"json":{"count":1},"status":200}""", """{"json":{"count":2},"status":200}""", true), (expectation.Kind, expectation.Before, expectation.After, expectation.Weakens));
        Assert.Equal(("1", "2"), (shown[0].Before, shown[0].After));
        // What was shown is what approving it gives.
        Assert.Equal(shown, Ok(Approve(place, Owner, change, "approval-2")).Changes);
        Assert.Equal(AppRefused.UnknownProposal, Refused(store.Diff(Owner, change.Id, Trusted(), place.Run.Now)));

        static AppSpec Read(string json) => Ok(AppActions.Read(json));
        // A change that asks less is marked as that, wherever it is.
        var weaker = AppDiff.Between(Read(Booking()), Read(Booking(n =>
        {
            n["required"] = false;
            n["fixture"] = "empty";
            n["steps"]![1]!["expect"]!.AsObject().Remove("json");
            n["steps"]!.AsArray().RemoveAt(0);
            n["steps"]!.AsArray().Add(JsonNode.Parse("""{ "id": "again", "action": "getJson", "path": "/bookings", "expect": { "status": 200 } }"""));
        })));
        Assert.Equal([("required", AppChangeKind.Changed, true), ("fixture", AppChangeKind.Changed, false), ("steps.contained", AppChangeKind.Removed, true), ("steps.unchanged.expect", AppChangeKind.Changed, true), ("steps.again", AppChangeKind.Added, false)],
            weaker.Select(c => (c.Where, c.Kind, c.Weakens)));
        Assert.Equal(("true", "false"), (weaker[0].Before, weaker[0].After));
        Assert.Null(weaker.Single(c => c.Where == "steps.contained").After);
        // Optional made required, and an expectation added, ask more.
        Assert.DoesNotContain(AppDiff.Between(Read(Booking(n => n["required"] = false)), Read(Booking(n => n["steps"]![1]!["expect"]!["headers"] = new JsonObject { ["Content-Type"] = "application/json" }))), c => c.Weakens);
        // The order things are done in is part of it; what is sent, and the action, are each said apart.
        var moved = AppDiff.Between(Read(Booking()), Read(Booking(n => n["steps"] = new JsonArray(n["steps"]![1]!.DeepClone(), n["steps"]![0]!.DeepClone()))));
        Assert.Equal(("steps", AppChangeKind.Moved, """["contained","unchanged"]""", """["unchanged","contained"]"""), (moved.Single().Where, moved.Single().Kind, moved.Single().Before, moved.Single().After));
        Assert.Equal(["steps.contained.given"], AppDiff.Between(Read(Booking()), Read(Booking(n => n["steps"]![0]!["body"]!["end"] = "2030-01-15T12:00:00Z"))).Select(c => c.Where));
        Assert.Empty(AppDiff.Between(Read(Booking()), Read(Booking())));
        // Who approved either is no part of the difference.
        Assert.Empty(AppDiff.Between(first.Spec, first.Spec.Approve(AppAuthorityRole.TestDesigner, "approval-9")));
    }

    [Fact]
    public async Task Approving_a_changed_scenario_says_which_evidence_and_which_decisions_it_leaves_standing_for_nothing()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        await using var run = new EngineeringCoordinator(Journals.NewRun(), Journals.Scheduler(), save: null);
        var side = new Dictionary<string, string>();   // what the run's side keeps of what each approval runs with
        AppRunRecord Recorded() => AppRunRecord.Of(run.Run, side);
        var first = Ok(store.Define(Owner, Booking(), "approval-1", trusted, Recorded()));
        Journals.Ok(await run.SendAsync(new SubmitPlan("p1", 0, Journals.Plan("a"))));
        var commit = FactFixtures.Evidence().Commit;

        // New to the run, it invalidates nothing; nor does the same content approved again.
        Assert.False(AppInvalidation.Of(run.Run, first.Kept.Spec).Any);
        Journals.Ok(await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, first.Revision, first.Reference)));
        side.Add(first.Identity.Key, first.Identity.Value);
        Ok(store.Complete(Host, first.Kept.Proposal, Recorded()));
        var go = Journals.Go(run.Run);
        Journals.Ok(await run.SendAsync(new RecordAppEvidence("seen-1", ReferenceActor.Host, run.Run.PlanRevision, go.AttemptId, [Journals.Evidence(run.Run)])));
        Assert.Empty(EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, commit));
        var same = AppInvalidation.Of(run.Run, first.Kept.Spec);
        Assert.Equal((false, 0, 0, null), (same.Any, same.Evidence.Count, same.Superseded.Count, same.Why));

        var change = Ok(store.Propose(Designer, Counting(2), "Two are kept.", first.Kept.Spec.Digest));
        var second = Ok(store.Approve(Owner, change.Id, Shown(store, change, Recorded()), "approval-2", trusted, Recorded(), weakens: true));

        var invalid = AppInvalidation.Of(run.Run, second.Kept.Spec);
        Assert.True(invalid.Any);
        Assert.Equal((Name, 1, first.Kept.Spec.Digest, 2, second.Kept.Spec.Digest), (invalid.Scenario, invalid.From!.Version, invalid.From.Digest, invalid.ToVersion, invalid.ToDigest));
        Assert.Equal("app-evidence-1", Assert.Single(invalid.Evidence).EvidenceId);
        Assert.Equal([go.AttemptId], invalid.Attempts);
        Assert.Empty(invalid.Landings);
        Assert.Equal([first.Kept.Spec.Digest], invalid.Superseded);          // a decision made on that digest is not one on the new
        Assert.Equal((true, true), (invalid.RequiredBefore, invalid.RequiredAfter));
        Assert.Contains("version 1", invalid.Why);
        // Working it out changes nothing: the evidence is kept, as history, and the run is still held to version 1.
        Assert.Single(run.Run.References!.Evidence);
        Assert.Equal(1, Assert.Single(EngineeringReferences.Approved(run.Run)).Version);

        // Once the run takes the new version, what was seen of the old one shows nothing of it: it is missing again.
        Journals.Ok(await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, second.Revision, second.Reference)));
        side.Add(second.Identity.Key, second.Identity.Value);
        Ok(store.Complete(Host, second.Kept.Proposal, Recorded()));
        Assert.Equal([Name], EngineeringReferences.Missing(run.Run, CheckPurpose.Candidate, commit).Select(s => s.Id));
        Assert.Single(run.Run.References.Evidence);
        Assert.False(AppInvalidation.Of(run.Run, second.Kept.Spec).Any);

        // Required made advisory is the person's alone to approve; it is said in what it invalidates and marked in what is shown.
        var eased = Ok(store.Propose(Designer, Counting(2, 3, n => n["required"] = false), "Hold the result to the page instead.", second.Kept.Spec.Digest));
        var third = Ok(store.Approve(Owner, eased.Id, Shown(store, eased, Recorded()), "approval-3", trusted, Recorded(), weakens: true));
        Assert.Contains(third.Changes, c => c is { Where: "required", Weakens: true });
        var weaker = AppInvalidation.Of(run.Run, third.Kept.Spec);
        Assert.Equal((true, false, 2), (weaker.RequiredBefore, weaker.RequiredAfter, weaker.From!.Version));
        Assert.Equal([first.Kept.Spec.Digest, second.Kept.Spec.Digest], weaker.Superseded);
        Assert.Single(weaker.Evidence);
        Assert.Contains("only be warned", weaker.Why);
    }

    // ---------------------------------------------------------------- where it is kept, and for whom

    [Fact]
    public void Scenarios_are_never_kept_inside_the_repository_or_a_worktree()
    {
        using var place = new Place();
        var link = Path.Combine(place.Root, "elsewhere");
        if (OperatingSystem.IsWindows()) FileSystemFixtures.Junction(link, place.Worktree);
        else Directory.CreateSymbolicLink(link, place.Worktree);
        try
        {
            var inside = new List<string> { Path.Combine(place.Repo, ".llamatree", "run1"), place.Repo, Path.Combine(place.Worktree, "data", "run1"), Path.Combine(link, "data", "run1") };
            if (OperatingSystem.IsWindows()) inside.Add(@"\\.\" + Path.Combine(place.Repo, ".llamatree", "run1"));
            foreach (var folder in inside)
                foreach (var collection in AppCollection.All)
                {
                    var store = new AppScenarioStore(folder, RunId, collection, place.Checkouts);
                    Assert.Equal((folder, AppRefused.Misplaced), (folder, Refused(store.Define(Owner, Booking(), "approval-1", Trusted(), place.Run.At(AppStage.Planning)))));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Propose(Writer, Booking(), "A reason.", null)));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Approve(Owner, new string('0', 32), "sha256:" + new string('0', 64), "approval-1", Trusted(), place.Run.At(AppStage.Planning))));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Read(Host, Name)));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Current(Host, AppRunRecord.None)));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Latest(Host)));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Use(Host, Name, Trusted(), AppRunRecord.None)));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Reject(Owner, new string('0', 32))));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Complete(Host, new string('0', 32), AppRunRecord.None)));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Abandon(Host, new string('0', 32), place.Run.Now)));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Reconcile(Host, AppRunRecord.None)));
                    Assert.Equal(AppRefused.Misplaced, Refused(store.Clear(Owner)));
                    Assert.Empty(store.Proposals(Owner));
                }
            // Nothing was made in either: not a folder, not a lock.
            Assert.Empty(Directory.GetFileSystemEntries(place.Repo));
            Assert.Empty(Directory.GetFileSystemEntries(place.Worktree));
            // Scenarios a writer's worktree carries are not read as approved, whatever they say.
            using (var planted = new Place())
            {
                Defined(planted);
                var copied = Path.Combine(place.Worktree, "run1");
                CopyTree(planted.RunFolder, copied);
                Assert.True(File.Exists(Path.Combine(copied, AppScenarioStore.FolderName, AppCollection.Disclosed, Name, "v1", AppScenarioStore.ScenarioFile)));
                Assert.Equal(AppRefused.Misplaced, Refused(new AppScenarioStore(copied, RunId, AppCollection.Disclosed, place.Checkouts).Read(Host, Name)));
                Directory.Delete(copied, recursive: true);
            }
            // A folder beside the repository, its name beginning the same, is not inside it.
            AppSpecs.Defined(new AppScenarioStore(Path.Combine(place.Root, "repo-data", "run1"), RunId, AppCollection.Disclosed, place.Checkouts), new RunRecord());
            Defined(place);
        }
        finally { Directory.Delete(link); }
    }

    private static void CopyTree(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    [Fact]
    public void Cases_held_back_are_kept_apart_from_the_disclosed_scenarios_and_are_not_given_to_whoever_writes()
    {
        using var place = new Place();
        var (open, held, trusted) = (place.Store(), place.Store(AppCollection.Withheld), Trusted());
        var same = Booking(n =>
        {
            n["id"] = "held.booking.same";
            n["steps"]![0]!["id"] = "same";
            n["steps"]![0]!["body"] = new JsonObject { ["start"] = "2030-01-15T09:00:00Z", ["end"] = "2030-01-15T12:00:00Z" };
        });
        Defined(place);
        var qa = Defined(place, same, Designer, AppCollection.Withheld).Kept;
        var approved = place.Run.Now;
        Assert.Equal((AppCollection.Withheld, AppCollection.Disclosed), (qa.Collection, Ok(open.Read(Writer, Name)).Collection));

        // Two collections, each in a place of its own.
        Assert.True(Directory.Exists(place.Version("held.booking.same", 1, AppCollection.Withheld)));
        Assert.False(Directory.Exists(Path.Combine(place.RunFolder, AppScenarioStore.FolderName, AppCollection.Disclosed, "held.booking.same")));
        Assert.Equal(AppRefused.UnknownScenario, Refused(open.Read(Owner, "held.booking.same")));
        Assert.Equal(AppRefused.UnknownScenario, Refused(held.Read(Owner, Name)));

        // Whoever writes the change is given the disclosed ones, and nothing of the others: not one, not the list, not what is proposed, not a way to propose against them.
        Assert.Equal([Name], Ok(open.Current(Writer, approved)).Select(k => k.Spec.Id));       // each collection answers for its own, from the one record
        Assert.Equal([Name], Ok(open.Latest(Writer)).Select(k => k.Spec.Id));
        Assert.Equal(AppRefused.Withheld, Refused(held.Read(Writer, "held.booking.same")));
        Assert.Equal(AppRefused.Withheld, Refused(held.Read(Writer, "held.booking.nothing")));   // nor whether there is one of that name
        Assert.Equal(AppRefused.Withheld, Refused(held.Current(Writer, approved)));
        Assert.Equal(AppRefused.Withheld, Refused(held.Latest(Writer)));
        Assert.Equal(AppRefused.Withheld, Refused(held.Use(Writer, "held.booking.same", trusted, approved)));
        Assert.Equal(AppRefused.Withheld, Refused(held.Propose(Writer, Counting(2), "Let me see it.", qa.Spec.Digest)));
        var waiting = Ok(held.Propose(Owner, Booking(n => n["id"] = "held.booking.invalid"), null, null));
        Assert.Empty(held.Proposals(Writer));
        Assert.Equal(AppRefused.Withheld, Refused(held.Diff(Writer, waiting.Id, trusted, place.Run.Now)));
        Assert.Equal(AppRefused.Withheld, Refused(held.Reject(Writer, waiting.Id)));
        Assert.Equal(AppRefused.Withheld, Refused(held.Approve(Writer, waiting.Id, waiting.Digest, "approval-2", trusted, place.Run.At(AppStage.Planning))));
        Assert.Equal(AppRefused.Withheld, Refused(held.Complete(Writer, waiting.Id, approved)));
        Assert.Equal(AppRefused.Withheld, Refused(held.Abandon(Writer, waiting.Id, place.Run.Now)));
        Assert.Equal(AppRefused.Withheld, Refused(held.Reconcile(Writer, approved)));
        Assert.Equal(AppRefused.Withheld, Refused(held.Clear(Writer)));
        // The owner, a test designer and LlamaTree itself, which runs them, read both.
        foreach (var reader in new[] { Owner, Designer, Host })
        {
            Assert.Equal(qa.Identity, Ok(held.Read(reader, "held.booking.same")).Identity);
            Assert.Equal(["held.booking.same"], Ok(held.Current(reader, approved)).Select(k => k.Spec.Id));
            Assert.Single(held.Proposals(reader));
        }
        Assert.Equal([(AppCollection.Disclosed, true), (AppCollection.Withheld, false)], AppCollection.All.Select(c => (c, AppCollection.MayRead(c, AppActorRole.Writer))));
        Assert.All(new[] { AppActorRole.Owner, AppActorRole.TestDesigner, AppActorRole.Host }, role => Assert.True(AppCollection.MayRead(AppCollection.Withheld, role)));
        Assert.False(AppCollection.MayRead(AppCollection.Withheld, "lead"));
        Assert.False(AppCollection.MayRead("public", AppActorRole.Owner));

        // A scenario is in one collection, and which is said by its name: a held-back case can't be disclosed under its name, nor a disclosed one held back under its own.
        Assert.Equal(FactProblem.Invalid, Refused(open.Propose(Owner, same, null, null)));
        Assert.Equal(FactProblem.Invalid, Refused(held.Propose(Designer, Booking(), null, null)));
        Assert.Equal(FactProblem.Invalid, Refused(new AppScenarioStore(place.RunFolder, RunId, "public", place.Checkouts).Read(Owner, Name)));
    }

    [Fact]
    public void A_scenario_is_known_by_its_exact_name()
    {
        using var place = new Place();
        var store = place.Store();
        Defined(place);

        foreach (var name in new[] { "BOOKING.OVERLAP", "Booking.overlap", "booking.overla", "booking.overlap.", "booking", "../booking.overlap", "_proposals", "" })
            Assert.Equal((name, AppRefused.UnknownScenario), (name, Refused(store.Read(Owner, name))));
        // A name some systems can't keep apart from another's is not kept beside it.
        Assert.Equal(AppRefused.NameCollision, Refused(store.Propose(Owner, Booking(n => n["id"] = "Booking.Overlap"), null, null)));
        // Nor is one a system keeps for something else, in either collection.
        foreach (var name in new[] { "nul", "CON", "aux.cases", "com1", "booking." })
            Assert.Equal((name, FactProblem.Invalid), (name, Refused(store.Propose(Owner, Booking(n => n["id"] = name), null, null))));
        foreach (var name in new[] { "held.nul", "held.CON.cases", "held.", "held.booking." })
            Assert.Equal((name, FactProblem.Invalid), (name, Refused(place.Store(AppCollection.Withheld).Propose(Owner, Booking(n => n["id"] = name), null, null))));
        Assert.Equal([Name], Ok(store.Latest(Owner)).Select(k => k.Spec.Id));
    }

    // ---------------------------------------------------------------- what it is never taken for

    [Fact]
    public void Which_example_a_scenario_explains_is_a_note_and_never_a_report_that_the_example_held()
    {
        using var place = new Place();
        var store = place.Store();
        string[] examples = ["a booking inside another is refused", "an adjacent booking is accepted"];

        // It names one of the run's own examples exactly, or nothing.
        Assert.Equal(AppRefused.UnknownExample, Refused(store.Propose(Owner, Booking(), null, null, "A booking inside another is refused", examples)));
        Assert.Equal(AppRefused.UnknownExample, Refused(store.Propose(Owner, Booking(), null, null, examples[0])));
        var kept = AppSpecs.Defined(store, place.Run, example: examples[0], examples: examples).Kept;
        Assert.Equal(examples[0], kept.Example);
        Assert.Equal(examples[0], Ok(store.Read(Writer, Name)).Example);

        // It is no part of what was approved: the same scenario with no note is the same scenario.
        using var elsewhere = new Place();
        var plain = Defined(elsewhere).Kept;
        Assert.Null(plain.Example);
        Assert.Equal((plain.Spec.Digest, plain.Identity), (kept.Spec.Digest, kept.Identity));

        // And nothing made here is, holds or returns a report or a tally of the examples: there is no way from a scenario to "the example held".
        var reports = new[] { typeof(ExampleReport), typeof(BehaviourEvidence), typeof(ExampleTally), typeof(BehaviourVerdict), typeof(AcceptanceSet), typeof(AcceptanceExample) };
        bool Reports(Type? t) => t != null && (reports.Contains(t) || t.IsArray && Reports(t.GetElementType()) || t.IsGenericType && t.GetGenericArguments().Any(Reports));
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var made = typeof(AppScenarioStore).Assembly.GetTypes().Where(t => t.Namespace == typeof(AppScenarioStore).Namespace).ToList();
        Assert.Contains(typeof(AppKept), made);
        foreach (var type in made)
        {
            Assert.DoesNotContain(type.GetMethods(all), m => Reports(m.ReturnType) || m.GetParameters().Any(p => Reports(p.ParameterType)));
            Assert.DoesNotContain(type.GetFields(all), f => Reports(f.FieldType));
            Assert.DoesNotContain(type.GetConstructors(all), c => c.GetParameters().Any(p => Reports(p.ParameterType)));
        }
    }

    [Fact]
    public void A_required_scenario_whose_driver_this_machine_lacks_is_unavailable_and_stays_required()
    {
        using var place = new Place();
        var store = place.Store();
        Defined(place);
        AppSpecs.Defined(store, place.Run, Page().ToJsonString(), approval: "approval-2");
        var advisory = Page();
        advisory["id"] = "booking.page.advisory";
        advisory["required"] = false;
        AppSpecs.Defined(store, place.Run, advisory.ToJsonString(), approval: "approval-3");
        var approved = Ok(store.Current(Host, place.Run.Now)).Select(k => k.Spec).ToList();
        var before = approved.Select(s => (s.Id, s.Required, s.Digest)).ToList();

        // This machine has the HTTP driver and no browser.
        var here = AppRequirement.Of(approved, new Dictionary<string, int> { ["http"] = 1 });

        Assert.Equal([(Name, true, AppAvailable.Available, false), ("booking.page", true, AppAvailable.Unavailable, true), ("booking.page.advisory", false, AppAvailable.Unavailable, false)],
            here.Select(r => (r.Scenario, r.Required, r.State, r.Blocks)));
        var page = here.Single(r => r.Scenario == "booking.page");
        Assert.Contains("not optional", page.Why);
        Assert.Equal(approved.Single(s => s.Id == "booking.page").Digest, page.Digest);
        Assert.Null(here[0].Why);
        // The driver in another version than the one approved with is not that driver.
        Assert.Equal([AppAvailable.Unavailable, AppAvailable.Available, AppAvailable.Available], AppRequirement.Of(approved, new Dictionary<string, int> { ["http"] = 2, ["browser"] = 1 }).Select(r => r.State));
        Assert.All(AppRequirement.Of(approved, new Dictionary<string, int>()), r => Assert.Equal(AppAvailable.Unavailable, r.State));
        // Nothing about the machine changed what was approved: it is required as it was, under the digest it had.
        Assert.Equal(before, Ok(store.Current(Host, place.Run.Now)).Select(k => (k.Spec.Id, k.Spec.Required, k.Spec.Digest)));
        // Whether it is required is part of what was approved, and changes only as anything approved does.
        var eased = Page();
        eased["version"] = 2;
        eased["required"] = false;
        var current = Ok(store.Read(Owner, "booking.page")).Spec.Digest;
        var proposed = Ok(store.Propose(Owner, eased.ToJsonString(), "No browser on the build machine.", current));
        Assert.Equal(AppRefused.SameReviewer, Refused(Approve(place, Owner, proposed, "approval-4")));
        Assert.Contains(Ok(store.Diff(Designer, proposed.Id, Trusted(), place.Run.Now)).Changes, c => c is { Where: "required", Weakens: true });
        Assert.True(Ok(store.Diff(Designer, proposed.Id, Trusted(), place.Run.Now)).EasesRequired);
        Assert.True(Ok(store.Read(Host, "booking.page")).Required);
    }
}
