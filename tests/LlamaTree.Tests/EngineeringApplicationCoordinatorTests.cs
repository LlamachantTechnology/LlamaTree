using System.Text.Json;
using LlamaTree.Teams.Engineering;
using static LlamaTree.Tests.EngineeringDecisionTests;

namespace LlamaTree.Tests;

public class EngineeringApplicationCoordinatorTests
{
    private static ScenarioRef Scenario(int version = 1, bool required = true) => new()
    {
        Id = "booking.overlap", Version = version, Required = required, Role = "owner", Approval = "owner-approval",
        Digest = "sha256:" + new string('a', 64), Identity = "sha256:" + new string('b', 64),
    };

    [Fact]
    public void A_required_scenario_without_proof_revokes_a_green_result_and_the_saved_take_command()
    {
        var run = Finished(1);
        run.Landings.Add(KeptAsVerified(run));
        Assert.Equal(ResultLabel.Verified, ResultDecision.Of(run).Label);
        Assert.NotNull(EngineeringBoard.Offer(run)?.Command);
        run.References = new() { Scenarios = [Scenario()] };
        var result = ResultDecision.Of(run);
        Assert.Equal(CheckFact.Passed, result.Checks);
        Assert.NotEqual(ResultLabel.Verified, result.Label);
        Assert.Null(EngineeringBoard.Offer(run)?.Command);
        Assert.Null(EngineeringBoard.Offer(JsonSerializer.Deserialize<EngineeringRun>(JsonSerializer.Serialize(run, EngineeringRun.Json), EngineeringRun.Json)!)?.Command);
    }

    [Fact]
    public void A_changed_approval_or_requirement_invalidates_the_decision_even_with_the_same_checks()
    {
        var run = Finished(1);
        var task = run.Tasks.Single(t => t.Kind == TaskKind.Verification);
        DecisionBinding Now() => DecisionBinding.Of(run, task);
        var old = Now();
        run.References = new() { Scenarios = [Scenario()] };
        var seen = Now();
        Assert.NotEqual(old.Key, seen.Key);
        Assert.Equal(seen, DecisionBinding.Read(JsonSerializer.SerializeToElement(new { seen = seen.ToJson() })));
        run.References.Scenarios.Add(Scenario(2));
        Assert.NotEqual(seen.Key, Now().Key);
        var revised = Now();
        run.References.Scenarios.Add(Scenario(3, false));
        Assert.NotEqual(revised.Key, Now().Key);
        Assert.NotEqual(old.Key, Now().Key);
    }
}
