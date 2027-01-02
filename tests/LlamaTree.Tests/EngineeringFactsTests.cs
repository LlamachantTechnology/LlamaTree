using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// The facts a decision can use, kept apart: the result as it stands here, what the running application showed, what
/// GitHub says now, and whether one action is authorized. One form to compare and fingerprint them by
/// (<see cref="Canonical"/>), and one place that says what the four come to together (<see cref="FactsDecision"/>):
/// "not configured", "not known" and "no" are three things everywhere, and nothing GitHub or the application says
/// raises what the result is called here.
/// </summary>
public class EngineeringFactsTests
{
    // ---- one form to compare by ----

    [Fact]
    public void The_canonical_form_is_the_same_whatever_order_the_properties_were_written_in()
    {
        var one = JsonNode.Parse("""{ "b": 1, "a": { "d": null, "c": [2, 1] } }""");
        var other = JsonNode.Parse("""{"a":{"c":[2,1],"d":null},"b":1}""");

        Assert.Equal("""{"a":{"c":[2,1],"d":null},"b":1}""", Canonical.Text(one));
        Assert.Equal(Canonical.Text(one), Canonical.Text(other));
        // A list keeps its order: which is first is part of what it says.
        Assert.NotEqual(Canonical.Text(one), Canonical.Text(JsonNode.Parse("""{"a":{"c":[1,2],"d":null},"b":1}""")));
        // Something absent is written as absent, and isn't the same as something left out.
        Assert.NotEqual(Canonical.Text(one), Canonical.Text(JsonNode.Parse("""{"a":{"c":[2,1]},"b":1}""")));
    }

    [Theory]
    [InlineData("1.0", "1")]
    [InlineData("1e2", "100")]
    [InlineData("-0", "0")]
    [InlineData("-0.0", "0")]
    [InlineData("1.50", "1.5")]
    [InlineData("0.1", "0.1")]
    [InlineData("409", "409")]
    [InlineData("-12", "-12")]
    public void A_number_is_written_one_way_however_it_was_spelled(string written, string canonical) =>
        Assert.Equal(canonical, Canonical.Text(JsonNode.Parse(written)));

    [Fact]
    public void A_text_is_written_one_way_however_it_was_escaped()
    {
        Assert.Equal(Canonical.Text(JsonNode.Parse("\"caf\\u00e9 \\/ \\u0041\"")), Canonical.Text(JsonNode.Parse("\"café / A\"")));
        Assert.Equal("\"caf\u00e9 / A\"", Canonical.Text(JsonNode.Parse("\"caf\\u00e9 \\/ \\u0041\"")));
        // A quote, a backslash and what can't be seen are the only things escaped.
        Assert.Equal("\"a\\\"b\\\\c\\u000ad\\u0009\"", Canonical.Text(JsonValue.Create("a\"b\\c\nd\t")));
        Assert.Equal("null", Canonical.Text(null));
    }

