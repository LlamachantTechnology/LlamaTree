using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>
/// What a scenario was approved to run with (the profile, the driver and the fixture, by one digest) is part of
/// the run's own record of the approval: kept with the reference, part of what makes two approvals differ, read by
/// the scenario store from the run and from nowhere else, and never dropped by a LlamaTree that doesn't know it.
/// </summary>
public class EngineeringApplicationIdentityTests
{
    private static string Environment(char with) => "sha256:" + new string(with, 64);

    /// <summary>The booking scenario as approved, with what it runs with.</summary>
    private static ScenarioRef With(string? identity)
    {
        var scenario = Scenario();
        scenario.Identity = identity;
        return scenario;
    }

    private static async Task<EngineeringCoordinator> RunAsync()
    {
        var run = new EngineeringCoordinator(NewRun(), Scheduler(), save: null);
        Ok(await run.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
        return run;
    }

    [Fact]
    public async Task What_a_scenario_runs_with_is_kept_with_its_approval_and_another_is_another_approval()
    {
        await using var run = await RunAsync();
        var (first, second) = (AppPinned.IdentityOf(Scenario().Digest, Environment('a')), AppPinned.IdentityOf(Scenario().Digest, Environment('b')));

        // It is a digest, or it is not there.
        Assert.NotNull(With("booking.overlap with the default profile").Problem);
        Refused(EngineeringReferences.InvalidReference, await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, 0, With("the default profile"))));
        Assert.Null(run.Run.References);

