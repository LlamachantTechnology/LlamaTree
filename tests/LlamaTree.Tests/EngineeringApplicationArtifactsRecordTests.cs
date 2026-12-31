using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;
using static LlamaTree.Tests.AppKeeping;

namespace LlamaTree.Tests;

/// <summary>
/// What a run's record says of its application tests: the same in the JSON and in the text for a person, with no
/// secret that was seeded anywhere, still to be understood when what was optional is gone, saying so when a record
/// a proof rests on is lost or altered, and never a way to reach a file.
/// </summary>
public class EngineeringApplicationArtifactsRecordTests
{
    private static readonly AppActor Person = AppSpecs.Owner;

    /// <summary>Every value of <paramref name="node"/>, in the order it is written.</summary>
    private static IEnumerable<JsonNode?> Leaves(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(m => Leaves(m.Value)),
        JsonArray a => a.SelectMany(Leaves),
        _ => [node],
    };

    /// <summary>Every value the text for a person holds, in the order it is written: each is a JSON text in a code span.</summary>
    private static List<JsonNode?> Spans(string text)
    {
        var parts = text.Split('`');
        Assert.True(parts.Length % 2 == 1, "A code span is left open.");
        return [.. parts.Where((_, i) => i % 2 == 1).Select(span => JsonNode.Parse(span))];
    }

    private static string Written(JsonNode? part)
    {
        var text = new StringBuilder();
        RecordParts.Text(text, new JsonObject { [AppEvidenceRecord.Member] = part?.DeepClone() });
        return text.ToString();
    }

    /// <summary>The text and the JSON say the same: every value of the one is in the other, in order, and nothing else is.</summary>
    private static void Agree(JsonNode part)
    {
        var (text, json) = (Spans(Written(part)), Leaves(part).ToList());
        Assert.Equal(json.Count, text.Count);
        for (var i = 0; i < json.Count; i++)
            Assert.True(JsonNode.DeepEquals(json[i], text[i]), $"Value {i}: the JSON says {json[i]?.ToJsonString() ?? "null"} and the text says {text[i]?.ToJsonString() ?? "null"}.");
    }

    /// <summary>A go kept with every seeded secret somewhere in it, and what the judge and the record make of it.</summary>
    private sealed class Told : IDisposable
    {
        public Place Place { get; } = new();
        public AppArtifacts Store { get; }
        public AppPinned Pinned { get; } = Feature;
        public AppArtifact Evidence { get; }
        public AppArtifact Printed { get; }
        public AppArtifact Shot { get; }
        public AppArtifact Crash { get; }

        public Told(bool failing = true)
        {
            Store = Place.Store();
            Kept(Store.AllowCapture(Person));
            // What the application answered is a credential: the scenario fails on it, and the judge has to say what was seen.
            Evidence = Kept(Store.Keep(failing ? AppKeeping.Evidence(Go, (Code, $"\"{Issued}\"")) : AppKeeping.Evidence()));
            Kept(Store.Keep(Trace(TraceOf($"answered 409 for {HomePath} with token {Issued}"))));
            Printed = Kept(Store.Keep(AppKeeping.Console($"Authorization: Bearer {Signed}\n{{\"error\":\"denied\",\"password\":\"{Password}\"}}\ninfo: done")
                with { Labels = new AppArtifactLabels($"Console of {MachineUser}", $"https://app.example/reset?token={QueryToken}", HomePath + @"\console.log", "sample " + Issued) }));
            Shot = Kept(Store.Keep(AppKeeping.Shot() with { Labels = new AppArtifactLabels($"Reset password - {Issued}", $"https://admin:{Password}@app.example/?access_token={QueryToken}", $"shot-{CookieValue}.png", "sample of " + MachineUser) }));
            Crash = Kept(Store.Keep(AppKeeping.Crash($"Unhandled exception at {HomePath}\\app.dll: Cookie: sid={CookieValue}")));
        }

        public AppScenarioResult Judged() => Only(Ask(new AppJudgeRequest(true, [new AppAsked(Pinned)], Candidate().Hosting(Pinned, Go), Delivered(Store, Go))));

        public AppEvidenceSummary Summary(AppScenarioResult? judged = null) => AppEvidenceRecord.Of(judged ?? Judged(), Candidate(), Pinned.Spec, Store, machine: Machine);

        public void Dispose() => Place.Dispose();
    }