    [Fact]
    public void A_digest_is_of_the_canonical_bytes_and_of_what_kind_of_record_they_are()
    {
        var node = JsonNode.Parse("""{ "b": 1, "a": null }""");
        var expected = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("appSpec\n{\"a\":null,\"b\":1}")));

        Assert.Equal(expected, Canonical.Digest("appSpec", node));
        Assert.Equal(Canonical.Digest("appSpec", node), Canonical.Digest("appSpec", JsonNode.Parse("""{"a":null,"b":1}""")));
        // The same contents as another kind of record are another thing.
        Assert.NotEqual(Canonical.Digest("appSpec", node), Canonical.Digest("prLink", node));
        Assert.True(Canonical.IsDigest(expected));
        Assert.False(Canonical.IsDigest(expected[..20]));
        Assert.False(Canonical.IsDigest(expected.ToUpperInvariant()));
        Assert.False(Canonical.IsDigest(null));
    }

    [Theory]
    [InlineData("7c1e9a4b5d2f8061a3c4e5f60718293a4b5c6d7e", true)]                            // SHA-1, in full
    [InlineData("7c1e9a4b5d2f8061a3c4e5f60718293a4b5c6d7e7c1e9a4b5d2f8061a3c4e5f6", true)]    // SHA-256, in full
    [InlineData("7c1e9a4b5d2f", false)]                                                        // a short name is for showing only
    [InlineData("7C1E9A4B5D2F8061A3C4E5F60718293A4B5C6D7E", false)]                            // git writes lower case
    [InlineData("main", false)]
    [InlineData("refs/heads/main", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_full_object_id_is_an_identity(string? id, bool full) => Assert.Equal(full, GitIds.Full(id));

    [Fact]
    public void A_short_name_is_for_showing_and_is_never_read_back_as_an_identity()
    {
        var shown = GitIds.Short("7c1e9a4b5d2f8061a3c4e5f60718293a4b5c6d7e");

        Assert.Equal("7c1e9a4b5d2f", shown);
        Assert.False(GitIds.Full(shown));
        Assert.Equal("none", GitIds.Short(null));
    }

    // ---- the whole set of files ----

    [Fact]
    public void Every_file_of_the_set_is_listed_and_reads_to_the_fingerprint_the_set_says()
    {
        var listed = FactFixtures.Listed();
        var files = Directory.GetFiles(FactFixtures.Folder(), "*.json", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(FactFixtures.Folder(), f).Replace('\\', '/')).Where(f => f != "fixtures.json").Order(StringComparer.Ordinal).ToList();

        Assert.Equal(files, [.. listed.Select(f => f.File).Concat(FactFixtures.Refused().Select(f => f.File)).Order(StringComparer.Ordinal)]);
        foreach (var (file, record, fingerprint) in listed)
        {
            var read = FactFixtures.Read(record, FactFixtures.Text(file));
            Assert.True(read.Problem == null, $"{file}: {read.Problem}: {read.Why}");
            Assert.Equal((file, fingerprint), (file, read.Fingerprint));
        }
    }

    [Fact]
    public void Every_file_of_the_set_reads_the_same_after_it_is_written_again()
    {
        foreach (var (file, record, _) in FactFixtures.Listed())
        {
            var first = FactFixtures.Read(record, FactFixtures.Text(file));
            var second = FactFixtures.Read(record, first.Written!);

            Assert.True(second.Problem == null, $"{file}: {second.Problem}: {second.Why}");
            Assert.Equal((file, first.Fingerprint, first.Written), (file, second.Fingerprint, second.Written));
        }
    }

    [Fact]
    public void Every_file_of_the_set_that_must_not_be_read_is_refused_for_the_problem_the_set_says()
    {
        foreach (var (file, record, problem) in FactFixtures.Refused())
        {
            var read = FactFixtures.Read(record, FactFixtures.Text(file));

            Assert.Null(read.Fingerprint);
            Assert.Equal((file, problem), (file, read.Problem));
            Assert.False(string.IsNullOrWhiteSpace(read.Why), file);
        }
    }

    [Fact]
    public void A_record_of_a_newer_version_is_refused_in_words_and_never_read_as_this_one()
    {
        foreach (var (file, record, _) in FactFixtures.Listed())
        {
            var node = FactFixtures.Node(file);
            node["schema"] = 2;
            var read = FactFixtures.Read(record, node.ToJsonString());

            Assert.Equal((file, FactProblem.Newer), (file, read.Problem));
            Assert.Contains("newer", read.Why);
            Assert.Contains("2", read.Why);

            // A version there never was is refused too, and isn't called newer.
            node["schema"] = 0;
            Assert.Equal((file, FactProblem.Version), (file, FactFixtures.Read(record, node.ToJsonString()).Problem));
            // And one with no version at all says nothing of what shape it is.
            node.Remove("schema");
            Assert.Equal((file, FactProblem.Missing), (file, FactFixtures.Read(record, node.ToJsonString()).Problem));
        }
    }

    [Fact]
    public void A_record_with_a_property_twice_or_one_it_doesnt_know_is_refused()
    {
        foreach (var (file, record, _) in FactFixtures.Listed())
        {
            var text = FactFixtures.Text(file);
            // The same property again, first in the file: whichever of the two a reader took, the other is lost.
            var twice = "{ \"schema\": 1," + text[(text.IndexOf('{') + 1)..];
            Assert.Equal((file, FactProblem.Duplicate), (file, FactFixtures.Read(record, twice).Problem));

            var node = FactFixtures.Node(file);
            node["somethingNew"] = true;
            Assert.Equal((file, FactProblem.Unknown), (file, FactFixtures.Read(record, node.ToJsonString()).Problem));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{ \"schema\": 1 } trailing")]
    [InlineData("{ \"schema\": 1, }")]
    public void What_is_not_one_whole_json_object_is_refused(string text)
    {
        foreach (var record in FactFixtures.Listed().Select(f => f.Record).Distinct())
            Assert.Equal((record, FactProblem.NotJson), (record, FactFixtures.Read(record, text).Problem));
    }

    [Fact]
    public void A_text_that_isnt_unicode_or_a_file_nested_deeper_than_any_record_is_refused_and_never_thrown()
    {
        // Half of a pair: there is no one way to write it, so it has no place in what is compared byte for byte.
        var half = FactFixtures.Text(FactFixtures.BookingSpec).Replace("\"/bookings\"", "\"/bookings\\ud800\"");
        Assert.NotEqual(FactFixtures.Text(FactFixtures.BookingSpec), half);
        Assert.Equal(FactProblem.Invalid, FactFixtures.Read("appSpec", half).Problem);

        var deep = FactFixtures.Node(FactFixtures.BookingSpec);
        deep["steps"]![0]!["body"] = JsonNode.Parse(string.Concat(Enumerable.Repeat("[", 64)) + string.Concat(Enumerable.Repeat("]", 64)), documentOptions: new() { MaxDepth = 256 });
        Assert.Equal(FactProblem.NotJson, FactFixtures.Read("appSpec", deep.ToJsonString(new() { MaxDepth = 256 })).Problem);
        Assert.Equal(FactProblem.NotJson, FactFixtures.Read("appSpec", null!).Problem);
    }

    // ---- three things that are never one: not configured, not known, no ----

    [Fact]
    public void Not_configured_not_known_and_negative_are_three_different_things_for_each_fact()
    {
        Assert.Equal(FactClass.NotConfigured, AppFact.Class(AppFact.NotConfigured));
        Assert.Equal(FactClass.Negative, AppFact.Class(AppFact.Failed));
        Assert.Equal(FactClass.Positive, AppFact.Class(AppFact.Passed));
        foreach (var unknown in new[] { AppFact.Pending, AppFact.Inconclusive, AppFact.Cancelled, AppFact.Stale, "somethingElse" })
            Assert.Equal((unknown, FactClass.Unknown), (unknown, AppFact.Class(unknown)));

        Assert.Equal(FactClass.NotConfigured, HostedFact.Class(HostedFact.NotLinked));
        Assert.Equal(FactClass.Negative, HostedFact.Class(HostedFact.Failing));
        Assert.Equal(FactClass.Positive, HostedFact.Class(HostedFact.Passing));
        foreach (var unknown in new[] { HostedFact.Pending, HostedFact.Stale, HostedFact.Unknown, "somethingElse" })
            Assert.Equal((unknown, FactClass.Unknown), (unknown, HostedFact.Class(unknown)));

        Assert.Equal(FactClass.NotConfigured, AuthorityFact.Class(AuthorityFact.NotAsked));
        Assert.Equal(FactClass.Negative, AuthorityFact.Class(AuthorityFact.Denied));
        Assert.Equal(FactClass.Positive, AuthorityFact.Class(AuthorityFact.Held));
        foreach (var unknown in new[] { AuthorityFact.Unknown, "somethingElse" })
            Assert.Equal((unknown, FactClass.Unknown), (unknown, AuthorityFact.Class(unknown)));

        Assert.Equal(4, new[] { FactClass.NotConfigured, FactClass.Unknown, FactClass.Negative, FactClass.Positive }.Distinct().Count());
    }

    [Fact]
    public void The_three_are_told_apart_in_what_a_decision_says_and_does()
    {
        var notConfigured = Decide(app: AppVerdict.NotConfigured);
        var unknown = Decide(app: App(Scenario(AppFact.Inconclusive, why: "the browser couldn't be started")));
        var negative = Decide(app: App(Failed()));

        Assert.Equal(3, new[] { notConfigured.App, unknown.App, negative.App }.Distinct().Count());
        Assert.Equal(3, new[] { notConfigured.AppText, unknown.AppText, negative.AppText }.Distinct().Count());
        Assert.Equal(3, new[] { notConfigured.Next, unknown.Next, negative.Next }.Distinct().Count());
        // Nothing configured asks nothing; not known and no both withhold, each for its own reason.
        Assert.Empty(notConfigured.Withheld);
        Assert.NotEqual(unknown.Withheld.Select(w => w.Why), negative.Withheld.Select(w => w.Why));

        var notLinked = Decide(hosted: HostedState.NotLinked);
        var hostedUnknown = Decide(hosted: new HostedState(HostedFact.Unknown, "the checks couldn't all be read"));
        var red = Decide(hosted: new HostedState(HostedFact.Failing, "test (macos-arm) failed"));

        Assert.Equal(3, new[] { notLinked.HostedText, hostedUnknown.HostedText, red.HostedText }.Distinct().Count());
        Assert.Null(notLinked.HostedText);
        Assert.False(notLinked.Withholds(Withholding.RemoteReady));
        Assert.True(hostedUnknown.Withholds(Withholding.RemoteReady));
        Assert.True(red.Withholds(Withholding.RemoteReady));
        Assert.NotEqual(hostedUnknown.Withheld.Single(w => w.What == Withholding.RemoteReady).Why, red.Withheld.Single(w => w.What == Withholding.RemoteReady).Why);

        var notAsked = Decide(authority: null);
        var unconfirmed = Decide(authority: Confirmation with { State = AuthorityFact.Unknown });
        var denied = Decide(authority: Confirmation with { State = AuthorityFact.Denied });

        Assert.Equal((PublicationFact.NotAsked, AuthorityFact.NotAsked), (notAsked.Publication, notAsked.Authority));
        Assert.Equal((PublicationFact.Withheld, AuthorityFact.Unknown), (unconfirmed.Publication, unconfirmed.Authority));
        Assert.Equal((PublicationFact.Withheld, AuthorityFact.Denied), (denied.Publication, denied.Authority));
        Assert.False(notAsked.Withholds(Withholding.Publication));
        Assert.NotEqual(unconfirmed.Withheld.Single(w => w.What == Withholding.Publication).Why, denied.Withheld.Single(w => w.What == Withholding.Publication).Why);
    }

    // ---- the decision: one row of the plan's table each ----

    private const string ScenarioId = "booking.overlap", Key = "booking.overlap|1|sha256:evidence1|unchanged/json.count";
    private static readonly string[] Labels = [ResultLabel.Verified, ResultLabel.ChecksPassed, ResultLabel.Accepted, ResultLabel.None];
    private static readonly string[] HostedStates = [HostedFact.NotLinked, HostedFact.Passing, HostedFact.Failing, HostedFact.Pending, HostedFact.Stale, HostedFact.Unknown];

    private static ActionAuthority Confirmation => new(ActionOperation.Push, AuthorizationKind.Confirmation, AuthorityFact.Held, "confirmation-1", ActionOperation.Push);
    private static ActionAuthority Grant => new(ActionOperation.Push, AuthorizationKind.Grant, AuthorityFact.Held, "grant-1", ActionOperation.Push);

    private static AppVerdict App(params ScenarioFact[] scenarios) => new(true, scenarios);
    private static ScenarioFact Scenario(string state, bool required = true, string? why = null, string id = ScenarioId) => new(id, required, state, why);
    private static ScenarioFact Failed(bool required = true, bool eligible = true, string key = Key) =>
        new(ScenarioId, required, AppFact.Failed, "the list holds two bookings after an overlapping one was sent", "unchanged/json.count", "1", "2", eligible, key);

    private static FactsDecision Decide(string local = ResultLabel.Verified, AppVerdict? app = null, HostedState? hosted = null, ActionAuthority? authority = null, params LocalException[] exceptions) =>
        FactsDecision.Of(new EngineeringFacts(new LocalResult(local, exceptions), app ?? AppVerdict.NotConfigured, hosted ?? HostedState.NotLinked, authority));

    [Fact]
    public void With_no_application_test_and_no_pull_request_everything_is_as_it_was()
    {
        foreach (var label in Labels)
        {
            var d = Decide(label);

            Assert.Equal(label, d.Label);
            Assert.Equal((AppFact.NotConfigured, HostedFact.NotLinked, AuthorityFact.NotAsked), (d.App, d.Hosted, d.Authority));
            // Neither is shown at all: not "App passed", not "GitHub passed", not that either is missing.
            Assert.Null(d.AppText);
            Assert.Null(d.HostedText);
            Assert.Empty(d.Withheld);
            Assert.Empty(d.Notes);
            Assert.Equal((PublicationFact.NotAsked, NextAction.None), (d.Publication, d.Next));
            var said = d.ToJson().ToJsonString();
            Assert.DoesNotContain("App passed", said);
            Assert.DoesNotContain("GitHub passed", said);
        }
    }

    [Fact]
    public void A_required_scenario_that_passes_leaves_the_result_called_what_it_was_and_never_makes_it_verified()
    {
        foreach (var label in Labels)
        {
            var d = Decide(label, App(Scenario(AppFact.Passed)));

            // Everything the result needed before, it still needs: the application passing adds nothing to it.
            Assert.Equal(label, d.Label);
            Assert.Equal(AppFact.Passed, d.App);
            Assert.StartsWith("App passed", d.AppText);
            Assert.False(d.Withholds(Withholding.Verified));
            Assert.False(d.Withholds(Withholding.Offer));
        }
    }

    [Theory]
    [InlineData(true, NextAction.Repair)]    // a new failure that was seen again: for a bounded repair
    [InlineData(false, NextAction.Review)]   // one that isn't known to be new, or to be steady: for the person
    public void A_required_scenario_that_fails_says_what_was_expected_and_seen_and_blocks_the_offer_and_publication(bool eligible, string next)
    {
        var d = Decide(app: App(Scenario(AppFact.Passed, id: "booking.adjacent"), Failed(eligible: eligible)), hosted: new HostedState(HostedFact.Failing), authority: Grant);

        Assert.Equal(ResultLabel.ChecksPassed, d.Label);
        Assert.Equal(AppFact.Failed, d.App);
        Assert.StartsWith("App failed", d.AppText);
        Assert.Contains(d.Notes, n => n.Contains(ScenarioId) && n.Contains("unchanged/json.count") && n.Contains("expected 1") && n.Contains("saw 2"));
        Assert.True(d.Withholds(Withholding.Verified));
        Assert.True(d.Withholds(Withholding.Offer));
        Assert.True(d.Withholds(Withholding.Publication));
        Assert.Equal((PublicationFact.Withheld, next), (d.Publication, d.Next));

        // The person's own confirmation doesn't publish it either, while it stands as it is.
        Assert.Equal(PublicationFact.Withheld, Decide(app: App(Failed(eligible: eligible)), hosted: new HostedState(HostedFact.Failing), authority: Confirmation).Publication);
    }

    [Theory]
    [InlineData(AppFact.Pending, NextAction.Wait)]
    [InlineData(AppFact.Inconclusive, NextAction.Recheck)]
    [InlineData(AppFact.Cancelled, NextAction.Recheck)]
    [InlineData(AppFact.Stale, NextAction.Recheck)]
    public void A_required_scenario_that_isnt_known_says_what_is_missing_and_is_never_sent_to_a_writer(string state, string next)
    {
        var d = Decide(app: App(Scenario(state, why: "the browser couldn't be started")), authority: Grant);

        Assert.Equal(ResultLabel.ChecksPassed, d.Label);
        Assert.Equal(state, d.App);
        Assert.StartsWith("App not shown", d.AppText);
        Assert.Contains(d.Notes, n => n.Contains(ScenarioId) && n.Contains("the browser couldn't be started"));
        Assert.True(d.Withholds(Withholding.Verified));
        Assert.True(d.Withholds(Withholding.Offer));
        Assert.Equal((PublicationFact.Withheld, next), (d.Publication, d.Next));
        Assert.NotEqual(NextAction.Repair, d.Next);

        // A failure beside it is still a failure, and is said as one: what isn't known doesn't hide it.
        var both = Decide(app: App(Scenario(state, why: "the browser couldn't be started"), Failed() with { Id = "booking.same" }));
        Assert.Equal(AppFact.Failed, both.App);
        Assert.Contains(both.Notes, n => n.Contains("the browser couldn't be started"));
        Assert.Contains(both.Notes, n => n.Contains("booking.same"));
    }

    [Fact]
    public void Application_tests_that_are_configured_with_no_scenario_show_nothing()
    {
        var d = Decide(app: App());

        Assert.Equal((AppFact.Inconclusive, ResultLabel.ChecksPassed), (d.App, d.Label));
        Assert.True(d.Withholds(Withholding.Verified));
        Assert.True(d.Withholds(Withholding.Offer));
    }

    [Fact]
    public void An_optional_scenario_that_fails_is_a_warning_that_a_person_has_to_see_before_anything_is_published_unattended()
    {
        var app = App(Scenario(AppFact.Passed, id: "booking.adjacent"), Failed(required: false));
        var d = Decide(app: app, hosted: new HostedState(HostedFact.Failing), authority: Grant);

        // The policy stated for it is kept: it is optional, and the result is called what it was.
        Assert.Equal((ResultLabel.Verified, AppFact.Passed), (d.Label, d.App));
        Assert.False(d.Withholds(Withholding.Verified));
        Assert.False(d.Withholds(Withholding.Offer));
        // And it is never passed over in silence.
        Assert.Contains(d.Notes, n => n.Contains("optional", StringComparison.OrdinalIgnoreCase) && n.Contains(ScenarioId) && n.Contains("expected 1") && n.Contains("saw 2"));
        Assert.True(d.Withholds(Withholding.Unattended));
        Assert.Equal((PublicationFact.Withheld, NextAction.Review), (d.Publication, d.Next));

        // With the person's own confirmation, which is them seeing it, it can go.
        Assert.Equal(PublicationFact.Attended, Decide(app: app, hosted: new HostedState(HostedFact.Failing), authority: Confirmation).Publication);

        // With nothing required at all, nothing is said to have passed.
        var none = Decide(app: App(Failed(required: false)));
        Assert.Equal(AppFact.NoneRequired, none.App);
        Assert.DoesNotContain("passed", none.AppText);
    }

    [Theory]
    [InlineData(HostedFact.Failing, true)]    // a red head can be put right by a push that is permitted
    [InlineData(HostedFact.Pending, true)]
    [InlineData(HostedFact.Stale, false)]     // what the remote holds now isn't known, so nothing can be sent against it
    [InlineData(HostedFact.Unknown, false)]
    public void A_result_that_passes_here_with_a_pull_request_that_isnt_green_keeps_its_history_and_isnt_called_ready_there(string hosted, bool mayPush)
    {
        var d = Decide(app: App(Scenario(AppFact.Passed)), hosted: new HostedState(hosted, "as GitHub was last seen"));

        Assert.Equal(ResultLabel.Verified, d.Label);
        Assert.Equal(hosted, d.Hosted);
        Assert.NotNull(d.HostedText);
        Assert.DoesNotContain("GitHub passed", d.HostedText);
        Assert.False(d.RemoteReady);
        Assert.True(d.Withholds(Withholding.RemoteReady));
        Assert.False(d.Withholds(Withholding.Verified));
        Assert.False(d.Withholds(Withholding.Offer));
        // Nothing was asked, so nothing is sent.
        Assert.Equal(PublicationFact.NotAsked, d.Publication);

        var confirmed = Decide(app: App(Scenario(AppFact.Passed)), hosted: new HostedState(hosted), authority: Confirmation);
        var granted = Decide(app: App(Scenario(AppFact.Passed)), hosted: new HostedState(hosted), authority: Grant);
        Assert.Equal(mayPush ? PublicationFact.Attended : PublicationFact.Withheld, confirmed.Publication);
        Assert.Equal(mayPush ? PublicationFact.Unattended : PublicationFact.Withheld, granted.Publication);
        Assert.Equal(mayPush ? NextAction.Publish : NextAction.Refresh, confirmed.Next);
        // A push that went is not GitHub passing: the result still isn't called ready there.
        Assert.False(confirmed.RemoteReady);
        Assert.False(granted.RemoteReady);
    }

    [Fact]
    public void Only_a_verified_result_with_a_green_pull_request_is_called_ready_there()
    {
        Assert.True(Decide(app: App(Scenario(AppFact.Passed)), hosted: new HostedState(HostedFact.Passing)).RemoteReady);
        Assert.True(Decide(hosted: new HostedState(HostedFact.Passing)).RemoteReady);
        Assert.False(Decide(ResultLabel.ChecksPassed, hosted: new HostedState(HostedFact.Passing)).RemoteReady);
        Assert.False(Decide(hosted: HostedState.NotLinked).RemoteReady);
    }

    [Fact]
    public void A_green_pull_request_stays_visible_and_promotes_nothing_here()
    {
        var green = new HostedState(HostedFact.Passing);

        // No result here at all.
        var none = Decide(ResultLabel.None, hosted: green, authority: Grant);
        Assert.Equal(ResultLabel.None, none.Label);
        Assert.StartsWith("GitHub passed", none.HostedText);
        Assert.False(none.RemoteReady);
        Assert.Equal(PublicationFact.Withheld, none.Publication);
        Assert.Equal(PublicationFact.Withheld, Decide(ResultLabel.None, hosted: green, authority: Confirmation).Publication);

        // Checks that passed here and weren't verified: still that, and nothing goes unattended.
        var passed = Decide(ResultLabel.ChecksPassed, hosted: green, authority: Grant);
        Assert.Equal(ResultLabel.ChecksPassed, passed.Label);
        Assert.StartsWith("GitHub passed", passed.HostedText);
        Assert.Equal(PublicationFact.Withheld, passed.Publication);
        Assert.True(passed.Withholds(Withholding.Unattended));

        // A required scenario that hasn't been seen on this result: the same.
        var stale = Decide(app: App(Scenario(AppFact.Stale, why: "it was of an earlier commit")), hosted: green, authority: Grant);
        Assert.Equal(ResultLabel.ChecksPassed, stale.Label);
        Assert.StartsWith("GitHub passed", stale.HostedText);
        Assert.False(stale.RemoteReady);
        Assert.Equal(PublicationFact.Withheld, stale.Publication);
    }

    [Fact]
    public void An_exception_the_person_recorded_here_grants_nothing_on_the_network()
    {
        var exception = new LocalException("run1|t4|3|a5", "The macOS job is being retired this week.");

        // Nothing was asked of GitHub, and the exception asks nothing.
        var alone = Decide(ResultLabel.Accepted, hosted: new HostedState(HostedFact.Failing), exceptions: exception);
        Assert.Equal((ResultLabel.Accepted, PublicationFact.NotAsked, AuthorityFact.NotAsked), (alone.Label, alone.Publication, alone.Authority));

        // It doesn't stand in for an authorization that was refused or isn't known.
        foreach (var state in new[] { AuthorityFact.Denied, AuthorityFact.Unknown })
            Assert.Equal(PublicationFact.Withheld, Decide(ResultLabel.Accepted, hosted: new HostedState(HostedFact.Failing), authority: Confirmation with { State = state }, exceptions: exception).Publication);

        // It never goes unattended, whatever grant there is.
        var granted = Decide(ResultLabel.Accepted, hosted: new HostedState(HostedFact.Failing), authority: Grant, exceptions: exception);
        Assert.Equal(PublicationFact.Withheld, granted.Publication);
        Assert.True(granted.Withholds(Withholding.Unattended));
        Assert.Contains("exception", granted.Withheld.Single(w => w.What == Withholding.Unattended).Why);
        // Nor does one that the result's label doesn't show (a run whose label was worked out before it was recorded).
        Assert.Equal(PublicationFact.Withheld, Decide(ResultLabel.Verified, hosted: new HostedState(HostedFact.Failing), authority: Grant, exceptions: exception).Publication);

        // With the person's own confirmation of this very action, it can go: by the confirmation, not by the exception.
        Assert.Equal(PublicationFact.Attended, Decide(ResultLabel.Accepted, hosted: new HostedState(HostedFact.Failing), authority: Confirmation, exceptions: exception).Publication);
        // And it isn't GitHub passing.
        Assert.False(Decide(ResultLabel.Accepted, hosted: new HostedState(HostedFact.Passing), exceptions: exception).RemoteReady);
    }

    [Fact]
    public void An_exception_covers_only_the_very_failure_it_was_recorded_for_with_its_reason()
    {
        var app = App(Failed());
        var covered = Decide(app: app, exceptions: new LocalException(Key, "Overlaps are allowed for the demo data."));

        // Accepted as it is: offered again, never verified, and said to be an exception.
        Assert.Equal(ResultLabel.Accepted, covered.Label);
        Assert.True(covered.Withholds(Withholding.Verified));
        Assert.False(covered.Withholds(Withholding.Offer));
        Assert.Contains(covered.Notes, n => n.Contains("Overlaps are allowed for the demo data."));
        Assert.NotEqual(NextAction.Repair, covered.Next);

        // One recorded for another failure (another assertion, another go at it), or with no reason, or for nothing in particular, covers nothing.
        foreach (var other in new[] { new LocalException(Key.Replace("unchanged", "contained"), "A reason."), new LocalException(Key, " "), new LocalException(null, "A reason.") })
        {
            var d = Decide(app: app, exceptions: other);
            Assert.True(d.Withholds(Withholding.Offer));
            Assert.NotEqual(ResultLabel.Verified, d.Label);
        }

        // It doesn't cover what isn't known: there is nothing there to accept.
        Assert.True(Decide(app: App(Scenario(AppFact.Stale) with { Key = Key }), exceptions: new LocalException(Key, "A reason.")).Withholds(Withholding.Offer));
        // And it never goes unattended.
        Assert.Equal(PublicationFact.Withheld, Decide(app: app, hosted: new HostedState(HostedFact.Failing), authority: Grant, exceptions: new LocalException(Key, "Overlaps are allowed for the demo data.")).Publication);
    }

    // ---- what holds for every combination ----

    public static TheoryData<string, string, string> Every()
    {
        var all = new TheoryData<string, string, string>();
        foreach (var label in Labels)
            foreach (var app in new[] { AppFact.NotConfigured, AppFact.Passed, AppFact.Failed, AppFact.Pending, AppFact.Inconclusive, AppFact.Cancelled, AppFact.Stale, "optionalFailed" })
                foreach (var hosted in HostedStates)
                    all.Add(label, app, hosted);
        return all;
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void Nothing_the_application_github_or_an_authorization_says_raises_what_the_result_is_called_here(string label, string app, string hosted)
    {
        var verdict = app switch { AppFact.NotConfigured => AppVerdict.NotConfigured, AppFact.Failed => App(Failed()), "optionalFailed" => App(Scenario(AppFact.Passed, id: "booking.adjacent"), Failed(required: false)), _ => App(Scenario(app)) };
        var exception = new LocalException(Key, "A reason.");
        var decisions = new List<FactsDecision>();
        foreach (var authority in new ActionAuthority?[] { null, Confirmation, Grant, Confirmation with { State = AuthorityFact.Denied }, Grant with { State = AuthorityFact.Unknown } })
            foreach (var exceptions in new LocalException[][] { [], [exception] })
                decisions.Add(Decide(label, verdict, new HostedState(hosted), authority, exceptions));

        foreach (var d in decisions)
        {
            // Verified only where it was verified here, and no result stays no result.
            if (label != ResultLabel.Verified) Assert.NotEqual(ResultLabel.Verified, d.Label);
            if (label == ResultLabel.None) Assert.Equal(ResultLabel.None, d.Label);
            // An application that doesn't pass is never behind "verified".
            if (AppFact.Class(d.App) is FactClass.Unknown or FactClass.Negative) Assert.NotEqual(ResultLabel.Verified, d.Label);
            // The four facts are carried as they were given.
            Assert.Equal(hosted, d.Hosted);
            // Nothing is published that nobody authorized, and nothing unattended without a grant that is held.
            if (d.Authority != AuthorityFact.Held) Assert.DoesNotContain(d.Publication, new[] { PublicationFact.Attended, PublicationFact.Unattended });
            if (d.Publication == PublicationFact.Unattended) Assert.Equal((ResultLabel.Verified, false), (d.Label, d.Withholds(Withholding.Unattended)));
            // Ready on GitHub only where GitHub passed.
            if (d.RemoteReady) Assert.Equal((HostedFact.Passing, ResultLabel.Verified), (d.Hosted, d.Label));
        }

        // What GitHub says and what is authorized change nothing of what the result is called here.
        var hostedDecisions = HostedStates.Select(h => Decide(label, verdict, new HostedState(h), Grant).Label).Distinct();
        Assert.Single(hostedDecisions);
        Assert.Single(decisions.Where((_, i) => i % 2 == 0).Select(d => d.Label).Distinct());
        // An exception never leaves a result verified, and never publishes unattended.
        foreach (var d in decisions.Where((_, i) => i % 2 == 1))
            Assert.NotEqual(PublicationFact.Unattended, d.Publication);
    }

    [Fact]
    public void The_result_as_it_stands_here_is_taken_as_it_is_given()
    {
        var binding = new DecisionBinding("run1", "t4", 3, "a5", "c1");
        var given = new ResultDecision(RunStatus.AcceptedWithException, ResultLabel.Accepted, "c1", "tree1", CheckFact.Failed, TestCoverage.Unknown, ReviewFact.NotRequested, [],
            [new AcceptedException("t4", "Checks", TaskKind.Verification, "The macOS job is being retired.", binding), new AcceptedException("t5", "Review", TaskKind.Review, "Kept before bindings were noted.")], [], null, []);

        var local = LocalResult.Of(given);

        Assert.Equal(ResultLabel.Accepted, local.Label);
        Assert.Equal([binding.Key, null], local.Exceptions.Select(x => x.For));
        Assert.Equal(["The macOS job is being retired.", "Kept before bindings were noted."], local.Exceptions.Select(x => x.Reason));
    }

    [Fact]
    public void A_decision_is_the_same_whatever_order_its_scenarios_and_exceptions_are_given_in()
    {
        ScenarioFact[] scenarios = [Scenario(AppFact.Stale, why: "of an earlier commit", id: "booking.same"), Failed(), Scenario(AppFact.Passed, id: "booking.adjacent"), Failed(required: false) with { Id = "booking.invalid" }];
        LocalException[] exceptions = [new("other", "Another reason."), new(Key, "A reason.")];

        var one = Decide(app: App(scenarios), hosted: new HostedState(HostedFact.Failing), authority: Grant, exceptions: exceptions);
        var other = Decide(app: App([.. scenarios.Reverse()]), hosted: new HostedState(HostedFact.Failing), authority: Grant, exceptions: [.. exceptions.Reverse()]);

        Assert.Equal(one.ToJson().ToJsonString(), other.ToJson().ToJsonString());
    }

    // ---- what the review of these records found ----

    [Theory]
    [InlineData("1e400")]                                   // no number at all once it is read
    [InlineData("-1e400")]
    [InlineData("1.00000000000000000000000000001")]         // more digits than are kept: it would be read as 1
    [InlineData("1e-30")]                                   // it would be read as 0
    [InlineData("100000000000000000000000000001")]          // it would be read as the number beside it
    [InlineData("1e29")]
    [InlineData("123456789012345678901234567890e-10")]
    public void A_number_that_cant_be_kept_exactly_is_refused_when_it_is_read_and_nothing_is_thrown(string number)
    {
        var spec = FactFixtures.Text(FactFixtures.BookingSpec);
        var evidence = FactFixtures.Text(FactFixtures.FailedEvidence);
        var changed = new[]
        {
            ("appSpec", spec, spec.Replace("\"count\": 1", "\"count\": " + number)),                                       // what a step expects
            ("appSpec", spec, spec.Replace("\"start\": \"2030-01-15T10:00:00Z\"", "\"start\": " + number)),              // what a step is given
            ("appEvidence", evidence, evidence.Replace("\"actual\": 201", "\"actual\": " + number)),                     // what a driver says it saw
            ("appEvidence", evidence, evidence.Replace("\"expected\": 409", "\"expected\": [{ \"n\": " + number + " }]")),
        };
        foreach (var (record, before, after) in changed)
        {
            Assert.NotEqual(before, after);
            var read = FactFixtures.Read(record, after);
            Assert.Equal((record, FactProblem.Invalid), (record, read.Problem));
            Assert.Contains(number, read.Why);
        }
        // Asked for outright, it is refused as what it is, and is never written as another number.
        Assert.Throws<FactRefused>(() => Canonical.Text(JsonNode.Parse(number)));
    }

    [Fact]
    public void Two_numbers_have_one_canonical_text_only_when_they_are_one_value()
    {
        // As many digits as are kept, at both ends: each is itself.
        string[] numbers = ["0", "1", "-1", "0.0000000000000000000000000001", "-0.0000000000000000000000000001", "9999999999999999999999999999", "9999999999999999999999999998",
            "1000000000000000000000000000", "0.1234567890123456789012345678", "0.1234567890123456789012345679", "12345678901234.56789012345678", "12345678901234.56789012345679"];
        Assert.Equal(numbers, numbers.Select(n => Canonical.Text(JsonNode.Parse(n))));
        Assert.Equal(numbers.Length, numbers.Select(n => Canonical.Text(JsonNode.Parse(n))).Distinct().Count());

        // And one value is one text, however it was spelled.
        Assert.Equal("1000000000000000000000000000", Canonical.Text(JsonNode.Parse("1e27")));
        Assert.Equal("0.0000000000000000000000000001", Canonical.Text(JsonNode.Parse("1E-28")));
        Assert.Equal("0.0000000000000000000000000001", Canonical.Text(JsonNode.Parse("0.00010000e-24")));
        Assert.Equal("12.5", Canonical.Text(JsonNode.Parse("0012.5e0".TrimStart('0'))));
        Assert.Equal("0", Canonical.Text(JsonNode.Parse("0e400")));
        Assert.Equal("0", Canonical.Text(JsonNode.Parse("-0.000e-999")));
    }

    [Theory]
    [InlineData("""{ "schema": 2, "id": 1, "id": 2 }""")]                                       // a property twice
    [InlineData("""{ "schema": 2, "steps": [ { "expect": { "a": 1, "a": 2 } } ] }""")]         // and twice further in
    [InlineData("""{ "schema": 99999999999999999999999999999999999999 }""")]                    // a version beyond counting
    [InlineData("""{ "schema": 1e400 }""")]
    [InlineData("""{ "": 1, "a b\u0000c": 1e400, "schema": 3 }""")]                             // names and numbers this one would refuse
    [InlineData("""{ "schema": 1, "schema": 2 }""")]                                            // the version itself twice: the newer is believed
    [InlineData("""{ "schema": 2, "schema": 1 }""")]
    public void A_newer_record_is_refused_as_newer_whatever_else_is_in_it(string json)
    {
        foreach (var record in FactFixtures.Listed().Select(f => f.Record).Distinct())
        {
            var read = FactFixtures.Read(record, json);
            Assert.Equal((record, FactProblem.Newer), (record, read.Problem));
            Assert.Contains("newer", read.Why);
        }
    }

    [Theory]
    [InlineData(AppFact.Stale)]
    [InlineData(AppFact.Inconclusive)]
    [InlineData(AppFact.Cancelled)]
    [InlineData(AppFact.Pending)]
    [InlineData("somethingElse")]
    public void An_optional_scenario_that_isnt_known_holds_back_what_goes_unattended_as_a_failed_one_does(string state)
    {
        var app = App(Scenario(AppFact.Passed, id: "booking.adjacent"), Scenario(state, required: false, why: "the browser couldn't be started"));
        var granted = Decide(app: app, hosted: new HostedState(HostedFact.Failing), authority: Grant);

        // It is optional: the result is called what it was, and is offered.
        Assert.Equal((ResultLabel.Verified, AppFact.Passed), (granted.Label, granted.App));
        Assert.False(granted.Withholds(Withholding.Offer));
        // What isn't known is never a yes: nothing goes with nobody looking.
        Assert.Equal(PublicationFact.Withheld, granted.Publication);
        Assert.True(granted.Withholds(Withholding.Unattended));
        Assert.Contains(ScenarioId, granted.Withheld.Single(w => w.What == Withholding.Unattended).Why);
        Assert.NotEqual(NextAction.Publish, granted.Next);
        Assert.NotEqual(NextAction.Repair, granted.Next);

        // With the person's own confirmation it can go, with the warning shown.
        var confirmed = Decide(app: app, hosted: new HostedState(HostedFact.Failing), authority: Confirmation);
        Assert.Equal(PublicationFact.Attended, confirmed.Publication);
        Assert.Contains(confirmed.Notes, n => n.Contains("optional", StringComparison.OrdinalIgnoreCase) && n.Contains(ScenarioId) && n.Contains("the browser couldn't be started"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("splendid")]
    [InlineData("Verified")]     // not the word: the word is "verified"
    public void A_result_called_something_this_llamatree_has_no_word_for_is_no_result(string label)
    {
        foreach (var authority in new[] { Confirmation, Grant })
        {
            var d = Decide(label, hosted: new HostedState(HostedFact.Passing), authority: authority);

            Assert.Equal(ResultLabel.None, d.Label);
            Assert.Equal(PublicationFact.Withheld, d.Publication);
            Assert.False(d.RemoteReady);
            Assert.NotEqual(NextAction.Publish, d.Next);
            Assert.Contains(d.Notes, n => n.Contains("label"));
        }
    }

    [Fact]
    public void An_authorization_with_no_reference_or_for_something_llamatree_doesnt_do_is_not_held()
    {
        var green = new HostedState(HostedFact.Passing);

        // What the review found: a grant "held" for a merge, by reference to nothing.
        var merge = Decide(app: App(Scenario(AppFact.Passed)), hosted: green, authority: new ActionAuthority("merge", AuthorizationKind.Grant, AuthorityFact.Held, Reference: null));
        Assert.Equal(PublicationFact.Withheld, merge.Publication);
        Assert.NotEqual(NextAction.Publish, merge.Next);

        foreach (var reference in new string?[] { null, "", "  " })
        {
            var d = Decide(hosted: green, authority: Grant with { Reference = reference });
            Assert.Equal(PublicationFact.Withheld, d.Publication);
            // Said to be held, with nothing that holds it: not known.
            Assert.Equal(AuthorityFact.Unknown, d.Authority);
        }
    }

    [Fact]
    public void Two_scenarios_under_one_name_or_two_judgments_under_one_key_are_a_problem_and_decide_nothing()
    {
        // The same scenario twice, both said to pass: which is the judgment isn't known.
        var twice = Decide(app: App(Scenario(AppFact.Passed), Scenario(AppFact.Passed)), hosted: new HostedState(HostedFact.Passing), authority: Grant);
        Assert.Equal((AppFact.Inconclusive, ResultLabel.ChecksPassed), (twice.App, twice.Label));
        Assert.True(twice.Withholds(Withholding.Verified));
        Assert.True(twice.Withholds(Withholding.Offer));
        Assert.Equal(PublicationFact.Withheld, twice.Publication);
        Assert.Contains(twice.Notes, n => n.Contains(ScenarioId) && n.Contains("twice"));

        // Two failures under one key: one exception was recorded for one of them, and covers neither.
        var shared = Decide(app: App(Failed(), Failed() with { Id = "booking.same" }), exceptions: new LocalException(Key, "Overlaps are allowed for the demo data."));
        Assert.NotEqual(ResultLabel.Accepted, shared.Label);
        Assert.NotEqual(ResultLabel.Verified, shared.Label);
        Assert.True(shared.Withholds(Withholding.Offer));
        Assert.Contains(shared.Notes, n => n.Contains("twice"));
    }


    public static TheoryData<string, bool> Operations()
    {
        var all = new TheoryData<string, bool>();
        foreach (var operation in ActionOperation.All) all.Add(operation, true);
        foreach (var operation in new[] { "merge", "close", "approve", "deleteBranch", "forcePush", "markReady", "dismissReview", "Push", "push ", "", "somethingElse" }) all.Add(operation, false);
        return all;
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void Each_operation_is_allowed_only_by_what_was_given_for_that_very_operation(string operation, bool known)
    {
        ActionAuthority Held(string kind, string? covers) => new(operation, kind, AuthorityFact.Held, "reference-1", covers);

        foreach (var kind in new[] { AuthorizationKind.Confirmation, AuthorizationKind.Grant })
        {
            // Given for this very operation: allowed only where it is something LlamaTree does at all.
            var own = Decide(app: App(Scenario(AppFact.Passed)), hosted: new HostedState(HostedFact.Failing), authority: Held(kind, operation));
            Assert.Equal((operation, known ? kind == AuthorizationKind.Grant ? PublicationFact.Unattended : PublicationFact.Attended : PublicationFact.Withheld), (operation, own.Publication));
            if (!known) Assert.NotEqual(NextAction.Publish, own.Next);

            // Given for any other operation, or for none that is said: never.
            foreach (var other in ActionOperation.All.Where(o => o != operation).Append(null).Append("").Append("merge"))
            {
                var d = Decide(app: App(Scenario(AppFact.Passed)), hosted: new HostedState(HostedFact.Failing), authority: Held(kind, other));
                Assert.Equal((operation, other, PublicationFact.Withheld), (operation, other, d.Publication));
                Assert.True(d.Withholds(Withholding.Publication));
                Assert.NotEqual(NextAction.Publish, d.Next);
            }

            // With no reference, nothing holds it.
            foreach (var reference in new string?[] { null, "", " " })
                Assert.Equal(PublicationFact.Withheld, Decide(app: App(Scenario(AppFact.Passed)), hosted: new HostedState(HostedFact.Failing), authority: Held(kind, operation) with { Reference = reference }).Publication);
        }
    }

    [Fact]
    public void A_reply_a_retry_and_a_thread_need_a_pull_request_that_is_linked()
    {
        foreach (var operation in new[] { ActionOperation.Reply, ActionOperation.RetryWorkflow, ActionOperation.ResolveThread })
        {
            var authority = new ActionAuthority(operation, AuthorizationKind.Confirmation, AuthorityFact.Held, "confirmation-1", operation);
            Assert.Equal(PublicationFact.Withheld, Decide(hosted: HostedState.NotLinked, authority: authority).Publication);
            Assert.Equal(PublicationFact.Attended, Decide(hosted: new HostedState(HostedFact.Failing), authority: authority).Publication);
        }
        // A draft is what makes the link, so it needs none.
        Assert.Equal(PublicationFact.Attended, Decide(hosted: HostedState.NotLinked, authority: new ActionAuthority(ActionOperation.CreateDraft, AuthorizationKind.Confirmation, AuthorityFact.Held, "confirmation-1", ActionOperation.CreateDraft)).Publication);
    }
}