        Ok(await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, 0, With(first))));
        Assert.Equal(first, Assert.Single(EngineeringReferences.Approved(run.Run)).Identity);
        // The very approval again, under another request: it is there, and nothing changes.
        Ok(await run.SendAsync(new ApproveScenario("approve-1-again", ReferenceActor.Person, 1, With(first))));
        Assert.Equal((1, 1), (run.Run.References!.Revision, run.Run.References.Scenarios.Count));

        // The same scenario, version and digest to run with something else is not the approval that is there. It is a new
        // one, and is held to everything an approval is: who may give it, and that it was decided on the run as it is now.
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-2", "worker:" + Go(run.Run).WorkerId, 1, With(second))));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Host, 1, With(second))));
        Refused(EngineeringReferences.NotAllowed, await run.SendAsync(new ApproveScenario("approve-2", "worker:designer", 1, With(second))));
        Refused(EngineeringReferences.StaleReferences, await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, 0, With(second))));
        Assert.Equal(first, Assert.Single(EngineeringReferences.Approved(run.Run)).Identity);
        Ok(await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, 1, With(second))));
        // Nothing was written over: both approvals are in the run's record, and the last one holds.
        Assert.Equal((2, 2), (run.Run.References.Revision, run.Run.References.Scenarios.Count));
        Assert.Equal([first, second], run.Run.References.Scenarios.Select(s => s.Identity));
        Assert.Equal(second, Assert.Single(EngineeringReferences.Approved(run.Run)).Identity);
        // The same request id with another identity is another request.
        Refused("request_reused", await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, 2, With(first))));
    }

    [Fact]
    public async Task The_scenario_store_reads_what_each_approval_runs_with_from_the_run_itself()
    {
        await using var run = await RunAsync();
        var identity = AppPinned.IdentityOf(Scenario().Digest, Environment('a'));
        Ok(await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, 0, With(identity))));

        var record = AppRunRecord.Of(run.Run);
        var approved = Assert.Single(record.Approved);
        Assert.Equal((1, identity), (record.Revision, record.Identity(approved)));
        Assert.Equal(identity, record.Identities[AppRunRecord.Key(approved.Id, approved.Version)]);
        // A map kept beside the run is still taken as it is given, for whoever still keeps one.
        Assert.Null(AppRunRecord.Of(run.Run, new Dictionary<string, string>()).Identity(approved));

        // Approved again to run with something else: the run's record says the last.
        var other = AppPinned.IdentityOf(Scenario().Digest, Environment('b'));
        Ok(await run.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, 1, With(other))));
        Assert.Equal(other, AppRunRecord.Of(run.Run).Identity(EngineeringReferences.Approved(run.Run).Single()));
    }

    [Fact]
    public async Task An_approval_kept_before_this_still_reads_and_is_good_for_nothing_but_being_known()
    {
        await using var run = await RunAsync();
        Ok(await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, 0, Scenario())));
        // As a LlamaTree before this wrote it: version 1 of the references, and no word of what the scenario runs with.
        var file = JsonSerializer.SerializeToNode(run.Run, EngineeringRun.Json)!.AsObject();
        file["references"]!["version"] = 1;
        file["references"]!["scenarios"]![0]!.AsObject().Remove("identity");
        var older = JsonSerializer.Deserialize<EngineeringRun>(file.ToJsonString(), EngineeringRun.Json)!;

        var kept = Assert.Single(EngineeringReferences.Approved(older));
        Assert.Equal((null, null, 1), (kept.Problem, kept.Identity, older.References!.Version));
        Assert.Null(AppRunRecord.Of(older).Identity(kept));   // which is what the store refuses to run a scenario on

        // Approved to run with something, by who may: that is a new approval, and the run's references are from then on
        // of the version that knows the field, so that a LlamaTree that doesn't leaves the run alone and never writes it without.
        await using var again = new EngineeringCoordinator(older, Scheduler(), save: null);
        var identity = AppPinned.IdentityOf(Scenario().Digest, Environment('a'));
        Ok(await again.SendAsync(new ApproveScenario("approve-2", ReferenceActor.Person, 1, With(identity))));
        Assert.Equal((2, RunReferences.CurrentVersion, identity), (RunReferences.CurrentVersion, again.Run.References!.Version, EngineeringReferences.Approved(again.Run).Single().Identity));
    }

    [Fact]
    public async Task A_llamatree_that_does_not_know_the_field_is_refused_the_run_and_not_given_it_without()
    {
        // What a LlamaTree before this goes by: a run whose references are of a version above its own (which was 1) is not
        // opened as the shape it knows, and never saved over. This one writes 2 wherever it changes a run's references.
        using var temp = new TempFolder();
        var store = new EngineeringStore(temp.Path);
        await using (var run = new EngineeringCoordinator(NewRun(), Scheduler(), save: store.SaveAsync))
        {
            Ok(await run.SendAsync(new SubmitPlan("p1", 0, Plan("a"))));
            Ok(await run.SendAsync(new ApproveScenario("approve-1", ReferenceActor.Person, 0, With(AppPinned.IdentityOf(Scenario().Digest, Environment('a'))))));
        }
        var path = store.PathOf("run1");
        var written = JsonNode.Parse(File.ReadAllText(path))!["references"]!;
        Assert.Equal(2, (int)written["version"]!);
        Assert.StartsWith("sha256:", (string)written["scenarios"]![0]!["identity"]!);

        // The reader that doesn't know: this LlamaTree, faced with references one version above its own, as a LlamaTree
        // before this is faced with these. It neither opens the run nor writes over it, in the file or in the copy before it.
        var (mine, none) = store.Load();
        Assert.Empty(none);
        var newer = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        newer["references"]!["version"] = RunReferences.CurrentVersion + 1;
        newer["references"]!["scenarios"]![0]!["somethingNewer"] = "kept";
        foreach (var onlyTheCopy in new[] { false, true })
        {
            File.WriteAllText(path, newer.ToJsonString());
            if (onlyTheCopy) File.Move(path, path + ".bak", overwrite: true);
            var at = onlyTheCopy ? path + ".bak" : path;
            var (runs, problems) = store.Load();
            Assert.Empty(runs);
            Assert.Contains("newer LlamaTree", Assert.Single(problems));
            Assert.Throws<InvalidOperationException>(() => store.Save(mine.Single()));
            Assert.Contains("somethingNewer", File.ReadAllText(at));
        }
    }
}