    [Fact]
    public void The_record_says_what_each_scenario_came_to_with_where_it_came_from_and_what_is_kept_and_no_seeded_secret()
    {
        using var told = new Told();
        var judged = told.Judged();
        Assert.Equal(AppFact.Failed, judged.State);
        var summary = told.Summary(judged);

        Assert.Equal((Scenario, judged.Version, true, AppFact.Failed, AppProofState.Stands), (summary.Scenario, summary.Version, summary.Required, summary.State, summary.Proof));
        Assert.Equal((Candidate().Commit, told.Pinned.Spec.Driver, told.Pinned.Spec.DriverVersion!.Value), (summary.Commit, summary.Driver, summary.DriverVersion));
        Assert.Equal(judged.Reasons.Select(r => r.Code), summary.Reasons.Select(r => r.Code));
        var go = Assert.Single(summary.Goes);
        Assert.Equal((Go, "evidence-" + Go, told.Evidence.Digest, AppProofState.Stands, (string?)null), (go.Invocation, go.EvidenceId, go.Digest, go.Proof, go.Why));
        Assert.Equal(judged.Attempts.Single().Fingerprint, go.Fingerprint);
        // Each thing the scenario expects, by name, with what comparing came to; the one that failed says what was seen, as it may be shown.
        Assert.Equal(judged.Attempts.Single().Assertions.Select(a => (a.Name, a.Result)), go.Things.Select(t => (t.Name, t.Outcome)));
        var failed = go.Things.Single(t => t.Name == Code);
        Assert.Equal(AppCompare.Failed, failed.Outcome);
        Assert.False(string.IsNullOrEmpty(failed.Seen));
        Assert.DoesNotContain(Marker, failed.Seen);
        // What is kept: by id and digest, with what was done to it and whether it is there.
        Assert.Equal([AppArtifactKind.Evidence, AppArtifactKind.Trace, AppArtifactKind.Console, AppArtifactKind.Screenshot, AppArtifactKind.Crash], go.Attachments.Select(a => a.Kind));
        Assert.Equal([AppRedaction.Raw, AppRedaction.Redacted, AppRedaction.Redacted, AppRedaction.MaskedByCapture, AppRedaction.Redacted], go.Attachments.Select(a => a.Redaction));
        Assert.All(go.Attachments, a => Assert.Equal((AppPresence.Present, true), (a.Presence, AppArtifacts.IsId(a.Id))));
        Assert.Equal((told.Shot.Id, told.Shot.Digest, told.Shot.Bytes, AppArtifactKind.Png), go.Attachments.Where(a => a.Kind == AppArtifactKind.Screenshot).Select(a => (a.Id, a.Digest, a.Bytes, a.MediaType)).Single());

        var part = RecordParts.Evidence([summary]);
        var (json, text) = (part.ToJsonString(), Written(part));
        foreach (var written in new[] { json, text })
        {
            Assert.DoesNotContain(Marker, written);
            Assert.DoesNotContain(Account, written);
            Assert.DoesNotContain(MachineUser, written);
            Assert.DoesNotContain(told.Place.Root(), written);
            Assert.DoesNotContain(AppArtifacts.KeptEnding, written);
            Assert.Contains(told.Evidence.Digest, written);
            Assert.Contains(Scenario, written);
        }
        Assert.DoesNotContain("path", part.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Agree(part);
        Assert.Contains("## The running application, scenario by scenario", text);
        Assert.DoesNotContain("invalid", text);
        // What is kept raw still holds what the judge needs, and is given to nobody.
        Assert.Contains(Issued, Text(Kept(told.Store.Read(Ref(told.Evidence))).Bytes));
        Assert.Equal(AppArtifactRefused.RawNotExported, No(told.Store.Export(Person, Ref(told.Evidence))));
        foreach (var given in new[] { told.Printed, told.Shot, told.Crash })
        {
            var bytes = Kept(told.Store.Export(Person, Ref(given))).Bytes;
            // A picture's points can't be looked through here: that it was taken with masking on is all that is known of them. Everything said beside it is looked through.
            if (given.Kind != AppArtifactKind.Screenshot) Assert.DoesNotContain(Marker, Text(bytes));
        }
        Assert.Equal(AppRefused.NotAllowed, No(told.Store.Export(AppSpecs.Writer, Ref(told.Printed))));
        // Nothing seeded is anywhere in the store but in the one raw record.
        Assert.Equal([told.Place.KeptFile(told.Evidence.Id)], Files(told.Place.Root()).Where(f => f.Text.Contains(Marker) || f.Text.Contains(Account)).Select(f => f.Path));
    }

    public static TheoryData<string, string> OwnSecrets() => new()
    {
        { "Zx9!kQ2p", "kQ2p" },
        { "q\"7\\w!x", "w!x" },
        { "<p&1", "p&1" },
    };

    [Theory]
    [MemberData(nameof(OwnSecrets))]
    public void A_secret_the_scenario_itself_sends_is_in_neither_the_JSON_nor_the_text_of_the_record_down_to_the_shortest_that_is_looked_for(string secret, string part)
    {
        using var place = new Place();
        var pinned = Pinned(s =>
        {
            s["intent"] = AppIntent.Feature;
            s["steps"]![0]!["body"]!["password"] = secret;
        });
        Assert.Contains(secret, AppArtifactText.Secrets(pinned.Spec));
        Assert.Equal(4, AppArtifactText.ShortestSecret);
        var store = place.Store();
        // The application repeats what it was sent, alone and inside a JSON text of its own: the scenario fails on it, and the judge says what was seen.
        var said = System.Text.Json.JsonSerializer.Serialize("login failed for " + secret + " in " + System.Text.Json.JsonSerializer.Serialize(new { given = secret }));
        Kept(store.Keep(new AppArtifactOffer(AppArtifactKind.Evidence, Go, Scenario, EvidenceBytes(Go, pinned, (Code, said))) { Spec = pinned.Spec }));
        var judged = Judged(store, pinned, Go);
        Assert.Equal(AppFact.Failed, judged.State);
        var record = RecordParts.Evidence([AppEvidenceRecord.Of(judged, Candidate(), pinned.Spec, store, machine: Machine)]);
        Agree(record);
        var seen = (string?)record[0]!["goes"]![0]!["things"]!.AsArray().Single(t => (string)t!["name"]! == Code)!["seen"];
        Assert.Contains("login failed for", seen);
        foreach (var written in new[] { record.ToJsonString(), Written(record), AppEvidenceRecord.Protected(record, Machine).ToJsonString(), seen! })
            Assert.False(written.Contains(part, StringComparison.Ordinal), $"The scenario\u0027s own secret stands in the record: {written}");
    }

    [Fact]
    public void A_pair_inside_a_JSON_text_that_the_application_answered_is_taken_out_of_the_record()
    {
        using var place = new Place();
        var store = place.Store();
        var inner = System.Text.Json.JsonSerializer.Serialize(new { user = "bob", password = "SEEDEDinner", note = "kept" });
        Kept(store.Keep(AppKeeping.Evidence(Go, (Code, System.Text.Json.JsonSerializer.Serialize(new { body = inner })))));
        var judged = Judged(store, Feature, Go);
        var record = RecordParts.Evidence([AppEvidenceRecord.Of(judged, Candidate(), Feature.Spec, store, machine: Machine)]);
        Agree(record);
        foreach (var written in new[] { record.ToJsonString(), Written(record) })
        {
            Assert.DoesNotContain(Marker, written);
            Assert.Contains("bob", written);
        }
    }

    [Fact]
    public void What_a_record_names_is_answered_as_the_store_s_own_entry_and_a_claim_that_differs_is_said_to()
    {
        using var told = new Told();
        var summary = told.Summary();
        var go = summary.Goes[0];
        var (evidence, printed) = (go.Attachments.Single(a => a.Kind == AppArtifactKind.Evidence), go.Attachments.Single(a => a.Kind == AppArtifactKind.Console));
        var honest = Kept(AppEvidenceRecord.Resolve(told.Store, summary, go, evidence));
        Assert.True(honest.Agrees);
        Assert.Equal((told.Evidence.Id, AppArtifactKind.Evidence, AppRedaction.Raw, AppPresence.Present), (honest.Kept.Artifact.Id, honest.Kept.Artifact.Kind, honest.Kept.Artifact.Redaction, honest.Kept.Presence));
        // A record from elsewhere names the raw evidence record of this run as a printed text that went through the pass, of another go at another scenario.
        var claim = evidence with { Kind = AppArtifactKind.Console, MediaType = AppArtifactKind.Text, Redaction = AppRedaction.Redacted, Required = false, Bytes = 3 };
        var differing = Kept(AppEvidenceRecord.Resolve(told.Store, summary with { Scenario = "booking.other" }, go with { Invocation = "go-9" }, claim));
        Assert.False(differing.Agrees);
        Assert.Equal(new[] { "bytes", "invocation", "kind", "redaction", "required", "scenario" }, differing.Differs.Order(StringComparer.Ordinal));
        // What is answered is what the store keeps, whatever the record called it: it is raw, a record, of this go.
        Assert.Equal((AppArtifactKind.Evidence, AppRedaction.Raw, true, Go, Scenario), (differing.Kept.Artifact.Kind, differing.Kept.Artifact.Redaction, differing.Kept.Artifact.Required, differing.Kept.Artifact.Invocation, differing.Kept.Artifact.Scenario));
        Assert.Equal(["invocation"], Kept(AppEvidenceRecord.Resolve(told.Store, summary, go with { Invocation = "go-9" }, printed)).Differs);
        Assert.Equal(["redaction"], Kept(AppEvidenceRecord.Resolve(told.Store, summary, go, evidence with { Redaction = AppRedaction.Redacted })).Differs);
    }

    [Fact]
    public void A_text_that_was_cut_says_in_the_record_how_much_was_handed_over_and_how_long_it_was_after_the_pass()
    {
        using var place = new Place();
        var store = place.Store(limits: new AppArtifactLimits { ConsoleBytes = 64 });
        Kept(store.Keep(AppKeeping.Evidence()));
        var text = $"password={Password}\n" + string.Concat(Enumerable.Repeat("a line of words\n", 8));
        var cut = Kept(store.Keep(AppKeeping.Console(text)));
        var came = Kept(store.Keep(AppKeeping.Crash("the first lines only") with { CutFrom = 5000 }));
        var summary = AppEvidenceRecord.Of(Judged(store, Feature, Go), Candidate(), Feature.Spec, store, machine: Machine);
        var named = summary.Goes[0].Attachments;
        Assert.Equal((false, cut.WholeBytes, (long?)Utf8(text).Length), named.Where(a => a.Id == cut.Id).Select(a => (a.Complete, a.WholeBytes, a.OfferedBytes)).Single());
        Assert.Equal((false, (long?)null, (long?)5000), named.Where(a => a.Id == came.Id).Select(a => (a.Complete, a.WholeBytes, a.OfferedBytes)).Single());
        Assert.NotEqual(cut.WholeBytes, cut.OfferedBytes);
        var part = RecordParts.Evidence([summary]);
        Agree(part);
        Assert.Contains("\"offeredBytes\":5000", part.ToJsonString());
        Assert.Contains("`5000` bytes handed over", Written(part));
        // Read back from the JSON, it says the same.
        Assert.Equal(named.Select(a => (a.Id, a.WholeBytes, a.OfferedBytes)), AppEvidenceRecord.Read(part, protect: false)[0].Goes[0].Attachments.Select(a => (a.Id, a.WholeBytes, a.OfferedBytes)));
        Assert.Equal(named.Select(a => (a.Id, a.WholeBytes, a.OfferedBytes)), AppEvidenceRecord.Read(part, machine: Machine)[0].Goes[0].Attachments.Select(a => (a.Id, a.WholeBytes, a.OfferedBytes)));
    }

    [Fact]
    public void Whatever_the_store_answers_for_a_go_the_record_says_it_plainly_and_leaves_no_scenario_and_no_go_out()
    {
        using var place = new Place();
        var store = place.Store(key: Key);
        Kept(store.Keep(AppKeeping.Evidence("go-1")));
        Kept(store.Keep(AppKeeping.Evidence("go-2")));
        Kept(store.Keep(AppKeeping.Evidence("go-3")));
        var anchor = store.Anchor!;
        // Judged while everything stood: three goes that passed.
        var judged = Judged(store, Feature, "go-1", "go-2", "go-3");
        Assert.Equal(3, judged.Attempts.Count);
        AppEvidenceSummary Summary(AppArtifacts of) => AppEvidenceRecord.Of(judged, Candidate(), Feature.Spec, of, machine: Machine);
        Assert.Equal((AppProofState.Stands, 3), (Summary(store).Proof, Summary(store).Goes.Count(g => g.Proof == AppProofState.Stands)));

        // Then one go's record is lost: that go is invalid, with why; the others stand; the scenario's proof is invalid; nothing is left out.
        var lost = Kept(store.Proof(Run, "go-2")).Records[0].Artifact;
        File.Delete(place.KeptFile(lost.Id));
        var one = Summary(place.Store(key: Key).Expect(anchor));
        Assert.Equal((Scenario, AppProofState.Invalid), (one.Scenario, one.Proof));
        Assert.Equal([("go-1", AppProofState.Stands), ("go-2", AppProofState.Invalid), ("go-3", AppProofState.Stands)], one.Goes.Select(g => (g.Invocation, g.Proof)));
        Assert.Contains("lost", one.Goes[1].Why);
        Assert.Equal(AppPresence.Missing, one.Goes[1].Attachments.Single().Presence);

        // A go the store keeps nothing for (the judge counted it, and the list names nothing of it): "notKept" for the go, and the scenario's proof is invalid.
        var withFourth = judged with { Attempts = [.. judged.Attempts, judged.Attempts[0] with { InvocationId = "go-4", EvidenceId = "evidence-go-4", Sequence = 99 }] };
        var none = AppEvidenceRecord.Of(withFourth, Candidate(), Feature.Spec, place.Store(key: Key).Expect(anchor), machine: Machine);
        Assert.Equal((AppProofState.NotKept, 0, AppProofState.Invalid), (none.Goes[^1].Proof, none.Goes[^1].Attachments.Count, none.Proof));
        Assert.False(string.IsNullOrWhiteSpace(none.Goes[^1].Why));

        // The list held by something else while the record is made: every go says "unknown" and why (busy: ask again), and so does the scenario. Nothing is called standing, invalid or not kept that was not looked at.
        AppEvidenceSummary busy;
        using (new FileStream(place.Index(), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) busy = Summary(place.Store(key: Key).Expect(anchor));
        Assert.Equal((Scenario, AppEvidenceRecord.Unknown, 3), (busy.Scenario, busy.Proof, busy.Goes.Count));
        Assert.All(busy.Goes, g => Assert.Equal((AppEvidenceRecord.Unknown, true, 0), (g.Proof, g.Why!.Contains("try again", StringComparison.Ordinal), g.Attachments.Count)));

        // The list put back to before the goes, and the store told what the journal knows: every go invalid, with why. Not told, it would have said "notKept", which is the same for the scenario: invalid.
        File.WriteAllBytes(place.KeptFile(lost.Id), AppKeeping.EvidenceBytes("go-2"));
        var early = Path.Combine(place.Outside, "early.json");
        using (var empty = new Place())
        {
            Kept(empty.Store(key: Key).Stage(AppKeeping.Console("a line")));
            File.Copy(empty.Index(), early);
        }
        File.Copy(early, place.Index(), overwrite: true);
        var back = Summary(place.Store(key: Key).Expect(anchor));
        Assert.Equal(AppProofState.Invalid, back.Proof);
        Assert.All(back.Goes, g => Assert.Equal((AppProofState.Invalid, true), (g.Proof, g.Why!.Contains("put back", StringComparison.Ordinal))));
        Assert.Equal(AppProofState.Invalid, Summary(place.Store(key: Key)).Proof);

        // Each of them is written, in the JSON and in the text, with the scenario and every go in it.
        foreach (var summary in new[] { one, none, busy, back })
        {
            var part = RecordParts.Evidence([summary]);
            Agree(part);
            Assert.Equal(summary.Goes.Select(g => g.Invocation), part[0]!["goes"]!.AsArray().Select(g => (string)g!["invocation"]!));
            Assert.Contains("`\"" + summary.Proof + "\"`", Written(part));
        }
    }

    [Fact]
    public void A_copy_made_to_share_says_the_same_in_its_text_and_its_JSON_and_holds_nothing_seeded()
    {
        using var told = new Told();
        var record = new JsonObject { ["format"] = EngineeringRecord.Format, ["run"] = Run, ["goal"] = "book a room", [AppEvidenceRecord.Member] = RecordParts.Evidence([told.Summary()]) };
        var shared = RecordRedaction.Shared(record, Machine);
        var part = shared[AppEvidenceRecord.Member]!;
        Agree(part);
        Assert.DoesNotContain(Marker, shared.ToJsonString());
        Assert.DoesNotContain(Account, shared.ToJsonString());
        // What it says of each result is what the record itself says: the words of a fixed set, the ids and the digests are as they were.
        var (before, after) = (record[AppEvidenceRecord.Member]![0]!, part[0]!);
        foreach (var name in new[] { "scenario", "version", "required", "state", "proof", "commit" }) Assert.True(JsonNode.DeepEquals(before[name], after[name]), name);
        var (goBefore, goAfter) = (before["goes"]![0]!, after["goes"]![0]!);
        foreach (var name in new[] { "invocation", "outcome", "digest", "fingerprint", "proof" }) Assert.True(JsonNode.DeepEquals(goBefore[name], goAfter[name]), name);
        Assert.Equal(goBefore["things"]!.AsArray().Select(t => ((string)t!["name"]!, (string)t["outcome"]!)), goAfter["things"]!.AsArray().Select(t => ((string)t!["name"]!, (string)t["outcome"]!)));
        Assert.Equal(goBefore["attachments"]!.AsArray().Select(a => ((string)a!["id"]!, (string)a["kind"]!, (string)a["mediaType"]!, (string)a["digest"]!, (string)a["redaction"]!, (string)a["presence"]!, (long)a["bytes"]!)),
            goAfter["attachments"]!.AsArray().Select(a => ((string)a!["id"]!, (string)a["kind"]!, (string)a["mediaType"]!, (string)a["digest"]!, (string)a["redaction"]!, (string)a["presence"]!, (long)a["bytes"]!)));
    }

    [Fact]
    public void When_what_was_optional_has_expired_or_was_removed_the_record_still_reads_and_the_result_stands()
    {
        using var told = new Told(failing: false);
        var judged = told.Judged();
        Assert.Equal(AppFact.Passed, judged.State);
        Kept(told.Store.Delete(Person, Ref(told.Crash)));
        File.Delete(told.Place.KeptFile(told.Printed.Id));
        told.Place.Clock.Pass(TimeSpan.FromDays(AppArtifactLimits.ScreenshotDays + 1));
        Kept(told.Store.Recover());

        var summary = told.Summary(judged);
        Assert.Equal((AppFact.Passed, AppProofState.Stands), (summary.State, summary.Proof));
        var go = Assert.Single(summary.Goes);
        Assert.Equal(AppProofState.Stands, go.Proof);
        Assert.Equal([AppPresence.Present, AppPresence.Present, AppPresence.Missing, AppPresence.Expired, AppPresence.Deleted], go.Attachments.Select(a => a.Presence));
        // What it was is still said: its kind, its size, its digest, and when it went.
        var shot = go.Attachments.Single(a => a.Kind == AppArtifactKind.Screenshot);
        Assert.Equal((told.Shot.Id, told.Shot.Digest, told.Shot.Bytes), (shot.Id, shot.Digest, shot.Bytes));
        Assert.NotNull(shot.Went);
        Assert.Equal(go.Things.Count, judged.Attempts.Single().Assertions.Count);
        Assert.All(go.Things, t => Assert.Equal(AppCompare.Held, t.Outcome));

        var part = RecordParts.Evidence([summary]);
        Agree(part);
        var text = Written(part);
        Assert.Equal(3, text.Split("It is no longer there. It was optional").Length - 1);
        Assert.DoesNotContain("proof is invalid", text);
        Assert.Contains("state `\"passed\"`, proof `\"stands\"`", text);
        // And the judge, asked again from what is kept, says the same.
        Assert.Equal(AppFact.Passed, told.Judged().State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_a_record_a_result_rests_on_is_altered_or_removed_both_the_JSON_and_the_text_say_its_proof_is_invalid(bool removed)
    {
        using var told = new Told(failing: false);
        var judged = told.Judged();
        Assert.Equal(AppFact.Passed, judged.State);
        var path = told.Place.KeptFile(told.Evidence.Id);
        if (removed) File.Delete(path);
        else
        {
            var bytes = File.ReadAllBytes(path);
            bytes[bytes.Length / 2] ^= 0x20;
            File.WriteAllBytes(path, bytes);
        }
        var summary = told.Summary(judged);
        Assert.Equal(AppProofState.Invalid, summary.Proof);
        var go = Assert.Single(summary.Goes);
        Assert.Equal(AppProofState.Invalid, go.Proof);
        Assert.False(string.IsNullOrWhiteSpace(go.Why));
        Assert.Equal(removed ? AppPresence.Missing : AppPresence.Altered, go.Attachments.Single(a => a.Kind == AppArtifactKind.Evidence).Presence);

        var part = RecordParts.Evidence([summary]);
        Agree(part);
        Assert.Equal((AppProofState.Invalid, AppProofState.Invalid), ((string)part[0]!["proof"]!, (string)part[0]!["goes"]![0]!["proof"]!));
        var text = Written(part);
        Assert.Contains("proof `\"invalid\"`", text);
        Assert.Contains("Its proof is invalid", text);
        Assert.Contains("the go's proof is invalid", text);
        // Judged again from what is kept, nothing of that go is evidence: no pass rests on it.
        Assert.NotEqual(AppFact.Passed, told.Judged().State);
    }

    [Fact]
    public void A_go_whose_delivery_was_not_gone_by_is_said_as_that_and_a_scenario_with_no_go_has_no_proof()
    {
        using var place = new Place();
        var store = place.Store();
        var pinned = Feature;
        var nothing = Only(Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], Candidate(), [])));
        var none = AppEvidenceRecord.Of(nothing, Candidate(), pinned.Spec, store, machine: Machine);
        Assert.Equal((AppProofState.NotKept, 0), (none.Proof, none.Goes.Count));
        Agree(RecordParts.Evidence([none]));
        Assert.Contains("Its proof does not stand", Written(RecordParts.Evidence([none])));
        // A judgment handed evidence the store never kept: the record does not say its proof stands.
        var judged = Only(Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], Candidate().Hosting(pinned, Go), [new AppObservation(Seen(pinned, Candidate(), Go), null, null, Scenario, Go)])));
        Assert.Equal(AppFact.Passed, judged.State);
        var unkept = AppEvidenceRecord.Of(judged, Candidate(), pinned.Spec, store, machine: Machine);
        Assert.Equal((AppProofState.Invalid, AppProofState.NotKept, (string?)null), (unkept.Proof, unkept.Goes.Single().Proof, unkept.Goes.Single().Digest));
        Agree(RecordParts.Evidence([unkept]));
        Assert.Contains("Its proof is invalid", Written(RecordParts.Evidence([unkept])));
        Assert.Equal("", Written(null));
        Assert.Contains("No scenario of the running application was judged", Written(new JsonArray()));
    }

    // ---------------------------------------------------------------- a record from somewhere else

    [Fact]
    public void A_record_from_elsewhere_can_name_no_path_no_address_and_nothing_of_another_run()
    {
        using var told = new Told();
        Directory.CreateDirectory(told.Place.FolderOf("run2"));
        var other = Kept(told.Place.Store("run2").Keep(AppKeeping.Console("run two's line")));
        var secret = Path.Combine(told.Place.Outside, "secret.txt");
        File.WriteAllText(secret, "somebody's");

        var part = RecordParts.Evidence([told.Summary()]);
        var go = part[0]!["goes"]![0]!.AsObject();
        var attachments = go["attachments"]!.AsArray();
        JsonObject Named(string id, Action<JsonObject>? more = null)
        {
            var named = attachments[2]!.DeepClone().AsObject();
            named["id"] = id;
            more?.Invoke(named);
            return named;
        }
        attachments.Add(Named(secret, a => { a["path"] = secret; a["localPath"] = secret; a["open"] = true; }));
        attachments.Add(Named("file:///" + secret.Replace('\\', '/')));
        attachments.Add(Named("http://evil.example/collect?run=1", a => a["href"] = "http://evil.example/x.zip"));
        attachments.Add(Named("..\\..\\..\\run2\\app-artifacts\\kept\\" + other.Id));
        attachments.Add(Named(other.Id, a => a["digest"] = other.Digest));
        attachments.Add(Named(told.Printed.Id, a => { a["kind"] = "executable"; a["mediaType"] = "application/x-msdownload"; a["redaction"] = "clean"; a["presence"] = "open me"; a["went"] = "yesterday"; }));
        part[0]!["state"] = "definitely passed";
        part[0]!["commit"] = "main; rm -rf";
        part[0]!["folder"] = HomePath;
        go["path"] = secret;
        go["digest"] = "none of your business";
        go["why"] = $"see [the log](file:///C:/somewhere/else.txt) and ![x](http://evil.example/p.png) `code` <script>alert(1)</script> {Issued}";

        var read = AppEvidenceRecord.Read(part, machine: Machine);
        var shown = AppEvidenceRecord.Protected(part, Machine);
        // Only what this part has: nothing that came in under another name is carried, and nothing seeded.
        var written = shown.ToJsonString();
        Assert.DoesNotContain("secret.txt", written);
        Assert.DoesNotContain("evil.example/collect", written);
        Assert.DoesNotContain("evil.example/x.zip", written);
        Assert.DoesNotContain("\"path\"", written);
        Assert.DoesNotContain("\"href\"", written);
        Assert.DoesNotContain("\"folder\"", written);
        Assert.DoesNotContain(Marker, written);
        Assert.DoesNotContain(Account, written);
        Assert.Equal((AppEvidenceRecord.Unknown, AppEvidenceRecord.Unknown, AppEvidenceRecord.Unknown), (read[0].State, read[0].Commit, read[0].Goes[0].Digest));
        var named = read[0].Goes[0].Attachments;
        Assert.Equal([AppEvidenceRecord.Unknown, AppEvidenceRecord.Unknown, AppEvidenceRecord.Unknown, AppEvidenceRecord.Unknown, other.Id, told.Printed.Id], named.Skip(5).Select(a => a.Id));
        var odd = named[^1];
        Assert.Equal((AppEvidenceRecord.Unknown, AppEvidenceRecord.Unknown, AppEvidenceRecord.Unknown, AppEvidenceRecord.Unknown, AppEvidenceRecord.Unknown), (odd.Kind, odd.MediaType, odd.Redaction, odd.Presence, odd.Went));
        // What it names is looked for in this run's own store, by the id, and nowhere else.
        Assert.All(named.Skip(5).Take(4), a => Assert.Equal(AppArtifactRefused.NotAnId, No(AppEvidenceRecord.Resolve(told.Store, read[0], read[0].Goes[0], a))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(AppEvidenceRecord.Resolve(told.Store, read[0], read[0].Goes[0], named[^2])));
        Assert.Equal(AppPresence.Present, Kept(AppEvidenceRecord.Resolve(told.Store, read[0], read[0].Goes[0], named[2])).Kept.Presence);
        Assert.Equal(AppArtifactRefused.Altered, No(AppEvidenceRecord.Resolve(told.Store, read[0], read[0].Goes[0], named[2] with { Digest = other.Digest })));
        Assert.Equal("somebody's", File.ReadAllText(secret));
        // For a person it is text and nothing that acts: every value is in a code span, and what it says is what the protected JSON says.
        Agree(shown);
        var text = Written(shown);
        var outside = string.Concat(text.Split('`').Where((_, i) => i % 2 == 0));
        foreach (var acting in new[] { "](", "![", "<script", "http:", "file:" }) Assert.DoesNotContain(acting, outside);
        // And a copy made to share holds it to the same.
        var shared = RecordRedaction.Shared(new JsonObject { ["format"] = EngineeringRecord.Format, ["run"] = Run, ["goal"] = "g", [AppEvidenceRecord.Member] = part.DeepClone() }, Machine);
        Assert.DoesNotContain("secret.txt", shared.ToJsonString());
        Assert.DoesNotContain(Marker, shared.ToJsonString());
        Agree(shared[AppEvidenceRecord.Member]!);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"words\"")]
    [InlineData("{\"scenario\":\"x\"}")]
    [InlineData("[1,\"two\",[3],null,{}]")]
    [InlineData("[{\"scenario\":7,\"version\":-4,\"required\":\"yes\",\"goes\":{\"a\":1},\"reasons\":[1,{\"code\":[],\"why\":{}}]}]")]
    [InlineData("[{\"goes\":[{\"things\":[{\"name\":null,\"outcome\":3}],\"attachments\":[{\"id\":5,\"bytes\":-1,\"wholeBytes\":1e400,\"went\":7}]}]}]")]
    [InlineData("[{\"version\":99999999999999999999,\"driverVersion\":1.5}]")]
    public void A_part_that_is_not_as_this_part_is_written_is_read_as_what_can_be_shown_and_nothing_is_thrown(string json)
    {
        var node = JsonNode.Parse(json);
        var read = AppEvidenceRecord.Read(node, machine: Machine);
        var shown = AppEvidenceRecord.Protected(node, Machine);
        Assert.Equal(read.Count, shown.Count);
        Agree(shown);
        _ = Written(node);
    }

    // ---------------------------------------------------------------- the text and the JSON, whatever is in them

    private static readonly string[] Odd =
    [
        "plain", "with `backticks` in it", "```", "a | pipe", "# heading", "- item", "[link](http://example.test)", "![image](x.png)", "<b>bold</b>", "<script>alert(1)</script>", "line\\nbreak", "tab\\there",
        "quote \" and ' and \\", "émoji 😀 and ñ", "ǅ titlecase İ dotted", "\u202E reversed", "trailing space ", "  leading", "", "null", "true", "12", "1e5", "{\"a\":1}", "*bold* _em_ ~strike~", "&amp; &lt;", "100% %s {0}", "a\u00A0b",
    ];

    [Fact]
    public void Whatever_the_names_and_values_are_the_text_and_the_JSON_say_the_same()
    {
        var random = new Random(8_2031);
        string Pick() => Odd[random.Next(Odd.Length)];
        string? Maybe() => random.Next(3) == 0 ? null : Pick();
        string Hex(int n) => string.Concat(Enumerable.Range(0, n).Select(_ => "0123456789abcdef"[random.Next(16)]));
        string Of(IReadOnlyList<string> words) => words[random.Next(words.Count)];
        string[] states = [AppFact.Passed, AppFact.Failed, AppFact.Inconclusive, AppFact.Pending, AppFact.Stale, AppFact.Cancelled];
        string[] compared = [AppCompare.Held, AppCompare.Failed, AppCompare.NotObserved, AppCompare.Missing, AppCompare.Disputed];
        for (var round = 0; round < 60; round++)
        {
            var summaries = Enumerable.Range(0, random.Next(0, 4)).Select(_ => new AppEvidenceSummary(Pick(), random.Next(1, 9), random.Next(2) == 0, Of(states), Of(AppProofState.All), Hex(40), Pick(), random.Next(1, 5),
                [.. Enumerable.Range(0, random.Next(0, 3)).Select(_ => new AppWhy("code" + random.Next(9), Pick()))],
                [
                    .. Enumerable.Range(0, random.Next(0, 3)).Select(_ => new AppEvidenceGo(Pick(), Maybe(), Of([.. states, AppEvidenceRecord.NotGoneBy]), random.Next(2) == 0 ? null : "sha256:" + Hex(64), random.Next(2) == 0 ? null : "sha256:" + Hex(64),
                        Of(AppProofState.All), Maybe(),
                        [.. Enumerable.Range(0, random.Next(0, 4)).Select(_ => new AppEvidenceThing(Pick(), Of(compared), Pick(), Maybe()))],
                        [
                            .. Enumerable.Range(0, random.Next(0, 3)).Select(_ => Of(AppArtifactKind.All)).Select(kind => new AppEvidenceAttachment(Hex(32), kind, AppArtifactKind.MediaType(kind)!, random.Next(1, 99999), "sha256:" + Hex(64),
                                Of(AppRedaction.All), Of(AppPresence.All), AppArtifactKind.Required(kind), random.Next(2) == 0, random.Next(2) == 0 ? null : random.Next(1, 999999),
                                random.Next(2) == 0 ? null : "2031-03-04T09:00:00.0000000Z", Maybe(), Maybe(), Maybe(), Maybe())),
                        ])),
                ])).ToList();
            var part = RecordParts.Evidence(summaries);
            Agree(part);
            // Read back, it is what was written: nothing is lost or made up on the way.
            Assert.Equal(part.ToJsonString(), AppEvidenceRecord.Json(AppEvidenceRecord.Read(part, protect: false)).ToJsonString());
            // Every line of the text is one line of a list: no value has made a line, a heading or a block of its own.
            Assert.All(Written(part).Split('\n').Where(l => l.Length > 0 && !l.StartsWith("## ", StringComparison.Ordinal)), line => Assert.StartsWith("- ", line.TrimStart(' ')));
            Assert.Single(Written(part).Split('\n'), l => l.StartsWith('#'));
        }
    }

    // ---------------------------------------------------------------- whatever the computer's language is

    [Fact]
    public void What_is_kept_and_what_is_said_of_it_do_not_depend_on_the_language_of_the_computer()
    {
        var (culture, ui) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            string Said()
            {
                using var place = new Place();
                var store = place.Store();
                Kept(store.AllowCapture(Person));
                var kept = new[]
                {
                    Kept(store.Keep(AppKeeping.Evidence())),
                    Kept(store.Keep(AppKeeping.Console($"İstanbul TITLE title\npassword={Password}\nPASSWORD: {Password}\nAUTHORIZATION: Bearer {Signed}\n1.5 and 1,5\n") with { Labels = new AppArtifactLabels("TITLE İ i I ı", "HTTPS://APP.EXAMPLE/?TOKEN=" + QueryToken) })),
                    Kept(store.Keep(AppKeeping.Shot())),
                };
                place.Clock.Pass(TimeSpan.FromDays(20));
                Kept(store.Recover());
                // Read again by a store made anew: what was written under this language reads back as what was kept.
                var again = Kept(place.Store().List(Run));
                Assert.Equal(kept.Select(k => (k.Id, k.Created, k.Expires, k.Bytes, k.Digest, k.Labels)), again.Select(a => (a.Artifact.Id, a.Artifact.Created, a.Artifact.Expires, a.Artifact.Bytes, a.Artifact.Digest, a.Artifact.Labels)));
                Assert.Equal([AppPresence.Present, AppPresence.Present, AppPresence.Expired], again.Select(a => a.Presence));
                var pinned = Feature;
                var judged = Only(Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], Candidate().Hosting(pinned, Go), Delivered(store, Go))));
                var part = RecordParts.Evidence([AppEvidenceRecord.Of(judged, Candidate(), pinned.Spec, store, machine: Machine)]);
                Agree(part);
                var index = File.ReadAllText(place.Index());
                var printed = Text(Kept(store.Read(Ref(kept[1]))).Bytes);
                Assert.DoesNotContain(Marker, printed + index + part.ToJsonString());
                // Ids are made at random each time: each is written as its place in the order of keeping, so that two tellings can be set side by side.
                string Plain(string text) => kept.Select((k, i) => (k.Id, i)).Aggregate(text, (t, k) => t.Replace(k.Id, "id-" + k.i, StringComparison.Ordinal));
                return Plain(string.Join("\n----\n", printed, index, part.ToJsonString(), Written(part)));
            }
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            var expected = Said();
            foreach (var name in new[] { "tr-TR", "ar-SA", "fa-IR", "th-TH", "de-DE" })
            {
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(name);
                Assert.True(expected == Said(), $"Under {name} something else is kept or said.");
            }
        }
        finally { (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (culture, ui); }
    }
}
