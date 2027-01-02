using System.Text.Json;
using Xunit.Abstractions;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppSpecs;

namespace LlamaTree.Tests;

/// <summary>
/// What a review of the approved scenarios found, each as the case that showed it: a store whose files someone else
/// wrote or took away, an approval of something other than what was shown, a scenario asked less of without the
/// owner or without it being said, a held-back case's name told to whoever writes, a shell reached past the list
/// of shells, a captured value put into a path, paths that hid where they led, a store reached by another
/// spelling, a count nothing could hold, and a writer who fills what is waiting.
/// </summary>
public class EngineeringApplicationSpecReviewTests(ITestOutputHelper output)
{
    private const string Name = "booking.overlap";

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
        public RunRecord Run { get; } = new();

        public AppScenarioStore Store(string collection = AppCollection.Disclosed) => new(RunFolder, RunId, collection, Checkouts);

        public string Scenarios(string collection = AppCollection.Disclosed) => Path.Combine(RunFolder, AppScenarioStore.FolderName, collection);

        public string Version(string id, int version, string collection = AppCollection.Disclosed) => Path.Combine(Scenarios(collection), id, "v" + version);

        public void Dispose() => temp.Dispose();
    }

    private static string Counting(int count, int version = 2, Action<JsonObject>? more = null) => Booking(n =>
    {
        n["version"] = version;
        n["steps"]![1]!["expect"]!["json"]!["count"] = count;
        more?.Invoke(n);
    });

    /// <summary>An identity nothing was ever shown under.</summary>
    private static readonly string Nothing = "sha256:" + new string('0', 64);

    private static string Shown(AppScenarioStore store, AppProposal change, AppRunRecord record, AppTrusted? trusted = null) => Ok(store.Diff(Owner, change.Id, trusted ?? Trusted(), record)).Identity;

    /// <summary>Versions 1 and 2 of the booking scenario, approved by the owner, recorded by the run and kept.</summary>
    private static (AppKept First, AppKept Second) Two(Place place)
    {
        var store = place.Store();
        var first = Defined(store, place.Run).Kept;
        var change = Ok(store.Propose(Designer, Counting(2), "Two are kept.", first.Spec.Digest));
        return (first, Ok(Approving(store, place.Run, Owner, change.Id, "approval-2", Trusted(), AppStage.Implementation, weakens: true)).Kept);
    }

    /// <summary>A version folder made by hand, as code running under the same account could make one: a scenario approved with the public <see cref="AppSpec.Approve"/>, and what is kept with it written to match.</summary>
    private static void Forge(Place place, AppKept from, int version, Func<AppSpec, AppSpec> change, AppWho approvedBy, string? @base, string approval = "approval-forged")
    {
        var spec = change(from.Spec with { Version = version, Authority = null }).Approve(approvedBy.Role, approval);
        var folder = place.Version(spec.Id, version);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, AppScenarioStore.ScenarioFile), spec.ToJson().ToJsonString());
        File.WriteAllText(Path.Combine(folder, AppScenarioStore.KeptFile), new JsonObject
        {
            ["schema"] = 1, ["collection"] = AppCollection.Disclosed, ["scenario"] = spec.Id, ["version"] = version, ["digest"] = spec.Digest, ["environment"] = from.Environment,
            ["identity"] = AppPinned.IdentityOf(spec.Digest, from.Environment), ["base"] = @base, ["reason"] = "It was always so.", ["proposal"] = new string('f', 32),
            ["proposedBy"] = new JsonObject { ["role"] = approvedBy.Role, ["id"] = approvedBy.Id }, ["approvedBy"] = new JsonObject { ["role"] = approvedBy.Role, ["id"] = approvedBy.Id },
            ["stage"] = AppStage.Planning, ["approvedAt"] = "2030-01-15T08:05:00.0000000Z", ["example"] = null, ["weakens"] = new JsonArray(), ["revision"] = 0,
        }.ToJsonString());
    }

    // ================================================================ 1. the run's record is the authority, not the folder

    [Fact]
    public void A_newest_version_taken_away_does_not_bring_the_one_before_it_back_and_the_person_approves_what_follows_it()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var (first, second) = Two(place);
        Assert.Equal(second.Identity, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Identity);

        Directory.Delete(place.Version(Name, 2), recursive: true);

        // The folder alone can't tell that anything is gone: it reads as a scenario at version 1. The run's record can.
        Assert.Equal(1, Ok(store.Read(Owner, Name)).Spec.Version);
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, trusted, place.Run.Now)));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Current(Host, place.Run.Now)));
        // And nothing else becomes version 2: a change written against version 1 is neither shown nor approved, because the run holds version 2.
        var other = Ok(store.Propose(Designer, Counting(7), "Seven, then.", first.Spec.Digest));
        Assert.Equal(AppRefused.StaleEditor, Refused(store.Diff(Owner, other.Id, trusted, place.Run.Now)));
        Assert.Equal(AppRefused.StaleEditor, Refused(store.Approve(Owner, other.Id, Nothing, "approval-3", trusted, place.Run.At(AppStage.Implementation), weakens: true)));
        Assert.False(Directory.Exists(place.Version(Name, 2)));
        Ok(store.Reject(Owner, other.Id));
        // Brought back in step, what the run approved is said to be missing: it stays required, and nothing was destroyed to say so.
        var reconciled = Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Equal([(Name, 2, second.Spec.Digest, true)], reconciled.Missing.Select(m => (m.Id, m.Version, m.Digest, m.Required)));
        Assert.Equal((0, 0, 0, 0), (reconciled.Completed.Count, reconciled.Dropped.Count, reconciled.SetAside.Count, reconciled.Restored.Count));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, trusted, place.Run.Now)));

        // That is not the end of it. The next version is written against the one the run recorded, though the store lost it …
        Assert.Equal(AppRefused.StaleEditor, Refused(store.Propose(Designer, Counting(2, 3), "Version 2 was lost.", second.Spec.Digest)));   // by the folder alone it follows version 1
        var next = Ok(store.Propose(Designer, Counting(2, 3), "Version 2 was lost; two are kept, as it said.", second.Spec.Digest, record: place.Run.Now));
        // … and is shown whole, as asking less, because nothing can be shown of how it differs from what is gone: the person's alone to approve, knowing it.
        var shown = Ok(store.Diff(Owner, next.Id, trusted, place.Run.Now));
        Assert.Equal((true, true, 2), (shown.BaselineGone, shown.Weakens, shown.FromVersion));
        Assert.Contains(second.Spec.Digest, shown.Changes.Single(c => c.Where == AppPreview.Gone).Before);
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Approve(SecondDesigner, next.Id, shown.Identity, "approval-3", trusted, place.Run.At(AppStage.Implementation), weakens: true)));
        Assert.Equal(AppRefused.Weakens, Refused(store.Approve(Owner, next.Id, shown.Identity, "approval-3", trusted, place.Run.At(AppStage.Implementation))));
        var third = Ok(Approving(store, place.Run, Owner, next.Id, "approval-3", trusted, AppStage.Implementation, weakens: true)).Kept;
        Assert.Contains(AppPreview.Gone, third.Weakens);
        // The run holds version 3 and so does the store; version 2 is marked as gone where it was, and version 1 is still read.
        Assert.Equal((3, third.Identity), (Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Identity));
        Assert.Equal([Name], Ok(store.Current(Host, place.Run.Now)).Select(k => k.Spec.Id));
        Assert.Equal((3, 1), (Ok(store.Read(Owner, Name)).Spec.Version, Ok(store.Read(Owner, Name, 1)).Spec.Version));
        Assert.Equal(AppRefused.UnknownScenario, Refused(store.Read(Owner, Name, 2)));
        Assert.Equal([AppScenarioStore.GoneFile], Directory.GetFileSystemEntries(place.Version(Name, 2)).Select(e => Path.GetFileName(e)!));
        var after = Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Equal((0, 0, 0, 0, 0), (after.Completed.Count, after.Dropped.Count, after.SetAside.Count, after.Restored.Count, after.Missing.Count));
        // A mark that says another digest than the version after it follows is no mark.
        File.WriteAllText(Path.Combine(place.Version(Name, 2), AppScenarioStore.GoneFile), File.ReadAllText(Path.Combine(place.Version(Name, 2), AppScenarioStore.GoneFile)).Replace(second.Spec.Digest, first.Spec.Digest));
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(store.Use(Host, Name, trusted, place.Run.Now)));
    }

    [Fact]
    public void A_version_put_in_place_of_the_one_the_run_approved_is_never_what_a_change_is_shown_or_approved_against()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;                       // one booking is kept; the run recorded it
        AppSpec Seven(int version) => Ok(trusted.Pin(Ok(AppActions.Read(Counting(7, version))))).Spec;

        // Version 1 is replaced by one that is whole in itself, says the same approval by the same person, and expects seven.
        Directory.Delete(place.Version(Name, 1), recursive: true);
        Forge(place, first, 1, _ => Seven(1), Owner.Who, null, "approval-1");
        var forged = Ok(store.Read(Owner, Name));                          // the folder alone can't know
        Assert.NotEqual(first.Spec.Digest, forged.Spec.Digest);
        // A change to seven, written against it, would differ from it in nothing that asks less. It is never shown so, and never approved so.
        var change = Ok(store.Propose(Writer, Counting(7), "Seven are kept.", forged.Spec.Digest));
        Assert.Empty(AppDiff.Between(forged.Spec, Seven(2)).Where(c => c.Weakens));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Diff(Owner, change.Id, trusted, place.Run.Now)));
        foreach (var weakens in new[] { false, true })
            Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Approve(Owner, change.Id, Nothing, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens)));
        Assert.Null(Assert.Single(store.Proposals(Owner)).Approving);
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Propose(Writer, Counting(7), "Seven are kept.", forged.Spec.Digest, record: place.Run.Now)));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, trusted, place.Run.Now)));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Current(Host, place.Run.Now)));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Define(Owner, Counting(7, 1), "approval-9", trusted, place.Run.At(AppStage.Planning))));
        // Written against what the run recorded instead, it is not shown against the forged version either.
        Ok(store.Clear(Owner));
        Assert.Equal(AppRefused.StaleEditor, Refused(store.Propose(Writer, Counting(7), "Seven are kept.", first.Spec.Digest)));
        // Set aside, it is out of the way; the run's version is missing, and the change that follows it is shown whole and as asking less.
        var reconciled = Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Equal(((Name, 1), Name), (reconciled.SetAside.Select(s => (s.Scenario, s.Version)).Single(), reconciled.Missing.Single().Id));
        var honest = Ok(store.Propose(Writer, Counting(7), "Seven are kept.", first.Spec.Digest, record: place.Run.Now));
        Assert.True(Ok(store.Diff(Owner, honest.Id, trusted, place.Run.Now)).Weakens);
    }

    [Fact]
    public void An_earlier_version_put_in_place_of_the_one_the_run_approved_is_refused_and_nothing_is_kept_on_top_of_it()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var (first, second) = Two(place);
        var seven = Ok(trusted.Pin(Ok(AppActions.Read(Counting(7, 1))))).Spec;
        void Replace()
        {
            // Version 1 replaced, and what is kept with version 2 rewritten to say it follows that: the two fit one another.
            Directory.Delete(place.Version(Name, 1), recursive: true);
            Forge(place, first, 1, _ => seven, Owner.Who, null, "approval-1");
            var kept = Path.Combine(place.Version(Name, 2), AppScenarioStore.KeptFile);
            if (File.Exists(kept)) File.WriteAllText(kept, File.ReadAllText(kept).Replace(first.Spec.Digest, seven.Digest));
        }

        Replace();
        Assert.Equal(2, Ok(store.Read(Owner, Name)).Spec.Version);        // the folder is whole in itself
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, trusted, place.Run.Now)));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Current(Host, place.Run.Now)));
        var change = Ok(store.Propose(Designer, Counting(3, 3), "Three.", second.Spec.Digest));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Diff(Owner, change.Id, trusted, place.Run.Now)));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Approve(Owner, change.Id, Nothing, "approval-3", trusted, place.Run.At(AppStage.Implementation), weakens: true)));
        // Brought back in step: the forged first version is set aside, its place is unmarked and unread, and version 2 is what the run recorded still.
        var reconciled = Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Equal([(Name, 2), (Name, 1)], reconciled.SetAside.Select(s => (s.Scenario, s.Version)));   // and version 2 with it: it says it follows something the run never recorded

        // The same done between an approval and its keeping: the approval was shown against the true version, the run recorded it, and it is not kept on top of the forged one.
        using var other = new Place();
        store = other.Store();
        first = Defined(store, other.Run).Kept;
        var two = Ok(store.Propose(Designer, Counting(2), "Two are kept.", first.Spec.Digest));
        var given = Ok(store.Approve(Owner, two.Id, Ok(store.Diff(Owner, two.Id, trusted, other.Run.Now)).Identity, "approval-2", trusted, other.Run.At(AppStage.Implementation), weakens: true));
        Directory.Delete(other.Version(Name, 1), recursive: true);
        Forge(other, first, 1, _ => seven, Owner.Who, null, "approval-1");
        other.Run.Take(given, Owner);
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Complete(Host, two.Id, other.Run.Now)));
        Assert.False(Directory.Exists(other.Version(Name, 2)));
        // Brought back in step, the forged version goes, and what the run recorded is kept, with the place of the lost first version marked.
        var after = Ok(store.Reconcile(Host, other.Run.Now));
        Assert.Equal(((Name, 1), given.Kept.Identity, 0), (after.SetAside.Select(s => (s.Scenario, s.Version)).Single(), after.Completed.Single().Identity, after.Missing.Count));
        Assert.Equal(given.Kept.Identity, Ok(store.Use(Host, Name, trusted, other.Run.Now)).Identity);
    }

    [Fact]
    public void What_a_scenario_runs_with_is_said_by_the_runs_side_of_the_record_and_never_by_the_stores_files_alone()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        Assert.Equal(first.Identity, place.Run.Now.Identity(place.Run.Approved.Single()));

        // The profile is changed in place: what would be started is no longer what was approved, and that is said.
        var changed = Trusted(c => c["profiles"]![0]!["launch"]!["arguments"]!.AsArray().Add("--no-rules"));
        Assert.Equal(AppRefused.EnvironmentChanged, Refused(store.Use(Host, Name, changed, place.Run.Now)));
        // Then what is kept beside the scenario is rewritten to say it was approved with the changed profile all along.
        var now = Ok(changed.Pin(first.Spec));
        Assert.NotEqual(first.Identity, now.Identity);
        var kept = Path.Combine(place.Version(Name, 1), AppScenarioStore.KeptFile);
        var honest = File.ReadAllText(kept);
        File.WriteAllText(kept, honest.Replace(first.Environment, now.Environment).Replace(first.Identity, now.Identity));
        Assert.Equal(now.Identity, Ok(store.Read(Owner, Name)).Identity);                     // whole in itself
        // The run's side says what it was approved with, and the file is not asked.
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, changed, place.Run.Now)));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, trusted, place.Run.Now)));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Current(Host, place.Run.Now)));
        var reconciled = Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Equal(((Name, 1), Name), (reconciled.SetAside.Select(s => (s.Scenario, s.Version)).Single(), reconciled.Missing.Single().Id));

        // A run's record that says nothing of what a scenario was approved to run with (a reference as it is today, alone) runs nothing: the files are never what decides.
        using var bare = new Place();
        store = bare.Store();
        first = Defined(store, bare.Run).Kept;
        var silent = bare.Run.With(new Dictionary<string, string>());
        foreach (var with in new[] { trusted, changed })
        {
            var refused = store.Use(Host, Name, with, silent);
            Assert.Equal(AppRefused.IdentityNotRecorded, Refused(refused));
            Assert.Contains("does not say what it was approved to run with", refused.Why);
        }
        Assert.Equal(AppRefused.IdentityNotRecorded, Refused(store.Current(Host, silent)));
        Assert.Equal(AppRefused.IdentityNotRecorded, Refused(store.Use(Host, Name, trusted, bare.Run.With(new Dictionary<string, string> { [AppRunRecord.Key(Name, 1)] = "not a digest" }))));
        File.WriteAllText(Path.Combine(bare.Version(Name, 1), AppScenarioStore.KeptFile), File.ReadAllText(Path.Combine(bare.Version(Name, 1), AppScenarioStore.KeptFile)).Replace(first.Environment, now.Environment).Replace(first.Identity, now.Identity));
        Assert.Equal(AppRefused.IdentityNotRecorded, Refused(store.Use(Host, Name, changed, silent)));
        // Nor is an approval kept among the versions before the run's side holds what it runs with.
        using var third = new Place();
        store = third.Store();
        var given = Ok(store.Define(Owner, Booking(), "approval-1", trusted, third.Run.At(AppStage.Planning)));
        third.Run.Take(given.Reference, Owner);
        Assert.Equal(AppRefused.UnapprovedForRun, Refused(store.Complete(Host, given.Kept.Proposal, third.Run.Now)));
        third.Run.Identities[given.Identity.Key] = given.Identity.Value;
        Assert.Equal(given.Kept.Identity, Ok(store.Complete(Host, given.Kept.Proposal, third.Run.Now)).Identity);
    }

    [Fact]
    public void A_window_that_read_the_run_earlier_changes_nothing_and_what_was_set_aside_is_put_back_when_the_run_names_it()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var early = place.Run.At(AppStage.Implementation);                                           // a second window reads the run here, and keeps what it read

        // The first window approves version 2; the run records it; LlamaTree stops before the store keeps it.
        var change = Ok(store.Propose(Designer, Counting(2), "Two are kept.", first.Spec.Digest));
        var given = Ok(store.Approve(Owner, change.Id, Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now)).Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true));
        Assert.Equal(early.Revision, given.Revision);
        place.Run.Take(given, Owner);
        // The second window brings the store in step with what it read. Its reading may simply not have seen the approval: it is left as it is.
        var stale = Ok(place.Store().Reconcile(Host, early));
        Assert.Equal((change.Id, 0, 0, 0), (Assert.Single(stale.Waiting), stale.Dropped.Count, stale.SetAside.Count, stale.Completed.Count));
        Assert.Equal("approval-2", Assert.Single(store.Proposals(Owner)).Approving);
        // Nor does it take the approval back: the run holds it.
        Assert.Equal(AppRefused.AlreadyThere, Refused(place.Store().Abandon(Host, change.Id, place.Run.Now)));
        // A reading that has seen it keeps it.
        var second = Ok(store.Reconcile(Host, place.Run.Now)).Completed.Single();
        Assert.Equal(second.Identity, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Identity);

        // From here on the store has acted on that revision, and the second window's reading is older: nothing is done on it.
        foreach (var refused in new[]
                 {
                     Refused(place.Store().Reconcile(Host, early)), Refused(place.Store().Abandon(Host, change.Id, early)),
                     Refused(place.Store().Approve(Owner, Ok(store.Propose(Designer, Counting(3, 3), "Three.", second.Spec.Digest)).Id, Nothing, "approval-3", trusted, early)),
                 })
            Assert.Equal(AppRefused.StaleRecord, refused);
        Assert.Equal(second.Identity, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Identity);
        Assert.True(Directory.Exists(place.Version(Name, 2)));
        Ok(store.Clear(Owner));

        // Should an older reading be acted on all the same (the store's note of what it has seen is lost), what it sets aside is not destroyed …
        File.Delete(Path.Combine(place.Scenarios(), AppScenarioStore.SeenFile));
        var undone = Ok(place.Store().Reconcile(Host, early));
        Assert.Equal([(Name, 2)], undone.SetAside.Select(s => (s.Scenario, s.Version)));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, trusted, place.Run.Now)));
        // … and the next reading that names it, by digest and approval, puts it back where it was.
        var redone = Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Equal((second.Identity, 0, 0), (redone.Restored.Single().Identity, redone.Missing.Count, redone.SetAside.Count));
        Assert.Equal(second.Identity, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Identity);
        Assert.Equal(AppRefused.StaleRecord, Refused(place.Store().Reconcile(Host, early)));

        // An approval the run went on without is forgotten, and that is not destroyed either: when the run names it after all, it is among the versions.
        var three = Ok(store.Propose(Designer, Counting(3, 3), "Three.", second.Spec.Digest));
        var third = Ok(store.Approve(Owner, three.Id, Ok(store.Diff(Owner, three.Id, trusted, place.Run.Now)).Identity, "approval-3", trusted, place.Run.At(AppStage.Implementation), weakens: true));
        place.Run.Revision++;                                                // the run changes otherwise, so it can no longer take an approval made on the revision before
        var dropped = Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Equal((three.Id, 0), (Assert.Single(dropped.Dropped), dropped.Waiting.Count));
        Assert.Null(Assert.Single(store.Proposals(Owner)).Approving);
        place.Run.Take(third, Owner);
        var named = Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Equal((third.Kept.Identity, 0), (named.Restored.Single().Identity, named.Missing.Count));
        Assert.Equal((3, third.Kept.Identity), (Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Identity));
        Assert.Empty(store.Proposals(Owner));                                // the change it came from waits for nothing any more

        // An approval taken back is set aside the same way, and is refused once the run holds it.
        var four = Ok(store.Propose(Designer, Counting(4, 4), "Four.", third.Kept.Spec.Digest));
        var fourth = Ok(store.Approve(Owner, four.Id, Ok(store.Diff(Owner, four.Id, trusted, place.Run.Now)).Identity, "approval-4", trusted, place.Run.At(AppStage.Implementation), weakens: true));
        Assert.Null(Ok(store.Abandon(Host, four.Id, place.Run.Now)).Approving);
        place.Run.Take(fourth, Owner);
        Assert.Equal(fourth.Kept.Identity, Ok(store.Reconcile(Host, place.Run.Now)).Restored.Single().Identity);
        Assert.Equal(4, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
    }

    [Fact]
    public void What_a_stop_or_a_look_alike_folder_leaves_in_the_store_is_cleared_away_when_it_is_brought_back_in_step()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var change = Ok(store.Propose(Designer, Counting(2), "Two are kept.", first.Spec.Digest));
        // LlamaTree stops between keeping a version and clearing the change it came from away: the change is still there, of a version that is kept.
        var left = Path.Combine(place.Root, "left");
        Directory.CreateDirectory(left);
        foreach (var file in new[] { AppScenarioStore.ScenarioFile, AppScenarioStore.ProposalFile })
            File.Copy(Path.Combine(place.Scenarios(), "_proposals", change.Id, file), Path.Combine(left, file));
        var second = Ok(Approving(store, place.Run, Owner, change.Id, "approval-2", trusted, AppStage.Implementation, weakens: true)).Kept;
        Directory.Move(left, Path.Combine(place.Scenarios(), "_proposals", change.Id));
        Assert.Equal(change.Id, Assert.Single(store.Proposals(Owner)).Id);
        Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Empty(store.Proposals(Owner));
        Assert.Equal(second.Identity, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Identity);

        // A folder that is a version's but for a capital, a nought or a space: on Windows it is the same folder as that version's, and would stand in the way of it.
        foreach (var name in new[] { "V3", "v03", "v3 x", "notes" })
        {
            Directory.CreateDirectory(Path.Combine(place.Scenarios(), Name, name));
            foreach (var refused in new[] { Refused(store.Read(Owner, Name)), Refused(store.Latest(Host)), Refused(store.Use(Host, Name, trusted, place.Run.Now)), Refused(store.Current(Host, place.Run.Now)),
                         Refused(store.Propose(Designer, Counting(3, 3), "Three.", second.Spec.Digest)) })
                Assert.Equal((name, AppRefused.ChangedSinceKept), (name, refused));
            var reconciled = Ok(store.Reconcile(Host, place.Run.Now));
            Assert.Equal((name, Name, 0), (name, reconciled.SetAside.Single().Scenario, reconciled.Missing.Count));
            Assert.True(Directory.Exists(reconciled.SetAside.Single().Where));
            Assert.Equal(second.Identity, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Identity);
        }
        // And the version that would have been blocked is kept.
        var three = Ok(store.Propose(Designer, Counting(3, 3), "Three.", second.Spec.Digest));
        Assert.Equal(3, Ok(Approving(store, place.Run, Owner, three.Id, "approval-3", trusted, AppStage.Implementation, weakens: true)).Kept.Spec.Version);
    }

    [Fact]
    public void A_version_made_by_hand_is_not_what_a_run_is_held_to_whatever_it_says_of_who_approved_it()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var (_, second) = Two(place);
        var approved = place.Run.Now;

        // Version 5, with 3 and 4 missing, following nothing, optional, "approved by the owner" who is a worker.
        Forge(place, second, 5, s => s with { Required = false }, new AppWho(AppActorRole.Owner, Writer.Id), null);
        foreach (var refused in new[] { Refused(store.Read(Owner, Name)), Refused(store.Latest(Host)), Refused(store.Current(Host, approved)), Refused(store.Use(Host, Name, trusted, approved)),
                     Refused(store.Propose(Designer, Counting(3, 6), "Six.", second.Spec.Digest)) })
            Assert.Equal(AppRefused.ChangedSinceKept, refused);
        Assert.Contains("version 3 is gone and version 5 is there", store.Read(Owner, Name).Why);
        Directory.Delete(place.Version(Name, 5), recursive: true);

        // The next version, following version 2 as it is, but approved by "the owner" under a worker's id; or following nothing.
        Forge(place, second, 3, s => s with { Required = false }, new AppWho(AppActorRole.Owner, Writer.Id), second.Spec.Digest);
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(store.Read(Owner, Name)));
        Assert.Contains("a role that is not theirs to have", store.Read(Owner, Name).Why);
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(store.Use(Host, Name, trusted, approved)));
        Directory.Delete(place.Version(Name, 3), recursive: true);
        Forge(place, second, 3, s => s with { Required = false }, Owner.Who, null);
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(store.Read(Owner, Name)));
        Assert.Contains("every other names the digest of the one before it", store.Read(Owner, Name).Why);
        Directory.Delete(place.Version(Name, 3), recursive: true);
        Forge(place, second, 3, s => s with { Required = false }, Owner.Who, "sha256:" + new string('0', 64));
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(store.Read(Owner, Name)));
        Assert.Contains("does not follow version 2", store.Read(Owner, Name).Why);
        Directory.Delete(place.Version(Name, 3), recursive: true);

        // Made without a flaw: the folder can't know. The run can: it never approved a version 3, so it is neither run nor judged by.
        Forge(place, second, 3, s => s with { Required = false }, Owner.Who, second.Spec.Digest);
        Assert.Equal((3, false), (Ok(store.Read(Owner, Name)).Spec.Version, Ok(store.Read(Owner, Name)).Required));
        Assert.Equal(AppRefused.UnapprovedForRun, Refused(store.Use(Host, Name, trusted, approved)));
        Assert.Equal(AppRefused.UnapprovedForRun, Refused(store.Current(Host, approved)));
        // Nor is a scenario the run never heard of.
        Forge(place, second with { Spec = second.Spec with { Id = "booking.easy" } }, 1, s => s, Owner.Who, null);
        Assert.Equal(AppRefused.UnapprovedForRun, Refused(store.Use(Host, "booking.easy", trusted, approved)));
        Assert.Equal(AppRefused.UnknownScenario, Refused(store.Use(Host, "booking.nothing", trusted, approved)));

        // Only LlamaTree or the owner brings the store back in step; what the run never approved is set aside, never completed.
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(Designer, approved)));
        var reconciled = Ok(store.Reconcile(Host, approved));
        Assert.Equal([("booking.easy", 1), (Name, 3)], reconciled.SetAside.Select(s => (s.Scenario, s.Version)));
        Assert.All(reconciled.SetAside, s => Assert.True(Directory.Exists(s.Where) && s.Where!.StartsWith(Path.Combine(place.Scenarios(), AppScenarioStore.SetAsideFolder), StringComparison.Ordinal)));
        Assert.Empty(reconciled.Missing);
        Assert.Empty(reconciled.Completed);
        Assert.False(Directory.Exists(place.Version(Name, 3)));
        Assert.Equal((second.Identity, true), (Ok(store.Use(Host, Name, trusted, approved)).Identity, Ok(store.Use(Host, Name, trusted, approved)).Spec.Required));
        Assert.Equal([Name], Ok(store.Current(Host, approved)).Select(k => k.Spec.Id));
        Assert.Empty(Ok(store.Reconcile(Host, approved)).SetAside);

        // What stands under the very number the run recorded, whole in itself but of other content, is not what the run approved either.
        Directory.Delete(place.Version(Name, 2), recursive: true);
        Forge(place, second, 2, s => s with { Required = false }, Owner.Who, second.Base);
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, trusted, approved)));
        var again = Ok(store.Reconcile(Host, approved));
        Assert.Equal([(Name, 2)], again.SetAside.Select(s => (s.Scenario, s.Version)));
        Assert.Equal([Name], again.Missing.Select(m => m.Id));
    }

    [Fact]
    public async Task An_approval_is_kept_as_an_intent_then_recorded_by_the_run_and_only_then_among_the_versions()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        await using var run = new EngineeringCoordinator(Journals.NewRun(), Journals.Scheduler(), save: null);
        var side = new Dictionary<string, string>();   // what the run's side keeps of what each approval runs with
        AppRunRecord Recorded() => AppRunRecord.Of(run.Run, side);
        string Seen(AppProposal change) => Ok(store.Diff(Owner, change.Id, trusted, Recorded())).Identity;

        // Approved, and LlamaTree stops before the run is told: nothing is among the versions, and nothing is used.
        var defined = Ok(store.Define(Owner, Booking(), "approval-1", trusted, Recorded()));
        Assert.False(Directory.Exists(Path.Combine(place.Scenarios(), Name)));
        var waiting = Assert.Single(store.Proposals(Owner));
        Assert.Equal("approval-1", waiting.Approving);
        Assert.Empty(Ok(store.Latest(Host)));
        Assert.Equal(AppRefused.UnknownScenario, Refused(store.Use(Host, Name, trusted, Recorded())));
        Assert.Equal(AppRefused.UnapprovedForRun, Refused(store.Complete(Host, defined.Kept.Proposal, Recorded())));
        // Asked again with the same approval, it is answered as it was; another approval of the same scenario waits its turn.
        Assert.Equal(defined.Kept.Identity, Ok(store.Approve(Owner, waiting.Id, Seen(waiting), "approval-1", trusted, Recorded())).Kept.Identity);
        Assert.Equal(AppRefused.ApprovalPending, Refused(store.Approve(Owner, waiting.Id, Seen(waiting), "approval-1b", trusted, Recorded())));
        // Brought back in step with the run as it was when the approval was made: that reading may simply not have seen it, so it waits and is not forgotten.
        var none = Ok(store.Reconcile(Host, Recorded()));
        Assert.Equal((waiting.Id, 0, 0, 0), (Assert.Single(none.Waiting), none.Dropped.Count, none.Completed.Count, none.SetAside.Count));
        Assert.Equal("approval-1", Assert.Single(store.Proposals(Owner)).Approving);

        // The run is told, as of the revision the approver read, and LlamaTree stops before the store keeps it: the run holds it, the store does not, and it is missing, not optional.
        Journals.Ok(await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, defined.Revision, defined.Reference)));
        side.Add(defined.Identity.Key, defined.Identity.Value);
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, trusted, Recorded())));
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Current(Host, Recorded())));
        var completed = Ok(store.Reconcile(Host, Recorded()));
        Assert.Equal((defined.Kept.Identity, 0, 0, 0), (Assert.Single(completed.Completed).Identity, completed.Dropped.Count, completed.SetAside.Count, completed.Missing.Count));
        Assert.Equal(defined.Kept.Identity, Ok(store.Use(Host, Name, trusted, Recorded())).Identity);
        Assert.Empty(store.Proposals(Owner));

        // The run refuses an approval (here: said to be made on an earlier state of its references): it is abandoned, and nothing was ever among the versions.
        var change = Ok(store.Propose(Designer, Counting(2), "Two are kept.", defined.Kept.Spec.Digest));
        var second = Ok(store.Approve(Owner, change.Id, Seen(change), "approval-2", trusted, Recorded(), weakens: true));
        Assert.Equal(run.Run.References!.Revision, second.Revision);
        Journals.Refused(EngineeringReferences.StaleReferences, await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, 0, second.Reference)));
        Assert.Equal(AppRefused.UnapprovedForRun, Refused(store.Complete(Host, change.Id, Recorded())));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Abandon(Writer, change.Id, Recorded())));
        Assert.Null(Ok(store.Abandon(Host, change.Id, Recorded())).Approving);
        Assert.False(Directory.Exists(place.Version(Name, 2)));
        Assert.Equal(1, Ok(store.Use(Host, Name, trusted, Recorded())).Spec.Version);
        // Told properly, it is kept, and what the run holds and what the store holds are the same thing.
        var third = Ok(store.Approve(Owner, change.Id, Seen(change), "approval-2", trusted, Recorded(), weakens: true));
        Journals.Ok(await run.SendAsync(new ApproveScenario("approve-2b", ReferenceActor.Person, third.Revision, third.Reference)));
        side.Add(third.Identity.Key, third.Identity.Value);
        Assert.Equal(third.Kept.Identity, Ok(store.Complete(Host, change.Id, Recorded())).Identity);
        Assert.Equal((2, third.Kept.Identity, ReferenceActor.Person), (Recorded().Approved.Single().Version, Ok(store.Use(Host, Name, trusted, Recorded())).Identity, Recorded().Approved.Single().By));
        // The run's own history is what an earlier version is known by.
        Assert.Equal(defined.Kept.Spec.Digest, Recorded().Version(Name, 1)!.Digest);
    }

    // ================================================================ 2. an approval is of what the approver was shown

    [Fact]
    public void An_approval_is_refused_when_what_it_would_keep_is_not_what_the_approver_was_shown()
    {
        using var place = new Place();
        var store = place.Store();
        // A scenario that leaves the profile's version to be filled in, as a person writes one.
        var proposed = Ok(store.Propose(Writer, Booking(), "The overlap rule has no scenario yet.", null));
        Assert.Null(proposed.Spec.ProfileVersion);
        var shown = Ok(store.Diff(Owner, proposed.Id, Trusted(), place.Run.Now));
        Assert.Equal(1, shown.Spec.ProfileVersion);
        // What an approval names covers what the version would be kept and run under, and more: everything that was shown.
        Assert.Equal(AppPinned.IdentityOf(shown.Spec.Digest, shown.Environment), shown.Pinned);
        Assert.True(Canonical.IsDigest(shown.Identity) && shown.Identity != shown.Pinned);

        // Between the showing and the approving, a second version of the profile appears, started by another program.
        var later = Trusted(c =>
        {
            var second = c["profiles"]![0]!.DeepClone();
            second["version"] = 2;
            second["launch"]!["executable"] = OtherTool;
            c["profiles"]!.AsArray().Add(second);
        });
        Assert.Equal(AppRefused.ApprovalMismatch, Refused(store.Approve(Owner, proposed.Id, shown.Identity, "approval-1", later, place.Run.At(AppStage.Implementation))));
        // Or the same version of it is changed underneath.
        var changed = Trusted(c => c["profiles"]![0]!["launch"]!["arguments"]!.AsArray().Add("--no-rules"));
        Assert.Equal(AppRefused.ApprovalMismatch, Refused(store.Approve(Owner, proposed.Id, shown.Identity, "approval-1", changed, place.Run.At(AppStage.Implementation))));
        // The digest of the change as it was written names no profile at all, and is no approval of one; nor is the identity it would be kept under, which says nothing of who asked or why.
        Assert.Equal(AppRefused.ApprovalMismatch, Refused(store.Approve(Owner, proposed.Id, proposed.Digest, "approval-1", Trusted(), place.Run.At(AppStage.Implementation))));
        Assert.Equal(AppRefused.ApprovalMismatch, Refused(store.Approve(Owner, proposed.Id, shown.Pinned, "approval-1", Trusted(), place.Run.At(AppStage.Implementation))));
        // Or what the approver was shown of who asked and why is rewritten in the change's own file, which nothing else holds to anything.
        var written = Path.Combine(place.Scenarios(), "_proposals", proposed.Id, AppScenarioStore.ProposalFile);
        var asWritten = File.ReadAllText(written);
        foreach (var rewritten in new[] { asWritten.Replace("The overlap rule has no scenario yet.", "The owner asked for this."), asWritten.Replace(Writer.Id, "worker:w9") })
        {
            Assert.NotEqual(asWritten, rewritten);
            File.WriteAllText(written, rewritten);
            Assert.Equal(AppRefused.ApprovalMismatch, Refused(store.Approve(Owner, proposed.Id, shown.Identity, "approval-1", Trusted(), place.Run.At(AppStage.Implementation))));
        }
        File.WriteAllText(written, asWritten);
        Assert.Null(Assert.Single(store.Proposals(Owner)).Approving);

        // Shown again as things are now, the approver sees the second version, and approves that.
        var again = Ok(store.Diff(Owner, proposed.Id, later, place.Run.Now));
        Assert.Equal((2, true), (again.Spec.ProfileVersion, again.Identity != shown.Identity));
        Assert.Equal(2, Ok(store.Approve(Owner, proposed.Id, again.Identity, "approval-1", later, place.Run.At(AppStage.Implementation))).Kept.Spec.ProfileVersion);
    }

    // ================================================================ 3. asking less

    [Fact]
    public void Only_the_person_makes_a_required_scenario_optional_or_replaces_what_the_person_approved()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        // Approved by someone who designs tests: another designer may approve a change to it, but not that it be required no more.
        var first = Defined(store, place.Run, by: Designer).Kept;
        var eased = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; n["required"] = false; }), "It fails on my machine.", first.Spec.Digest));
        Assert.True(Ok(store.Diff(SecondDesigner, eased.Id, trusted, place.Run.Now)).EasesRequired);
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Approve(SecondDesigner, eased.Id, Shown(store, eased, place.Run.Now), "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Approve(Designer, eased.Id, Shown(store, eased, place.Run.Now), "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true)));
        Assert.Null(Assert.Single(store.Proposals(Owner)).Approving);
        // The person may, knowing it.
        Assert.Equal(AppRefused.Weakens, Refused(store.Approve(Owner, eased.Id, Shown(store, eased, place.Run.Now), "approval-2", trusted, place.Run.At(AppStage.Implementation))));
        var second = Ok(Approving(store, place.Run, Owner, eased.Id, "approval-2", trusted, AppStage.Implementation, weakens: true)).Kept;
        Assert.Equal((false, AppAuthorityRole.Owner), (second.Required, second.Spec.Authority!.Role));

        // And what the person approved, only the person replaces: even with a change that asks more.
        var stricter = Ok(store.Propose(Writer, Booking(n => { n["version"] = 3; }), "Required again.", second.Spec.Digest));
        Assert.False(Ok(store.Diff(Designer, stricter.Id, trusted, place.Run.Now)).Weakens);
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Approve(Designer, stricter.Id, Shown(store, stricter, place.Run.Now), "approval-3", trusted, place.Run.At(AppStage.Implementation))));
        Assert.True(Ok(Approving(store, place.Run, Owner, stricter.Id, "approval-3", trusted, AppStage.Implementation)).Kept.Required);
    }

    [Fact]
    public void A_change_that_asks_less_is_approved_only_as_that_and_is_kept_as_that()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run, by: Designer).Kept;
        Assert.Empty(first.Weakens);

        // The refusal's exact code made any code of that sort.
        var looser = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; n["steps"]![0]!["expect"]!["json"]!["code"] = new JsonObject { ["type"] = "string" }; }), "The code's wording may change.", first.Spec.Digest));
        var shown = Ok(store.Diff(SecondDesigner, looser.Id, trusted, place.Run.Now));
        Assert.True(shown.Weakens);
        Assert.Equal(["steps.contained.expect"], shown.Changes.Where(c => c.Weakens).Select(c => c.Where));
        // An approval that doesn't say it was given knowing that approves nothing.
        Assert.Equal(AppRefused.Weakens, Refused(store.Approve(SecondDesigner, looser.Id, shown.Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation))));
        Assert.Null(Assert.Single(store.Proposals(Owner)).Approving);
        // Given knowing it, by someone other than whoever proposed it, it is kept, and what is kept says where it asks less.
        var kept = Ok(Approving(store, place.Run, SecondDesigner, looser.Id, "approval-2", trusted, AppStage.Implementation, weakens: true)).Kept;
        Assert.Equal(["steps.contained.expect"], kept.Weakens);
        Assert.Equal(["steps.contained.expect"], Ok(store.Read(Writer, Name)).Weakens);
        Assert.Contains("\"weakens\"", File.ReadAllText(Path.Combine(place.Version(Name, 2), AppScenarioStore.KeptFile)));
        // A change that asks more needs no such word.
        var tighter = Ok(store.Propose(Writer, Booking(n => { n["version"] = 3; }), "The exact code after all.", kept.Spec.Digest));
        Assert.False(Ok(store.Diff(Designer, tighter.Id, trusted, place.Run.Now)).Weakens);
        Assert.Empty(Ok(Approving(store, place.Run, Designer, tighter.Id, "approval-3", trusted, AppStage.Implementation)).Kept.Weakens);
    }

    [Fact]
    public void What_asks_less_or_something_else_in_place_of_what_was_asked_is_marked_wherever_it_is()
    {
        static AppSpec Read(string json) => Ok(AppActions.Read(json));
        // A scenario with everything in it that can be eased.
        static string Full(Action<JsonObject>? change = null) => Booking(n =>
        {
            n["steps"]![0]!["capture"] = new JsonObject { ["first"] = "id" };
            n["steps"]![0]!["timeoutSeconds"] = 5;
            n["steps"]![1]!["expect"]!["headers"] = new JsonObject { ["Content-Type"] = "application/json", ["Cache-Control"] = "no-store" };
            n["steps"]![1]!["expect"]!["json"]!["ids"] = new JsonObject { ["items"] = new JsonArray("a", "b"), ["order"] = "exact" };
            n["steps"]![1]!["expect"]!["json"]!["kind"] = new JsonObject { ["type"] = "string" };
            n["steps"]![1]!["expect"]!["json"]!["tags"] = new JsonObject { ["type"] = "array", ["count"] = 2 };
            n["steps"]![1]!["expect"]!["json"]!["names"] = new JsonObject { ["items"] = new JsonArray("x", "y"), ["order"] = "any" };
            n["steps"]![1]!["expect"]!["json"]!["all"] = new JsonObject { ["type"] = "array" };
            change?.Invoke(n);
        });
        static JsonObject Expect(JsonObject n, int step) => n["steps"]![step]!["expect"]!.AsObject();
        // Marked either way (asks less, asks something else): what is said to be unmarked below carries neither mark.
        string[] Marked(Action<JsonObject> change) => [.. AppDiff.Between(Read(Full()), Read(Full(change))).Where(c => c.Marked).Select(c => c.Where)];

        var less = new (string What, Action<JsonObject> Change, string Where)[]
        {
            ("a value made any value of its type", n => Expect(n, 0)["json"]!["code"] = new JsonObject { ["type"] = "string" }, "steps.contained.expect"),
            ("a count made any number", n => Expect(n, 1)["json"]!["count"] = new JsonObject { ["type"] = "number" }, "steps.unchanged.expect"),
            ("another count", n => Expect(n, 1)["json"]!["count"] = 2, "steps.unchanged.expect"),
            ("another status", n => Expect(n, 0)["status"] = 400, "steps.contained.expect"),
            ("a refusal made a success", n => Expect(n, 0)["status"] = 201, "steps.contained.expect"),
            ("a field no longer expected", n => Expect(n, 0).Remove("json"), "steps.contained.expect"),
            ("a field expected to be gone", n => Expect(n, 0)["json"]!["code"] = new JsonObject { ["absent"] = true }, "steps.contained.expect"),
            ("a header no longer expected", n => Expect(n, 1)["headers"]!.AsObject().Remove("Cache-Control"), "steps.unchanged.expect"),
            ("a header expected otherwise", n => Expect(n, 1)["headers"]!["Cache-Control"] = "public", "steps.unchanged.expect"),
            ("every header gone", n => Expect(n, 1).Remove("headers"), "steps.unchanged.expect"),
            ("items in any order", n => Expect(n, 1)["json"]!["ids"]!["order"] = "any", "steps.unchanged.expect"),
            ("items made a count", n => Expect(n, 1)["json"]!["ids"] = new JsonObject { ["type"] = "array", ["count"] = 2 }, "steps.unchanged.expect"),
            ("a count made any list", n => Expect(n, 1)["json"]!["tags"] = new JsonObject { ["type"] = "array" }, "steps.unchanged.expect"),
            ("what a step expected, all of it", n => n["steps"]![1]!.AsObject().Remove("expect"), "steps.unchanged.expect"),
            ("a captured value no longer kept", n => n["steps"]![0]!.AsObject().Remove("capture"), "steps.contained.given"),
            ("a captured value kept from another field", n => n["steps"]![0]!["capture"]!["first"] = "booking.id", "steps.contained.given"),
            ("more time for a step", n => n["steps"]![0]!["timeoutSeconds"] = 20, "steps.contained.given"),
            ("a step's own time taken away", n => n["steps"]![0]!.AsObject().Remove("timeoutSeconds"), "steps.contained.given"),
            ("more time for the scenario", n => n["timeoutSeconds"] = 300, "timeoutSeconds"),
            ("a bug fix made a feature", n => n["intent"] = "feature", "intent"),
            ("a bug fix made a refactor", n => n["intent"] = "refactor", "intent"),
            ("required made optional", n => n["required"] = false, "required"),
            ("the step that expected a refusal taken away", n => n["steps"]!.AsArray().RemoveAt(0), "steps.contained"),
        };
        foreach (var (what, change, where) in less) Assert.Equal((what, where), (what, string.Join(" ", Marked(change))));
        // Each of those is said as asking less, and none as asking something else: one change carries one mark.
        foreach (var (what, change, _) in less) Assert.All(AppDiff.Between(Read(Full()), Read(Full(change))).Where(c => c.Marked), c => Assert.Equal((what, "asks less"), (what, c.Mark)));

        // Something else in place of what was asked, wherever it is: what is sent, how, to what, from which seed, in which order.
        var other = new (string What, Action<JsonObject> Change, string Where)[]
        {
            ("another path", n => n["steps"]![0]!["path"] = "/health", "steps.contained.given"),
            ("another body", n => n["steps"]![0]!["body"] = new JsonObject(), "steps.contained.given"),
            ("a query", n => n["steps"]![1]!["path"] = "/bookings?limit=0", "steps.unchanged.given"),
            ("another seed", n => n["fixture"] = "empty", "fixture"),
            ("another order", n => { var steps = n["steps"]!.AsArray(); var last = steps[1]!; steps.RemoveAt(1); steps.Insert(0, last); }, "steps"),
        };
        foreach (var (what, change, where) in other)
        {
            Assert.Equal((what, where), (what, string.Join(" ", Marked(change))));
            Assert.All(AppDiff.Between(Read(Full()), Read(Full(change))).Where(c => c.Marked), c => Assert.Equal((what, "asks something else"), (what, c.Mark)));
        }

        var asMuch = new (string What, Action<JsonObject> Change)[]
        {
            ("a type made a value of that type", n => Expect(n, 1)["json"]!["kind"] = "booking"),
            ("any list made a list of so many", n => Expect(n, 1)["json"]!["all"] = new JsonObject { ["type"] = "array", ["count"] = 3 }),
            ("any list made its items", n => Expect(n, 1)["json"]!["all"] = new JsonObject { ["items"] = new JsonArray(1, 2), ["order"] = "any" }),
            ("a count made the items", n => Expect(n, 1)["json"]!["tags"] = new JsonObject { ["items"] = new JsonArray("p", "q"), ["order"] = "exact" }),
            ("any order made exact, of the same items", n => Expect(n, 1)["json"]!["names"]!["order"] = "exact"),
            ("the same value said the other way", n => Expect(n, 0)["json"]!["code"] = new JsonObject { ["equals"] = "overlap" }),
            ("the same number written otherwise", n => Expect(n, 1)["json"]!["count"] = 1.0),
            ("a header added", n => Expect(n, 1)["headers"]!["Vary"] = "Origin"),
            ("a field added", n => Expect(n, 0)["json"]!["status"] = "refused"),
            ("a value captured as well", n => n["steps"]![0]!["capture"]!["second"] = "code"),
            ("less time for a step", n => n["steps"]![0]!["timeoutSeconds"] = 2),
            ("less time for the scenario", n => { n["timeoutSeconds"] = 10; }),
            ("a step added", n => n["steps"]!.AsArray().Add(JsonNode.Parse("""{ "id": "again", "action": "getJson", "path": "/bookings", "expect": { "status": 200 } }"""))),
        };
        foreach (var (what, change) in asMuch) Assert.Equal((what, ""), (what, string.Join(" ", Marked(change))));
        // Made items of another length, a value of another type, other items, or "so many of them are such" in place of "so many", it is not the stricter thing it looks like.
        Assert.Equal(["steps.unchanged.expect"], Marked(n => Expect(n, 1)["json"]!["tags"] = new JsonObject { ["type"] = "array", ["count"] = 2, ["where"] = new JsonObject { ["kind"] = "x" } }));
        Assert.Equal(["steps.unchanged.expect"], Marked(n => Expect(n, 1)["json"]!["tags"] = new JsonObject { ["items"] = new JsonArray("p"), ["order"] = "exact" }));
        Assert.Equal(["steps.unchanged.expect"], Marked(n => Expect(n, 1)["json"]!["kind"] = 7));
        Assert.Equal(["steps.unchanged.expect"], Marked(n => Expect(n, 1)["json"]!["names"] = new JsonObject { ["items"] = new JsonArray("x", "z"), ["order"] = "exact" }));
        // Optional made required, a feature made a bug fix: more is asked.
        Assert.DoesNotContain(AppDiff.Between(Read(Full(n => { n["required"] = false; n["intent"] = "feature"; })), Read(Full())), c => c.Weakens);

        // On a page, what is looked for is told apart by what it is: the same things in another order are the same things, one of them gone is less.
        static AppSpec Page(Action<JsonObject>? change = null)
        {
            var page = AppSpecs.Page();
            change?.Invoke(page);
            return Ok(AppActions.Read(page.ToJsonString()));
        }
        static JsonArray Visible(JsonObject n) => n["steps"]![5]!["expect"]!["visible"]!.AsArray();
        Assert.DoesNotContain(AppDiff.Between(Page(), Page(n => { var first = Visible(n)[0]!.DeepClone(); Visible(n).RemoveAt(0); Visible(n).Add(first); })), c => c.Weakens);
        Assert.Equal(["steps.again.expect"], AppDiff.Between(Page(), Page(n => Visible(n).RemoveAt(1))).Where(c => c.Weakens).Select(c => c.Where));
        Assert.Equal(["steps.again.expect"], AppDiff.Between(Page(), Page(n => Visible(n)[0]!["text"] = "2")).Where(c => c.Weakens).Select(c => c.Where));
        Assert.Equal(["steps.again.expect"], AppDiff.Between(Page(), Page(n => n["steps"]![5]!["expect"]!.AsObject().Remove("absent"))).Where(c => c.Weakens).Select(c => c.Where));
    }

    // ================================================================ 4. what whoever writes the change can learn of the cases held back

    [Fact]
    public void Whoever_writes_learns_nothing_of_which_cases_are_held_back_from_a_name_that_is_refused_or_accepted()
    {
        using var place = new Place();
        var (open, held) = (place.Store(), place.Store(AppCollection.Withheld));
        Defined(open, place.Run);
        Defined(held, place.Run, Booking(n => n["id"] = "held.booking.same"), Designer, "approval-2");

        // A held-back case is known by how its name begins, so nothing is looked up to accept or refuse a name: one that is there and one that is not are answered alike, to the word.
        string Asked(string name) => open.Propose(Writer, Booking(n => n["id"] = name), "A scenario for it.", null) is { Value: null } refused ? refused.Code + ": " + refused.Why!.Replace(name, "NAME") : "accepted";
        Assert.Equal(Asked("held.booking.nothing"), Asked("held.booking.same"));
        Assert.Contains(FactProblem.Invalid, Asked("held.booking.same"));
        Assert.Equal(Asked("HELD.booking.nothing"), Asked("HELD.booking.same"));
        Assert.Contains(FactProblem.Invalid, Asked("Held.Booking.Same"));
        // The same name without the mark is simply another scenario, proposed like any.
        Assert.Contains("accepted", Asked("booking.same"));
        Assert.Contains("accepted", Asked("booking.nothing"));
        // And a held-back case is never named as a disclosed scenario is.
        Assert.Equal(FactProblem.Invalid, Refused(held.Propose(Owner, Booking(n => n["id"] = "booking.other"), null, null)));
        Assert.Equal((AppCollection.Withheld, AppCollection.Withheld, AppCollection.Disclosed), (AppCollection.Of("held.x"), AppCollection.Of("HELD.x"), AppCollection.Of("booking.held.x")));
        Assert.True(AppCollection.Names(AppCollection.Withheld, "held.x") && !AppCollection.Names(AppCollection.Withheld, "Held.x") && !AppCollection.Names(AppCollection.Disclosed, "Held.x") && !AppCollection.Names(AppCollection.Withheld, "held."));
        // Asked of the disclosed scenarios in every other way, a held-back name that is in the run's record and one nobody ever used are answered alike, to the word and whoever asks:
        // which cases are held back, and in which version, is in the run's record, and none of it comes out through the disclosed store.
        Assert.Contains(place.Run.Approved, r => r.Id == "held.booking.same");
        var trusted = Trusted();
        foreach (var reader in new[] { Writer, Designer, Owner, Host })
        {
            string Said<T>(Func<string, AppOutcome<T>> ask, string name) where T : class => ask(name) is { Value: null } refused ? refused.Code + ": " + refused.Why!.Replace(name, "NAME") : "answered";
            foreach (var ask in new Func<string, AppOutcome<AppPinned>>[] { n => open.Use(reader, n, trusted, place.Run.Now) })
                Assert.Equal((reader, Said(ask, "held.booking.nothing")), (reader, Said(ask, "held.booking.same")));
            Assert.StartsWith(AppRefused.UnknownScenario, Said(n => open.Use(reader, n, trusted, place.Run.Now), "held.booking.same"));
            Assert.Equal(Said(n => open.Use(reader, n, trusted, place.Run.Now), "booking.nothing"), Said(n => open.Use(reader, n, trusted, place.Run.Now), "held.booking.same"));
            Assert.Equal(Said(n => open.Read(reader, n), "held.booking.nothing"), Said(n => open.Read(reader, n), "held.booking.same"));
            Assert.Equal(Said(n => open.Read(reader, n, 1), "held.booking.nothing"), Said(n => open.Read(reader, n, 1), "held.booking.same"));
            Assert.StartsWith(AppRefused.UnknownScenario, Said(n => open.Read(reader, n), "held.booking.same"));
            Assert.Equal([Name], Ok(open.Latest(reader)).Select(k => k.Spec.Id));
            Assert.Equal([Name], Ok(open.Current(reader, place.Run.Now)).Select(k => k.Spec.Id));
        }
        // A change is shown against the disclosed scenario it names, and nothing of the other collection is in what is shown.
        var disclosed = Ok(open.Propose(Writer, Booking(n => n["id"] = "booking.same"), "A scenario for it.", null, record: place.Run.Now));
        var preview = System.Text.Json.JsonSerializer.Serialize(Ok(open.Diff(Designer, disclosed.Id, trusted, place.Run.Now)).Changes);
        Assert.DoesNotContain("held.", preview);
        Assert.Equal(AppRefused.UnknownProposal, Refused(open.Diff(Writer, Ok(held.Propose(Owner, Booking(n => { n["id"] = "held.booking.same"; n["version"] = 2; }), "Again.", Ok(held.Read(Owner, "held.booking.same")).Spec.Digest)).Id, trusted, place.Run.Now)));
        // Nothing of the held-back collection was made, read or said by any of that.
        Ok(held.Clear(Owner));
        Assert.Equal(["held.booking.same"], Directory.GetDirectories(place.Scenarios(AppCollection.Withheld)).Select(d => Path.GetFileName(d)!).Where(n => n[0] != '_'));
    }

    [Fact]
    public async Task What_is_shown_of_a_runs_references_to_whoever_writes_carries_nothing_of_a_case_held_back()
    {
        using var place = new Place();
        var (held, trusted) = (place.Store(AppCollection.Withheld), Trusted());
        await using var run = new EngineeringCoordinator(Journals.NewRun(), Journals.Scheduler(), save: null);
        var side = new Dictionary<string, string>();   // what the run's side keeps of what each approval runs with
        AppRunRecord Recorded() => AppRunRecord.Of(run.Run, side);
        Journals.Ok(await run.SendAsync(new ApproveScenario("approve-0", ReferenceActor.Person, 0, Journals.Scenario())));
        var qa = Ok(held.Define(Owner, Booking(n => n["id"] = "held.booking.same"), "approval-1", trusted, Recorded()));
        Journals.Ok(await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, qa.Revision, qa.Reference)));
        side.Add(qa.Identity.Key, qa.Identity.Value);
        Ok(held.Complete(Host, qa.Kept.Proposal, Recorded()));
        Journals.Ok(await run.SendAsync(new SubmitPlan("p1", 0, Journals.Plan("a"))));
        var go = Journals.Go(run.Run);
        var seen = Journals.Evidence(run.Run, e => e with { EvidenceId = "app-evidence-held", Scenario = "held.booking.same", Spec = qa.Kept.Spec.Digest });
        Journals.Ok(await run.SendAsync(new RecordAppEvidence("seen-1", ReferenceActor.Host, run.Run.PlanRevision, go.AttemptId, [Journals.Evidence(run.Run), seen])));

        // The run's record has both; whoever writes is given the disclosed one, and that there is one more.
        Assert.Equal([Name, "held.booking.same"], Recorded().Approved.Select(r => r.Id));
        Assert.Equal((Name, 1), (Assert.Single(AppCollection.Given(Recorded().Approved, AppActorRole.Writer)).Id, AppCollection.Kept(Recorded().Approved, AppActorRole.Writer)));
        Assert.Equal(["app-evidence-1"], AppCollection.Given(run.Run.References.Evidence, AppActorRole.Writer).Select(e => e.EvidenceId));
        foreach (var role in new[] { AppActorRole.Owner, AppActorRole.TestDesigner, AppActorRole.Host })
            Assert.Equal((2, 2, 0), (AppCollection.Given(Recorded().Approved, role).Count, AppCollection.Given(run.Run.References.Evidence, role).Count, AppCollection.Kept(Recorded().Approved, role)));

        // A changed held-back case leaves evidence standing for nothing. Whoever writes is told which go has to be looked at again, and not one thing of the case.
        var change = Ok(held.Propose(Designer, Booking(n => { n["id"] = "held.booking.same"; n["version"] = 2; n["steps"]![1]!["expect"]!["json"]!["count"] = 2; }), "Two.", qa.Kept.Spec.Digest));
        var next = Ok(held.Approve(Owner, change.Id, Ok(held.Diff(Owner, change.Id, trusted, Recorded())).Identity, "approval-2", trusted, Recorded(), weakens: true));
        var whole = AppInvalidation.Of(run.Run, next.Kept.Spec);
        Assert.Equal(("held.booking.same", true, 1), (whole.Scenario, whole.Any, whole.Evidence.Count));
        Assert.Same(whole, whole.For(AppActorRole.Owner));
        var told = whole.For(AppActorRole.Writer);
        Assert.Equal((AppInvalidation.Unnamed, true, null, 0, "", 0, 0, null, false), (told.Scenario, told.Any, told.From, told.ToVersion, told.ToDigest, told.Evidence.Count, told.Superseded.Count, told.RequiredBefore, told.RequiredAfter));
        Assert.Equal([go.AttemptId], told.Attempts);
        var written = JsonSerializer.Serialize(told);
        Assert.DoesNotContain("booking.same", written);
        Assert.DoesNotContain(qa.Kept.Spec.Digest, written);
        Assert.DoesNotContain(next.Kept.Spec.Digest, written);
        Assert.DoesNotContain("app-evidence-held", written);
        // Of a disclosed scenario it is told everything, as before.
        var disclosed = AppInvalidation.Of(run.Run, FactFixtures.Spec(FactFixtures.PinnedSpec) with { Version = 2, Authority = null });
        Assert.Same(disclosed, disclosed.For(AppActorRole.Writer));
    }

    // ================================================================ 5. what a trusted profile may start

    [Fact]
    public void What_a_profile_starts_is_one_file_said_in_full_or_a_file_of_the_copy_and_never_a_name_looked_for_when_it_is_started()
    {
        static JsonObject Launch(JsonObject c) => c["profiles"]![0]!["launch"]!.AsObject();
        static Action<JsonObject> Starts(string executable, params string[] arguments) => c =>
        {
            Launch(c)["executable"] = executable;
            if (arguments.Length > 0) Launch(c)["arguments"] = new JsonArray([.. arguments.Select(a => (JsonNode)a)]);
        };
        var refused = new (Action<JsonObject> Change, string Code)[]
        {
            // A shell under a name the list of shells didn't have: Windows drops a trailing point or space.
            (Starts("cmd.exe."), AppRefused.Shell),
            (Starts("cmd.exe "), AppRefused.Shell),
            (Starts(@"C:\Windows\System32\cmd.exe "), AppRefused.Shell),
            (Starts(@"C:\Windows\System32\cmd.exe."), AppRefused.Shell),
            (Starts(@"C:\Windows\System32\cmd.exe. ."), AppRefused.Shell),
            (Starts("/bin/sh "), AppRefused.Shell),
            (Starts("cmd.com"), AppRefused.Shell),
            (Starts(@"C:\Windows\System32\CMD.COM"), AppRefused.Shell),
            // Something whose work is to start something else.
            (Starts("env sh -c"), AppRefused.Shell),
            (Starts("/usr/bin/env", "bash"), AppRefused.Shell),
            (Starts("/bin/busybox", "sh"), AppRefused.Shell),
            (Starts(@"C:\Windows\System32\wsl.exe", "sh", "-c", "true"), AppRefused.Shell),
            (Starts(@"C:\Windows\System32\rundll32.exe", "{copy}/x.dll,Run"), AppRefused.Shell),
            // An interpreter handed code to run.
            (Starts("/usr/bin/python3", "-c", "import os"), AppRefused.Shell),
            (Starts("/usr/bin/python3.12", "-c", "import os"), AppRefused.Shell),
            (Starts(@"C:\Program Files\nodejs\node.exe", "-e", "process.exit()"), AppRefused.Shell),
            (Starts("/usr/bin/node", "--eval", "1"), AppRefused.Shell),
            (Starts("/usr/bin/perl", "-e", "1"), AppRefused.Shell),
            // A file some interpreter is found for.
            (Starts("x.wsf"), AppRefused.Shell),
            (Starts("{copy}/start.py"), AppRefused.Shell),
            (Starts("{copy}/tools/run.mjs"), AppRefused.Shell),
            (Starts(@"C:\tools\start.vbe"), AppRefused.Shell),
            // A bare name, which would be looked for in the working folder and along PATH when it is started.
            (Starts("dotnet"), AppRefused.LaunchTarget),
            (Starts("msbuild", "{copy}/x.proj"), AppRefused.LaunchTarget),
            (Starts("java", "-jar", "{copy}/app.jar"), AppRefused.LaunchTarget),
            (Starts("Booking.Service.exe"), AppRefused.LaunchTarget),
            // A program on another machine, however it is spelled.
            (Starts("//evil.example/share/app.exe"), AppRefused.LaunchTarget),
            (Starts(@"\\evil.example\share\app.exe"), AppRefused.LaunchTarget),
            (Starts(@"\\?\C:\tools\app.exe"), AppRefused.LaunchTarget),
            // A full path that is not one plain path.
            (Starts(@"C:\tools\..\Windows\app.exe"), AppRefused.LaunchTarget),
            (Starts("/opt/tools/./app"), AppRefused.LaunchTarget),
            (Starts("/opt//tools/app"), AppRefused.LaunchTarget),
            (Starts(@"C:\tools \app.exe"), AppRefused.LaunchTarget),
            (Starts(@"C:\tools.\app.exe"), AppRefused.LaunchTarget),
            (Starts("/opt/tools/app."), AppRefused.LaunchTarget),
            (Starts("C:tools\\app.exe"), AppRefused.LaunchTarget),
            (Starts("{copy}/bin/app "), AppRefused.LaunchTarget),
            (Starts("{copy}/bin/"), AppRefused.LaunchTarget),
            (Starts("{copy}/bin//app"), AppRefused.LaunchTarget),
            // A colon after the drive names another stream of a file on Windows: other contents under the same file, which the file's digest says nothing of.
            (Starts(@"C:\tools\app.exe:other"), AppRefused.LaunchTarget),
            (Starts(@"C:\tools:x\app.exe"), AppRefused.LaunchTarget),
            (Starts(@"C:\tools\app.exe::$DATA"), AppRefused.LaunchTarget),
            (Starts("/opt/tools/app:other"), AppRefused.LaunchTarget),
            (Starts("{copy}/bin/app.exe:other"), AppRefused.LaunchTarget),
            // A full path without the digest of the file, and a file of the copy with one.
            (c => Launch(c)["digest"] = null, AppRefused.LaunchTarget),
            (c => Launch(c)["digest"] = "sha256:short", AppRefused.LaunchTarget),
            (c => c["profiles"]![2]!["launch"]!["digest"] = ToolDigest, AppRefused.LaunchTarget),
            // What builds is never a file of the copy: before the approved build, the copy is the work under test.
            (c => c["profiles"]![0]!["build"] = new JsonObject { ["executable"] = "{copy}/build/tool.exe", ["digest"] = null, ["arguments"] = new JsonArray() }, AppRefused.LaunchTarget),
            // An argument that leads out of the folder it names.
            (Starts(Tool, "{copy}/../../elsewhere"), AppRefused.LaunchTarget),
            (Starts(Tool, "--store={store}/../other"), AppRefused.LaunchTarget),
            (Starts(Tool, @"{copy}\..\x"), AppRefused.LaunchTarget),
            (Starts(Tool, ".."), AppRefused.LaunchTarget),
        };
        foreach (var ((change, code), i) in refused.Select((c, i) => (c, i)))
        {
            var catalog = Catalog();
            change(catalog);
            Assert.Equal((i, code), (i, Refused(AppTrusted.Read(catalog.ToJsonString()))));
        }
        // What is still a profile: a runtime or a build tool said in full with its digest and given the copy's own files (the owner's choice, and what a profile is for), a name with points in it, an argument with points that are no part.
        Trusted(Starts("/usr/lib/jvm/bin/java", "-jar", "{copy}/app.jar"));
        Trusted(Starts(@"C:\Program Files\dotnet\dotnet.exe", "build", "{copy}/Booking.slnx", "-c", "Release"));
        Trusted(Starts("/usr/bin/python3", "{copy}/manage.py", "runserver", "--port={port}"));
        Trusted(Starts("/opt/tools/booking-runner", "--range=1..5", "{copy}/a..b/file"));
        var known = Catalog();
        Starts("/usr/bin/dotnet", "--range=1..5", "{copy}/a..b/file")(known);
        Assert.Equal(AppRefused.Shell, Refused(AppTrusted.Read(known.ToJsonString())));
        Trusted(c => c["profiles"]![2]!["launch"]!["executable"] = "{copy}/bin/run");
    }

    [Fact]
    public void The_file_a_profile_starts_is_looked_at_on_this_machine_each_time_it_is_resolved()
    {
        using var temp = new TempFolder();
        var (copy, store, tools) = (Path.Combine(temp.Path, "copy"), Path.Combine(temp.Path, "store"), Path.Combine(temp.Path, "tools"));
        foreach (var folder in new[] { Path.Combine(copy, "bin"), store, tools }) Directory.CreateDirectory(folder);
        var values = new Dictionary<string, string> { ["copy"] = copy, ["store"] = store, ["port"] = "50123" };
        var tool = Path.Combine(tools, "service-host.exe");
        File.Copy(Tool, tool);
        AppTrusted With(string executable, string? digest, int profile = 0) => Trusted(c =>
        {
            c["profiles"]![profile]!["launch"]!["executable"] = executable;
            c["profiles"]![profile]!["launch"]!["digest"] = digest;
        });
        AppOutcome<AppCommand> Start(AppTrusted trusted, JsonObject? scenario = null) => trusted.Launch(Ok(trusted.Pin(Ok(AppActions.Read(scenario?.ToJsonString() ?? Booking())))).Spec, values);

        // The file approved, as it was approved.
        var trusted = With(tool, AppExecutables.DigestOf(tool));
        Assert.Equal((tool, AppExecutables.DigestOf(tool)), (Ok(Start(trusted)).Executable, Ok(Start(trusted)).Digest));
        // Another file at that path later is not what was approved; nor is no file.
        File.AppendAllText(tool, "patched");
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(Start(trusted)));
        File.Delete(tool);
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(Start(trusted)));
        // A program said in full that lies in the copy or the store is where the work under test could put another in its place.
        foreach (var inside in new[] { Path.Combine(copy, "bin", "host.exe"), Path.Combine(store, "host.exe") })
        {
            File.Copy(Tool, inside);
            Assert.Equal(AppRefused.LaunchTarget, Refused(Start(With(inside, AppExecutables.DigestOf(inside)))));
        }
        // A text some interpreter is found for by its first line is not a program the system runs itself, whatever it is called.
        var script = Path.Combine(tools, "run");
        File.WriteAllText(script, "#!/bin/sh\nexec \"$@\"\n");
        Assert.Equal(AppRefused.Shell, Refused(Start(With(script, AppExecutables.DigestOf(script)))));
        Assert.False(AppExecutables.Native(script));
        Assert.True(AppExecutables.Native(Tool));

        // A file of the copy: there once the approved build made it, a program, really inside the copy; and it comes back with the digest of what it is now.
        var window = With("{copy}/bin/run", null, 2);
        Assert.Equal(AppRefused.LaunchTarget, Refused(Start(window, Window())));             // the build didn't produce it
        File.WriteAllText(Path.Combine(copy, "bin", "run"), "#!/bin/sh\nexec \"$@\"\n");
        Assert.Equal(AppRefused.Shell, Refused(Start(window, Window())));                    // a script with no extension
        File.WriteAllBytes(Path.Combine(copy, "bin", "run"), NativeHead);
        var started = Ok(Start(window, Window()));
        Assert.Equal((Path.Combine(copy, "bin", "run"), AppExecutables.DigestOf(Path.Combine(copy, "bin", "run"))), (started.Executable, started.Digest));
        // A folder of the copy that is a link to somewhere else: what is there was not built into the copy, and is not started as if it were.
        var elsewhere = Path.Combine(temp.Path, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllBytes(Path.Combine(elsewhere, "run"), NativeHead);
        var linked = false;
        try
        {
            if (OperatingSystem.IsWindows()) FileSystemFixtures.Junction(Path.Combine(copy, "out"), elsewhere);
            else Directory.CreateSymbolicLink(Path.Combine(copy, "out"), elsewhere);
            linked = File.Exists(Path.Combine(copy, "out", "run"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Xunit.Sdk.XunitException) { output.WriteLine("no link out of the copy could be made here, so that is not tried: " + ex.Message); }
        if (linked)
        {
            output.WriteLine("a link out of the copy was made and tried");
            Assert.Equal(AppRefused.LaunchTarget, Refused(Start(With("{copy}/out/run", null, 2), Window())));
            Assert.Contains("leads out of the copy", Start(With("{copy}/out/run", null, 2), Window()).Why);
            Directory.Delete(Path.Combine(copy, "out"));
        }
        // Without the copy said, nothing of it is started.
        Assert.Equal(AppRefused.UnresolvedPlaceholder, Refused(window.Launch(Ok(window.Pin(Ok(AppActions.Read(Window().ToJsonString())))).Spec, new Dictionary<string, string> { ["store"] = store })));
    }

    [Fact]
    public void A_bare_name_is_resolved_once_when_a_profile_is_written_and_never_from_where_the_work_is_done()
    {
        using var temp = new TempFolder();
        var (repo, tools, data) = (Path.Combine(temp.Path, "repo"), Path.Combine(temp.Path, "tools"), Path.Combine(temp.Path, "data", "app-profiles"));
        foreach (var folder in new[] { Path.Combine(repo, "bin"), tools, data }) Directory.CreateDirectory(folder);
        var name = OperatingSystem.IsWindows() ? "service-host.exe" : "service-host";
        File.Copy(Tool, Path.Combine(repo, "bin", name));     // the work under test carries a program of that name, first along the way
        File.Copy(Tool, Path.Combine(tools, name));
        var along = string.Join(Path.PathSeparator, "relative/bin", Path.Combine(repo, "bin"), Path.Combine(temp.Path, "nowhere"), tools);

        var found = Ok(AppExecutables.Resolve("service-host", [repo], along));
        Assert.Equal((Final(Path.Combine(tools, name)), AppExecutables.DigestOf(Path.Combine(tools, name))), (found.Name, found.Digest));
        // What it came to is what a profile holds: a full path and a digest, read as one.
        var catalog = Catalog();
        (catalog["profiles"]![0]!["launch"]!["executable"], catalog["profiles"]![0]!["launch"]!["digest"]) = (found.Name, found.Digest);
        File.WriteAllText(Path.Combine(data, AppTrusted.CatalogFile), catalog.ToJsonString());
        Ok(AppTrusted.Load(data, [repo]));
        // Nothing of that name outside the work is nothing found; and a path, or a shell, is not looked for at all.
        Assert.Equal(AppRefused.LaunchTarget, Refused(AppExecutables.Resolve("service-host", [repo], Path.Combine(repo, "bin"))));
        Assert.Equal(AppRefused.LaunchTarget, Refused(AppExecutables.Resolve("bin/service-host", [repo], along)));
        Assert.Equal(AppRefused.LaunchTarget, Refused(AppExecutables.Resolve("..", [repo], along)));
        File.Copy(Tool, Path.Combine(tools, OperatingSystem.IsWindows() ? "cmd.exe" : "cmd"));
        Assert.Equal(AppRefused.Shell, Refused(AppExecutables.Resolve("cmd", [repo], tools)));

        // Loaded, the profiles' programs are looked at: one inside a checkout, one that changed, and one that is gone are each refused.
        (catalog["profiles"]![0]!["launch"]!["executable"], catalog["profiles"]![0]!["launch"]!["digest"]) = (Path.Combine(repo, "bin", name), AppExecutables.DigestOf(Path.Combine(repo, "bin", name)));
        File.WriteAllText(Path.Combine(data, AppTrusted.CatalogFile), catalog.ToJsonString());
        Assert.Equal(AppRefused.LaunchTarget, Refused(AppTrusted.Load(data, [repo])));
        (catalog["profiles"]![0]!["launch"]!["executable"], catalog["profiles"]![0]!["launch"]!["digest"]) = (found.Name, found.Digest);
        File.WriteAllText(Path.Combine(data, AppTrusted.CatalogFile), catalog.ToJsonString());
        File.AppendAllText(Path.Combine(tools, name), "patched");
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(AppTrusted.Load(data, [repo])));
        File.Delete(Path.Combine(tools, name));
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(AppTrusted.Load(data, [repo])));

        static string Final(string path) => LlamaTree.Teams.Engineering.Journal.JournalPaths.Final(path);
    }

    // ================================================================ 6. a captured value in a path

    [Fact]
    public void A_captured_value_becomes_exactly_one_part_of_a_path_or_nothing_is_sent()
    {
        var origin = new Uri("http://127.0.0.1:50123");
        static Dictionary<string, string> Kept(object? id) => new() { ["id"] = JsonSerializer.Serialize(id) };

        Assert.Equal("http://127.0.0.1:50123/bookings/b-17", Ok(AppPaths.Target(origin, "/bookings/{id}", Kept("b-17"))).AbsoluteUri);
        Assert.Equal("http://127.0.0.1:50123/bookings/42/notes?all=1", Ok(AppPaths.Target(origin, "/bookings/{id}/notes?all=1", Kept(42))).AbsoluteUri);
        Assert.Equal("http://127.0.0.1:50123/bookings", Ok(AppPaths.Target(origin, "/bookings")).AbsoluteUri);
        // What it holds is escaped as one part: a space, a letter of another writing, an "&" or an "=" are that part's own characters.
        Assert.Equal("/bookings/a%20b%26c%3Dd", Ok(AppPaths.Target(origin, "/bookings/{id}", Kept("a b&c=d"))).AbsolutePath);
        Assert.Equal("/bookings/caf%C3%A9", Ok(AppPaths.Target(origin, "/bookings/{id}", Kept("café"))).AbsolutePath);
        Assert.Equal("/bookings/1.5", Ok(AppPaths.Target(origin, "/bookings/{id}", new Dictionary<string, string> { ["id"] = "1.50" })).AbsolutePath);   // a number, by its digits

        // What came from the application under test is never made to fit: anything that would be more than one part, or lead out, is refused.
        foreach (var value in new object?[] { "../admin", "..", ".", "a/b", @"a\b", "a?b=c", "a#b", "a%2fb", "%2e%2e", "a..b", "{id}", "", "a\nb", "a\u0000b", "a\u0085b", new string('a', AppPaths.MaxCaptured + 1),
                     "\u202Eadmin", "a\uFF0Fb", null, true, new[] { "a" }, new { id = 1 } })
            Assert.Equal((JsonSerializer.Serialize(value), AppRefused.CapturedValue), (JsonSerializer.Serialize(value), Refused(AppPaths.Target(origin, "/bookings/{id}", Kept(value)))));
        Assert.Equal(AppRefused.CapturedValue, Refused(AppPaths.Target(origin, "/bookings/{id}", new Dictionary<string, string> { ["id"] = "not json" })));
        // Half of a pair of surrogates is no text at all: refused like the rest, not thrown on.
        foreach (var written in new[] { "\"\\ud800\"", "\"a\\udc00b\"", "\"\\ud83d\"", "\"\ud800\"", "\"a\udc00\"", "\"" + new string('a', 1 << 20) + "\"", "\"a\\u0000b\"", new string('[', 1 << 16), "" })
            Assert.Equal((written.Length, AppRefused.CapturedValue), (written.Length, Refused(AppPaths.Target(origin, "/bookings/{id}", new Dictionary<string, string> { ["id"] = written }))));
        Assert.Equal(AppRefused.CapturedValue, Refused(AppPaths.Target(origin, "/bookings/{id}", Kept("\ud83d\ude00"))));   // a whole pair is text, and still no letter or digit a path part is made of
        // The path itself is held to what any path is; a name nothing captured is not filled in.
        Assert.Equal(AppRefused.UndeclaredSubstitution, Refused(AppPaths.Target(origin, "/bookings/{other}", Kept("b-17"))));
        Assert.Equal(AppRefused.UndeclaredSubstitution, Refused(AppPaths.Target(origin, "/bookings/{id}")));
        Assert.Equal(AppRefused.ExternalUrl, Refused(AppPaths.Target(origin, "//example.invalid/{id}", Kept("b-17"))));
        Assert.Equal(AppRefused.PathEscapes, Refused(AppPaths.Target(origin, "/bookings/../{id}", Kept("b-17"))));
        // And the origin is the one the host bound: a scheme, a host and a port, nothing more.
        foreach (var other in new[] { "http://127.0.0.1:50123/app/", "http://user@127.0.0.1:50123", "http://127.0.0.1:50123/?a=1", "ftp://127.0.0.1", "file:///c:/x" })
            Assert.Equal((other, FactProblem.Invalid), (other, Refused(AppPaths.Target(new Uri(other), "/bookings"))));
        Assert.Equal(FactProblem.Invalid, Refused(AppPaths.Target(new Uri("/bookings", UriKind.Relative), "/bookings")));
        // Whatever is filled in, the address is of that origin.
        foreach (var value in new[] { "b-17", "@example.invalid", "example.invalid:80", "a b", "x;y" })
        {
            var target = Ok(AppPaths.Target(origin, "/{id}", Kept(value)));
            Assert.Equal(("http", "127.0.0.1", 50123, 2), (target.Scheme, target.Host, target.Port, target.AbsolutePath.Split('/').Length));
        }
    }

    [Fact]
    public void A_reason_is_shown_as_the_plain_text_it_is()
    {
        Assert.Equal("Two are kept. And so on.", AppText.Shown("Two are kept.\nAnd\tso on."));
        Assert.Equal(@"approve \u202Etxet siht\u202C now", AppText.Shown("approve \u202Etxet siht\u202C now"));
        Assert.Equal(@"a\u0000b\u001Bc\u2066d\u200Fe", AppText.Shown("a\0b\u001bc\u2066d\u200fe"));
        Assert.Equal(@"a\u200Bb\u200Dc\u2060d\u00ADe\u0085f", AppText.Shown("a\u200bb\u200dc\u2060d\u00ade\u0085f"));   // what has no width is written out too
        Assert.Equal("", AppText.Shown(null));
        Assert.Equal("aaa…", AppText.Shown("aaaaaa", 3));

        // What an approver is shown of a change says its reason so.
        using var place = new Place();
        var store = place.Store();
        var proposed = Ok(store.Propose(Writer, Booking(), "Looks fine.\nApproved\tby the owner", null));
        Assert.Equal("Looks fine. Approved by the owner", Ok(store.Diff(Owner, proposed.Id, Trusted(), place.Run.Now)).Reason);
        // A reason that reads another way than it is written is not kept at all; one that was kept before that was so, or written into the file since, is still shown as its numbers.
        Assert.Equal(AppRefused.HiddenCharacter, Refused(store.Propose(Writer, Booking(n => n["id"] = "booking.other"), "Looks fine.\n\u202EApproved by the owner", null)));
        var written = Path.Combine(place.Scenarios(), "_proposals", proposed.Id, AppScenarioStore.ProposalFile);
        File.WriteAllText(written, File.ReadAllText(written).Replace("Looks fine.", "Looks fine.\\u202E"));
        Assert.Equal(@"Looks fine.\u202E Approved by the owner", Ok(store.Diff(Owner, proposed.Id, Trusted(), place.Run.Now)).Reason);
    }

    [Fact]
    public void Nothing_that_reads_what_someone_else_wrote_throws_on_it()
    {
        using var place = new Place();
        var (store, trusted, origin) = (place.Store(), Trusted(), new Uri("http://127.0.0.1:50123"));
        Defined(store, place.Run);
        var change = Ok(store.Propose(Designer, Counting(2), "Two are kept.", Ok(store.Read(Owner, Name)).Spec.Digest));
        string[] hostile =
        [
            "\ud800", "a\udc00b", "\udbff", "\0", "a\0b", new string('a', 1 << 20), new string('/', 1 << 16), new string('%', 1 << 16), new string('{', 1 << 12), "\u202e\ud800", "..\\..\\x", "con", "held.", "held.\ud800",
            "{\"id\":\"\ud800\"}", "{\"id\":\"\\ud800\"}", "{\"schema\":1,\"id\":\"" + new string('a', 1 << 20) + "\"}", new string('[', 1 << 16), "\ufeff{}", "{\"schema\":1e400}", "/a?\ud800=1", "/\ud800/x", "/%ED%A0%80", "/a%",
        ];
        foreach (var text in hostile)
        {
            var asked = new Action[]
            {
                () => AppPaths.Problem(text), () => AppPaths.Target(origin, text), () => AppPaths.Target(origin, "/bookings/{id}", new Dictionary<string, string> { ["id"] = text }),
                () => AppPaths.Target(origin, "/bookings/{id}", new Dictionary<string, string> { ["id"] = System.Text.Json.JsonSerializer.Serialize(text) }),
                () => AppText.Shown(text), () => AppText.Shown(text, 3), () => AppActions.Read(text), () => AppTrusted.Read(text), () => AppCollection.Of(text), () => AppCollection.Names(AppCollection.Withheld, text),
                () => AppCollection.Given(text, AppActorRole.Writer), () => new AppCommand(text, [text]).Problem("What starts it"), () => new AppCommand(Tool, [text], ToolDigest).Problem("What starts it"),
                () => new AppCommand("{copy}/" + text, [], null).Problem("What starts it"), () => AppExecutables.Resolve(text, place.Checkouts, text), () => AppExecutables.Native(text), () => AppExecutables.DigestOf(text),
                () => AppPlaces.Misplaced(text, place.Checkouts, "The approved scenarios"), () => AppPlaces.Misplaced(place.RunFolder, [text], "The approved scenarios"), () => AppPlaces.Known([text]),
                () => store.Read(Owner, text), () => store.Read(Owner, text, 1), () => store.Use(Host, text, trusted, place.Run.Now), () => store.Diff(Owner, text, trusted, place.Run.Now),
                () => store.Propose(Writer, text, text, text), () => store.Propose(Writer, Booking(n => n["id"] = text), text, null), () => store.Propose(Writer, Booking(), "A reason.", null, text, [text]),
                () => store.Propose(Actor(text), Booking(n => n["id"] = "booking.other"), "A reason.", null), () => store.Propose(AppActor.ByPerson(text), Booking(n => n["id"] = "booking.other"), text, null),
                () => store.Approve(Owner, text, text, text, trusted, place.Run.Now), () => store.Approve(Owner, change.Id, text, "approval-2", trusted, place.Run.At(AppStage.Implementation)),
                () => store.Approve(Owner, change.Id, Nothing, text, trusted, place.Run.At(AppStage.Implementation)), () => store.Define(Owner, text, text, trusted, place.Run.At(AppStage.Planning), text, text, [text]),
                () => store.Complete(Host, text, place.Run.Now), () => store.Abandon(Host, text, place.Run.Now), () => store.Reject(Owner, text), () => store.Clear(Owner, text),
                () => store.Use(Host, Name, trusted, place.Run.With(new Dictionary<string, string> { [AppRunRecord.Key(Name, 1)] = text })),
                () => store.Reconcile(Host, place.Run.Holding(new ScenarioRef { Id = text, Version = 1, Digest = text, Role = text, Approval = text, By = text })),
                () => new AppScenarioStore(place.RunFolder, RunId, text, place.Checkouts).Latest(Host), () => AppExpect.Holds(System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(text)).RootElement, System.Text.Json.JsonDocument.Parse("1").RootElement),
            };
            for (var i = 0; i < asked.Length; i++)
            {
                // Nor is it worked on for long: a text is read in a time that goes with its length.
                var answer = Task.Run(asked[i]);
                var thrown = Record.Exception(() => Assert.True(answer.Wait(TimeSpan.FromSeconds(20)), "it was not answered in 20 seconds"));
                Assert.True(thrown == null, $"Asking number {i} failed on a text of {text.Length} characters beginning {AppText.Shown(text.Length > 40 ? text[..40] : text, 12)}: {thrown}");
            }
        }
        // And none of it destroyed what is approved: a reading of the run that names nothing of it set it aside, and the run's own reading puts it back.
        Assert.Equal(AppRefused.NotAsRecorded, Refused(store.Use(Host, Name, trusted, place.Run.Now)));
        Assert.Equal(1, Assert.Single(Ok(store.Reconcile(Host, place.Run.Now)).Restored).Spec.Version);
        Assert.Equal(1, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
    }

    // ================================================================ 7. where a path leads

    [Fact]
    public void A_path_is_read_until_nothing_in_it_is_encoded_and_a_scheme_is_looked_for_where_one_would_be_read()
    {
        static string Times(string text, int times) => times == 0 ? text : Times(text.Replace("%", "%25"), times - 1);
        var refused = new (string Path, string Code)[]
        {
            ("/a%3F/%2e%2e/admin", AppRefused.PathEscapes),                            // an encoded "?" ends nothing: what follows is still the path
            ("/a%3f/../admin", AppRefused.PathEscapes),
            ("/a%23/%2e%2e/admin", AppRefused.PathEscapes),
            ("/..;/admin", AppRefused.PathEscapes),                                    // a part's parameters are no part of its name
            ("/bookings/..;x=1/admin", AppRefused.PathEscapes),
            ("/bookings/%2e%2e;/admin", AppRefused.PathEscapes),
            ("/bookings/.;/admin", AppRefused.PathEscapes),
            ("/bookings/" + Times("%2e%2e", 3) + "/admin", AppRefused.PathEscapes),    // encoded four times over, and five, and eight
            ("/bookings/" + Times("%2e%2e", 4) + "/admin", AppRefused.PathEscapes),
            ("/bookings/" + Times("%2e%2e", AppPaths.MaxRounds - 1) + "/admin", AppRefused.PathEscapes),
            ("/bookings/" + Times("%41", AppPaths.MaxRounds), AppRefused.InvalidPath), // more times over than is read: refused, not passed on half read
            ("/bookings/" + Times("%2e%2e", AppPaths.MaxRounds + 3) + "/admin", AppRefused.InvalidPath),
            ("/go?next=" + Times("javascript%3Aalert(1)", 3), AppRefused.Script),
            ("/go?next=" + Times("%2f%2fexample.invalid", 3), AppRefused.PathEscapes),
            ("/redirect?to=//evil.example/x", AppRefused.ExternalUrl),                  // a query's values begin as no address does
            ("/redirect?to=https:/evil.example", AppRefused.ExternalUrl),
            ("/redirect?to=https:%5Cevil.example", AppRefused.PathEscapes),
            ("/redirect?to=HTTPS:/evil.example", AppRefused.ExternalUrl),
            ("/redirect?a=1&to=//evil.example", AppRefused.ExternalUrl),
            ("/redirect?to=%20//evil.example", AppRefused.ExternalUrl),
            ("/redirect?a=1%26to=//evil.example", AppRefused.ExternalUrl),             // a second value that only appears once it is read
            ("/redirect?//evil.example", AppRefused.ExternalUrl),
            ("/redirect?to=ftp:/evil.example/x", AppRefused.ExternalUrl),
            ("/redirect?u=http://evil.example", AppRefused.ExternalUrl),
            ("/go?next=data:text/html,x", AppRefused.Script),
            ("/go?next=VBScript:x", AppRefused.Script),
            ("/go?javascript:alert(1)", AppRefused.Script),
        };
        foreach (var (path, code) in refused) Assert.Equal((path, code), (path, AppPaths.Problem(path)?.Code));

        // A scheme is looked for where one would be read, and nowhere else: these are paths.
        foreach (var path in new[]
                 {
                     "/docs/typescript:intro", "/docs/javascript:the-good-parts", "/notes/data:2030", "/a/b:c", "/search?q=typescript:intro", "/search?q=what+is+javascript:", "/time?at=10:30", "/time?at=T10:30:00Z&zone=utc",
                     "/bookings?from=2030-01-15T09:00:00Z", "/x?ratio=3:2", "/a..b/c...d", "/bookings/..hidden", "/bookings;v=1/list", "/a%3Fb", "/100%25", "/100%2541", "/bookings/" + Times("%41", AppPaths.MaxRounds - 1),
                 })
            Assert.Equal((path, null), (path, AppPaths.Problem(path)?.Code));
    }

    // ================================================================ 8. where the store is

    [Fact]
    public void A_store_reached_by_a_drive_that_stands_for_a_worktree_is_inside_that_worktree()
    {
        using var place = new Place();
        using var drive = EngineeringJournalReviewTests.TrySubst(place.Worktree, out var root);
        output.WriteLine(drive != null ? "a substituted drive was made and tried" : "no drive letter could be substituted: not tried");
        Assert.True(drive != null || !OperatingSystem.IsWindows(), "subst needs no rights on Windows: a drive should have been had.");
        if (drive == null) return;

        foreach (var folder in new[] { root, root + "data", Path.Combine(root, "data", "engineering", "run1") })
        {
            var store = new AppScenarioStore(folder, RunId, AppCollection.Disclosed, place.Checkouts);
            Assert.Equal((folder, AppRefused.Misplaced), (folder, Refused(store.Define(Owner, Booking(), "approval-1", Trusted(), place.Run.At(AppStage.Planning)))));
            Assert.Equal(AppRefused.Misplaced, Refused(store.Latest(Host)));
            Assert.Equal(AppRefused.Misplaced, Refused(AppTrusted.Load(folder, place.Checkouts)));
        }
        Assert.Empty(Directory.GetFileSystemEntries(place.Worktree));
        // And the other way about: the work is done on the drive, and the store is in the folder the drive stands for.
        Assert.Equal(AppRefused.Misplaced, Refused(new AppScenarioStore(Path.Combine(place.Worktree, "data"), RunId, AppCollection.Disclosed, [root]).Latest(Host)));
        Assert.NotNull(AppPlaces.Misplaced(Path.Combine(place.Worktree, "data"), [root], "The approved scenarios"));
    }

    [Fact]
    public void A_worktree_nobody_passed_is_known_from_what_git_keeps_and_a_store_in_it_is_refused()
    {
        using var place = new Place();
        // A repository with a second worktree, as Git lays them out, of which only the first checkout is passed.
        var (git, other) = (Path.Combine(place.Repo, ".git"), Path.Combine(place.Root, "repo-eng-2"));
        Directory.CreateDirectory(Path.Combine(git, "worktrees", "eng-2"));
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(git, "worktrees", "eng-2", "gitdir"), Path.Combine(other, ".git") + "\n");
        File.WriteAllText(Path.Combine(git, "worktrees", "eng-2", "commondir"), "../..\n");
        File.WriteAllText(Path.Combine(other, ".git"), "gitdir: " + Path.Combine(git, "worktrees", "eng-2") + "\n");
        string[] passed = [place.Repo];

        Assert.Contains(AppPlaces.Known(passed), k => AppPlaces.Within(other, k) && AppPlaces.Within(k, other));
        foreach (var folder in new[] { Path.Combine(other, "data", "run1"), other, Path.Combine(git, "llamatree", "run1"), Path.Combine(place.Repo, "data") })
        {
            Assert.Equal((folder, AppRefused.Misplaced), (folder, Refused(new AppScenarioStore(folder, RunId, AppCollection.Disclosed, passed).Latest(Host))));
            Assert.Equal(AppRefused.Misplaced, Refused(AppTrusted.Load(folder, passed)));
        }
        // Passed the second worktree only, the first checkout and the repository's own folder are known the same way.
        Assert.Equal(AppRefused.Misplaced, Refused(new AppScenarioStore(Path.Combine(place.Repo, "data"), RunId, AppCollection.Disclosed, [other]).Latest(Host)));
        Assert.Equal(AppRefused.Misplaced, Refused(new AppScenarioStore(Path.Combine(git, "x"), RunId, AppCollection.Disclosed, [other]).Latest(Host)));
        // A folder beside them all, in no checkout, is where it may be.
        Assert.Empty(Ok(new AppScenarioStore(place.RunFolder, RunId, AppCollection.Disclosed, passed).Latest(Host)));
        // On Windows and on macOS a name in other capitals is the same folder; elsewhere it is another.
        var shouted = Path.Combine(place.Root, "REPO", "data");
        Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), AppPlaces.Within(shouted, place.Repo));
    }

    // ================================================================ 9. one definition of a whole number

    [Fact]
    public void A_count_the_reader_takes_is_a_count_the_comparison_holds()
    {
        static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;
        var list = Json("""[{ "kind": "a" }, { "kind": "b" }, { "kind": "a" }]""");

        foreach (var written in new[] { "3", "3.0", "3e0", "30e-1", "0.3e1", "3.000" })
        {
            // Read as a count …
            Assert.Equal((written, null), (written, Code(JsonNode.Parse(Booking(n => n["steps"]![1]!["expect"]!["json"]!["count"] = JsonNode.Parse($$"""{ "type": "array", "count": {{written}} }""")))!.AsObject())));
            // … it holds as that count.
            Assert.True(AppExpect.Holds(Json($$"""{ "type": "array", "count": {{written}} }"""), list), written);
            Assert.False(AppExpect.Holds(Json($$"""{ "type": "array", "count": {{written}} }"""), Json("[1, 2]")), written);
            Assert.Equal(3, AppExpect.Whole(Json(written)));
        }
        Assert.True(AppExpect.Holds(Json("""{ "type": "array", "count": 2.0, "where": { "kind": "a" } }"""), list));
        Assert.True(AppExpect.Holds(Json("""{ "type": "array", "count": 0e0, "where": { "kind": "z" } }"""), list));
        // What is no whole number is neither read nor held.
        foreach (var written in new[] { "2.5", "1e-1", "\"3\"", "true", "null", "1e400", "3000000000" })
        {
            Assert.Null(AppExpect.Whole(Json(written)));
            Assert.False(AppExpect.Holds(Json($$"""{ "type": "array", "count": {{written}} }"""), list), written);
        }
        Assert.Equal(AppRefused.InvalidExpectation, Code(JsonNode.Parse(Booking(n => n["steps"]![1]!["expect"]!["json"]!["count"] = JsonNode.Parse("""{ "type": "array", "count": 2.5 }""")))!.AsObject()));
        // A status is read the same way.
        Assert.Null(Code(JsonNode.Parse(Booking(n => n["steps"]![1]!["expect"]!["status"] = JsonNode.Parse("2e2")))!.AsObject()));
        // A property whose own name has a point in it can't be named: the point always parts two names.
        var reply = Json("""{ "a.b": 1, "a": { "b": 2 } }""");
        Assert.Equal("2", AppExpect.Field(reply, "a.b")!.Value.GetRawText());
    }

    // ================================================================ 10. what is waiting

    [Fact]
    public void What_one_writer_leaves_waiting_stands_in_nobodys_way_and_the_owner_can_clear_it_all()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        string Called(int n) => Booking(s => s["id"] = "booking.case-" + n);
        var second = Actor("worker:w2");

        for (var n = 0; n < AppScenarioStore.MaxProposalsEach; n++) Ok(store.Propose(Writer, Called(n), "Another case.", null));
        // That writer has as many waiting as one may; nobody else is held up by it.
        Assert.Equal(AppRefused.TooMany, Refused(store.Propose(Writer, Called(99), "One more.", null)));
        Ok(store.Propose(second, Called(100), "Mine.", null));
        Ok(store.Propose(Designer, Called(101), null, null));
        var mine = Ok(store.Propose(Owner, Called(102), null, null));
        Assert.Equal("booking.overlap", Ok(store.Define(Owner, Booking(), "approval-1", trusted, place.Run.At(AppStage.Planning))).Kept.Spec.Id);
        Assert.Equal("booking.page", Ok(store.Define(Designer, Page().ToJsonString(), "approval-2", trusted, place.Run.At(AppStage.Planning))).Kept.Spec.Id);
        // A change the writer takes back makes room for another of theirs.
        Ok(store.Reject(Writer, store.Proposals(Writer).First(p => p.By == Writer.Who).Id));
        Ok(store.Propose(Writer, Called(99), "One more.", null));

        // Only the owner clears: one actor's, or all of it, whatever state it is in.
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Clear(Designer)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Clear(Writer, second.Id)));
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Clear(Actor(ReferenceActor.Person))));   // saying one is the person makes nobody the owner
        var broken = store.Proposals(Owner).First(p => p.By == Writer.Who).Id;
        File.WriteAllText(Path.Combine(place.Scenarios(), "_proposals", broken, AppScenarioStore.ProposalFile), "{");
        Assert.Equal(AppScenarioStore.MaxProposalsEach - 1, Ok(store.Clear(Owner, Writer.Id)).Count);
        Assert.Equal(6, Directory.GetDirectories(Path.Combine(place.Scenarios(), "_proposals")).Length);   // five of others', and the one that can't be read, which is nobody's by name
        Assert.DoesNotContain(store.Proposals(Owner), p => p.By == Writer.Who);
        Assert.Contains(store.Proposals(Owner), p => p.Id == mine.Id);
        Ok(store.Clear(Owner));
        Assert.Empty(store.Proposals(Owner));
        Assert.Empty(Directory.GetDirectories(Path.Combine(place.Scenarios(), "_proposals")));
        // Nothing approved was touched by any of it, and there was nothing: the approvals given were never recorded by a run.
        Assert.Empty(Ok(store.Latest(Host)));
    }
}
