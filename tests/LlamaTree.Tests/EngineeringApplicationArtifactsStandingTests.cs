using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
using static LlamaTree.Tests.AppJudging;
using static LlamaTree.Tests.AppKeeping;

namespace LlamaTree.Tests;

/// <summary>
/// What a store answers when what it kept no longer stands, asked through the judge itself: a record that is lost,
/// altered or put back never makes a judgment better than the record did; "nothing was kept", "can't be read" and
/// "busy" are three answers; a list that was taken away or put back is not an empty store; a file of any length
/// makes no call throw; and each condition has one answer.
/// </summary>
public class EngineeringApplicationArtifactsStandingTests
{
    private static readonly AppActor Person = AppSpecs.Owner;

    private static readonly AppArtifactLimits Small = new() { ConsoleBytes = 64, GoOptionalCount = 4, GoOptionalBytes = 4000, OptionalCount = 6, OptionalBytes = 6000, RequiredCount = 4, RequiredBytes = 64 * 1024 };

    private static AppArtifact Keep(AppArtifacts store, AppArtifactOffer offer) => Kept(store.Keep(offer));

    private static (string State, string? Code) Proof(AppArtifacts store, string go = Go)
    {
        var proof = Kept(store.Proof(Run, go));
        return (proof.State, proof.Code);
    }

    private static string Codes(AppScenarioResult result) => string.Join(",", result.Reasons.Select(r => r.Code));

    // ---------------------------------------------------------------- a record that no longer stands

    public static TheoryData<string> Losses() => ["the record removed", "the record altered", "the record longer than it was", "the list altered", "the list removed", "the list put back to before the go", "the folder removed", "the folder's word of another run"];

    [Theory]
    [MemberData(nameof(Losses))]
    public void A_failing_go_s_record_that_no_longer_stands_never_makes_the_judgment_better_than_the_record_did(string loss)
    {
        using var place = new Place();
        var store = place.Store(key: Key);
        Kept(store.AllowCapture(Person));
        var early = File.ReadAllBytes(place.Index());
        // The first go fails, the second passes: with both records the scenario is not passed.
        var failing = Keep(store, Evidence("go-1", (Count, "7")));
        Assert.Equal([Count], failing.SaidNames);
        var passing = Keep(store, Evidence("go-2"));
        Assert.Null(passing.SaidNames);
        Assert.Equal("", passing.Said);
        var with = Judged(store, Feature, "go-1", "go-2");
        Assert.NotEqual(AppFact.Passed, with.State);
        var anchor = store.Anchor!;

        var path = place.KeptFile(failing.Id);
        switch (loss)
        {
            case "the record removed": File.Delete(path); break;
            case "the record altered":
                var bytes = File.ReadAllBytes(path);
                bytes[^10] ^= 0x01;
                File.WriteAllBytes(path, bytes);
                break;
            case "the record longer than it was": File.AppendAllText(path, " "); break;
            case "the list altered":
                var list = JsonNode.Parse(File.ReadAllText(place.Index()))!.AsObject();
                list["artifacts"]!.AsArray().RemoveAt(0);
                File.WriteAllText(place.Index(), list.ToJsonString());
                break;
            case "the list removed": File.Delete(place.Index()); break;
            case "the list put back to before the go": File.WriteAllBytes(place.Index(), early); break;
            case "the folder removed": Directory.Delete(place.Root(), recursive: true); break;
            default: File.WriteAllText(Path.Combine(place.Root(), AppArtifacts.OfFile), "{\"schema\":1,\"run\":\"run2\"}"); break;
        }

        // Asked by a store made anew, which is told what the journal knows.
        var after = place.Store(key: Key).Expect(anchor);
        var proof = Kept(after.Proof(Run, "go-1"));
        Assert.Equal(AppProofState.Invalid, proof.State);
        var delivered = Kept(after.Observation(Run, "go-1", Scenario));
        Assert.Equal(AppDeliveredState.Unreadable, delivered.State);
        Assert.Null(delivered.Observation!.Evidence);
        // What the record said did not hold is handed on where the list still says it; where the list can't be gone by, that something did.
        Assert.Equal(loss.StartsWith("the record", StringComparison.Ordinal) ? [Count] : [AppObservation.SomethingFailed], delivered.Observation.Said);
        Assert.Equal(delivered.Observation.Said, proof.Said);
        var without = Judged(after, Feature, "go-1", "go-2");
        Assert.NotEqual(AppFact.Passed, without.State);
        // And the same for the go alone, and with the passing go asked first.
        Assert.NotEqual(AppFact.Passed, Judged(after, Feature, "go-1").State);
        Assert.NotEqual(AppFact.Passed, Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate().Hosting(Feature, "go-1", "go-2"), [.. Delivered(after, "go-2", "go-1")]))).State);
    }

    [Fact]
    public void A_record_in_which_everything_held_says_nothing_failed_and_one_that_was_not_whole_says_something_did()
    {
        using var place = new Place();
        var store = place.Store();
        Assert.Equal("", Keep(store, Evidence("go-1")).Said);
        var two = Keep(store, Evidence("go-2", (Count, "7"), (Code, "\"other\"")));
        Assert.Equal(new[] { Code, Count }.Order(StringComparer.Ordinal), two.SaidNames);
        // A go that did not go to its end, or was not put away, said something failed, whatever its assertions say.
        var stopped = Seen(Feature, Candidate(), "go-3") with { Completion = AppCompletion.All.First(c => c != AppCompletion.Complete) };
        var kept = store.Keep(new AppArtifactOffer(AppArtifactKind.Evidence, "go-3", Scenario, Utf8(stopped.ToJson().ToJsonString())));
        if (kept.Value is { } third) Assert.Contains(AppObservation.SomethingFailed, third.SaidNames!);
        // With the scenario at hand, a record that lacks something the scenario expects said something failed.
        var seen = Seen(Feature, Candidate(), "go-4");
        var lacking = seen with { Assertions = [.. seen.Assertions.Skip(1)] };
        var fourth = store.Keep(new AppArtifactOffer(AppArtifactKind.Evidence, "go-4", Scenario, Utf8(lacking.ToJson().ToJsonString())) { Spec = Feature.Spec });
        if (fourth.Value is { } short_) Assert.Contains(AppObservation.SomethingFailed, short_.SaidNames!);
        Assert.True(kept.Value != null || fourth.Value != null, "Neither a go that stopped nor one that lacks an assertion is read as an evidence record: this test shows nothing of them.");
        // What a record said is in the list, which is read back as it was written, and is of evidence only.
        var again = Kept(place.Store().List(Run));
        Assert.Equal(two.SaidNames, again.Single(a => a.Artifact.Id == two.Id).Artifact.SaidNames);
        Assert.Null(Keep(store, Console("a line", "go-2")).Said);
        Assert.Null(Keep(store, Trace(TraceOf(), "go-2")).Said);
    }

    // ---------------------------------------------------------------- none, unreadable, busy

    [Fact]
    public void A_go_that_never_became_ready_has_no_delivery_and_a_later_pass_is_judged_as_the_host_s_word_and_that_pass_alone()
    {
        using var place = new Place();
        var store = place.Store(key: Key);
        Keep(store, Evidence("go-2"));
        Assert.Equal(new AppDelivered(AppDeliveredState.None, null), Kept(store.Observation(Run, "go-1", Scenario)));
        Assert.Equal((AppProofState.NotKept, AppArtifactRefused.Missing), Proof(store, "go-1"));
        var target = Candidate().Troubled(Feature, "go-1", AppHostTrouble.NotReady).Hosting(Feature, "go-2");
        var given = Delivered(store, "go-1", "go-2");
        Assert.Single(given);
        var judged = Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], target, given)));
        // Exactly what the judge says of the host's word and the one delivery there is: nothing stands in for the go that delivered nothing.
        var expected = Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], target, [Delivered(Seen(Feature, Candidate(), "go-2"))])));
        Assert.Equal((expected.State, Codes(expected)), (judged.State, Codes(judged)));
        // Had "nothing kept" been handed on as a delivery that can't be read, the judge would have been told something the store does not know.
        var unread = Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], target, [new AppObservation(null, FactProblem.Invalid, "nothing", Scenario, "go-1"), .. given])));
        Assert.Equal(AppFact.Passed, judged.State);
        Assert.NotEqual(AppFact.Passed, unread.State);
    }

    [Fact]
    public void A_listed_go_that_has_delivered_nothing_yet_is_waited_for()
    {
        using var place = new Place();
        var store = place.Store(key: Key);
        // Something else of the run is kept: the list is there, and names nothing of this go.
        Keep(store, Evidence("go-0"));
        Assert.Equal(AppDeliveredState.None, Kept(store.Observation(Run, Go, Scenario)).State);
        Assert.Empty(Delivered(store, Go));
        var judged = Judged(store, Feature, Go);
        var waiting = Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate().Hosting(Feature, Go), [])));
        Assert.Equal((waiting.State, Codes(waiting)), (judged.State, Codes(judged)));
        Assert.Equal(AppFact.Pending, judged.State);
        // And busy is never an observation: there is no value to hand on.
        using (new FileStream(place.Index(), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var busy = store.Observation(Run, Go, Scenario);
            Assert.Equal((null, AppRefused.Busy), (busy.Value, busy.Code));
        }
    }

    [Fact]
    public void A_record_kept_for_another_scenario_than_is_asked_for_is_a_delivery_that_can_t_be_read()
    {
        using var place = new Place();
        var store = place.Store();
        Keep(store, Evidence());
        Assert.Equal(AppDeliveredState.Evidence, Kept(store.Observation(Run, Go, Scenario)).State);
        var other = Kept(store.Observation(Run, Go, "booking.other"));
        Assert.Equal((AppDeliveredState.Unreadable, null, "booking.other"), (other.State, other.Observation!.Evidence, other.Observation.Scenario));
        Assert.Equal([AppObservation.SomethingFailed], other.Observation.Said);
    }

    // ---------------------------------------------------------------- the list: taken away, put back

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_folder_is_made_with_an_empty_list_and_a_folder_without_its_list_is_invalid_and_never_empty(bool keyed)
    {
        using var place = new Place();
        var key = keyed ? Key : null;
        var store = place.Store(key: key);
        // Staging alone makes the folder, and the list is in it from that moment: sealed where there is a key, written no times yet.
        var staged = Kept(store.Stage(Evidence("go-1", (Count, "7"))));
        var list = JsonNode.Parse(File.ReadAllText(place.Index()))!;
        Assert.Equal((0, 0, keyed), ((int)list["generation"]!, list["artifacts"]!.AsArray().Count, list["check"] != null));
        Assert.Equal(new AppAnchor(0, "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(place.Index())))), place.Store(key: key).Expect(new AppAnchor(0, store.Anchor!.Digest)).Anchor);
        var kept = Kept(store.Finalize(staged));
        Assert.Equal(1, store.Anchor!.Generation);

        // The list is taken away. Nothing is "nothing kept": not for the go that has a record, and not for one that has none.
        File.Delete(place.Index());
        foreach (var asked in new[] { store, place.Store(key: key) })
        {
            Assert.Equal((AppProofState.Invalid, AppArtifactRefused.IndexMissing), Proof(asked, "go-1"));
            Assert.Equal((AppProofState.Invalid, AppArtifactRefused.IndexMissing), Proof(asked, "go-9"));
            Assert.Equal(AppDeliveredState.Unreadable, Kept(asked.Observation(Run, "go-9", Scenario)).State);
            Assert.Equal(AppArtifactRefused.IndexMissing, No(asked.List(Run)));
            Assert.Equal(AppArtifactRefused.IndexMissing, No(asked.Read(Ref(kept))));
            // The same go is not given a passing record in the failing one's place.
            Assert.Equal(AppArtifactRefused.IndexMissing, No(asked.Keep(Evidence("go-1"))));
            Assert.Equal(AppArtifactRefused.IndexMissing, No(asked.Stage(Evidence("go-1"))));
            Assert.Equal(AppArtifactRefused.IndexMissing, No(asked.AllowCapture(Person)));
            Assert.Null(asked.Capture);
            // And clearing away removes nothing: what is kept is still there.
            Assert.Equal(AppArtifactRefused.IndexMissing, No(asked.Recover()));
            Assert.True(File.Exists(place.KeptFile(kept.Id)), "Clearing away removed a record while the list was gone.");
        }
        Assert.False(File.Exists(place.Index()), "A list was written in the place of the one that was taken away.");
    }

    [Fact]
    public void With_the_key_an_empty_list_that_is_not_sealed_is_not_gone_by()
    {
        using var place = new Place();
        var store = place.Store(key: Key);
        var kept = Keep(store, Evidence("go-1", (Count, "7")));
        File.WriteAllText(place.Index(), new JsonObject { ["schema"] = 1, ["run"] = Run, ["generation"] = 0, ["capture"] = null, ["artifacts"] = new JsonArray() }.ToJsonString());
        Assert.Equal((AppProofState.Invalid, AppArtifactRefused.IndexAltered), Proof(store, "go-1"));
        Assert.Equal(AppArtifactRefused.IndexAltered, No(store.Keep(Evidence("go-1"))));
        Assert.Equal(AppArtifactRefused.IndexAltered, No(store.Recover()));
        Assert.True(File.Exists(place.KeptFile(kept.Id)));
    }

    [Fact]
    public void Clearing_away_removes_nothing_at_all_while_the_list_does_not_stand()
    {
        using var place = new Place();
        var store = place.Store(key: Key);
        var kept = Keep(store, Evidence());
        var printed = Keep(store, Console("a line"));
        // Something a stop left behind, old enough to be cleared away.
        var left = Kept(store.Stage(Console("left behind", "go-2")));
        place.Clock.Pass(TimeSpan.FromDays(400));
        var list = File.ReadAllBytes(place.Index());
        File.WriteAllText(place.Index(), "{ not a list");
        Assert.Equal(AppRefused.Unreadable, No(store.Recover()));
        File.Delete(place.Index());
        Assert.Equal(AppArtifactRefused.IndexMissing, No(store.Recover()));
        Assert.True(File.Exists(place.KeptFile(kept.Id)) && File.Exists(place.KeptFile(printed.Id)) && File.Exists(place.StagingFile(left)), "Clearing away removed something while the list did not stand.");
        // With the list back, it does what it is for.
        File.WriteAllBytes(place.Index(), list);
        var cleaned = Kept(store.Recover());
        Assert.Equal((1, 1), (cleaned.Staged, cleaned.Expired));
        Assert.True(File.Exists(place.KeptFile(kept.Id)));
        Assert.False(File.Exists(place.KeptFile(printed.Id)) || File.Exists(place.StagingFile(left)));
    }

    [Fact]
    public void Every_write_counts_the_list_on_and_gives_the_anchor_the_caller_keeps()
    {
        using var place = new Place();
        var store = place.Store(key: Key);
        Assert.Null(store.Anchor);
        var seen = new List<AppAnchor>();
        void Wrote(long generation, AppAnchor? answered)
        {
            var anchor = store.Anchor!;
            // The call's own answer holds the list as it left it.
            Assert.Equal(anchor, answered);
            Assert.Equal((generation, "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(place.Index())))), (anchor.Generation, anchor.Digest));
            Assert.DoesNotContain(anchor, seen);
            seen.Add(anchor);
        }
        Wrote(1, Kept(store.AllowCapture(Person)));
        var evidence = Keep(store, Evidence());
        Wrote(2, evidence.Anchor);
        Wrote(3, Kept(store.Finalize(Kept(store.Stage(Trace(TraceOf()))))).Anchor);
        var printed = Keep(store, Console("a line"));
        Wrote(4, printed.Anchor);
        Wrote(5, Kept(store.Delete(Person, Ref(printed))).Anchor);
        Wrote(6, Kept(store.AllowCapture(Person, allowed: false)));
        // Staging, reading and a clearing away that finds nothing write no list; a call that had nothing to write answers the list as it found it.
        Kept(store.Stage(Console("staged only", "go-2")));
        Kept(store.List(Run));
        Assert.Equal(seen[^1], Kept(store.Recover()).Anchor);
        Assert.Equal(seen[^1], Keep(store, Evidence()).Anchor);
        Assert.Equal(seen[^1], Kept(store.Delete(Person, Ref(printed))).Anchor);
        Assert.Equal(seen[^1], store.Anchor);
        // The anchor is the call's, and no part of the entry: what is read has none, and is the same entry.
        var read = Kept(store.List(Run))[0].Artifact;
        Assert.Null(read.Anchor);
        Assert.Equal(evidence, read);
        Assert.Equal(evidence.GetHashCode(), read.GetHashCode());
        Assert.NotEqual(evidence, read with { Bytes = read.Bytes + 1 });
        // A clearing away that writes the list answers the list it wrote; one with no folder has none to answer.
        place.Clock.Pass(TimeSpan.FromDays(400));
        var other = Keep(store, Console("another line", "go-3"));
        Wrote(7, other.Anchor);
        place.Clock.Pass(TimeSpan.FromDays(400));
        Wrote(8, Kept(store.Recover()).Anchor);
        Directory.CreateDirectory(place.FolderOf("run-empty"));
        Assert.Null(Kept(place.Store("run-empty").Recover()).Anchor);
        // A store made anew reads the same anchor from the list; and one told an earlier anchor goes by the later list, which is then what it expects.
        var fresh = place.Store(key: Key);
        Kept(fresh.List(Run));
        Assert.Equal(seen[^1], fresh.Anchor);
        var later = place.Store(key: Key).Expect(seen[2]);
        Assert.Equal(seen[2], later.Anchor);
        Assert.True(Kept(later.Proof(Run, Go)).Stands);
        Assert.Equal(seen[^1], later.Anchor);
        // An anchor is never taken back to an earlier one.
        Assert.Equal(seen[^1], later.Expect(seen[0]).Anchor);
    }

    /// <summary>Files that write down every list that is put in place: how many times it was written, and what it came to.</summary>
    private sealed class Lists : JournalFiles
    {
        public System.Collections.Concurrent.ConcurrentDictionary<long, string> Written { get; } = new();

        public override void Replace(string temp, string path, string? backup)
        {
            if (Path.GetFileName(path) == AppArtifacts.IndexFile)
            {
                var bytes = File.ReadAllBytes(temp);
                Written[(long)JsonNode.Parse(bytes)!["generation"]!] = "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
            }
            base.Replace(temp, path, backup);
        }
    }

    [Fact]
    public async Task Two_threads_of_one_store_are_each_answered_the_anchor_of_their_own_write_and_never_the_other_s()
    {
        using var place = new Place();
        var files = new Lists();
        var store = place.Store(key: Key, files: files);
        Kept(store.AllowCapture(Person));
        const int Each = 40;
        var answers = new System.Collections.Concurrent.ConcurrentBag<(string Id, AppAnchor? Anchor, AppAnchor? Seen)>();
        Task Writer(int n) => Task.Run(() =>
        {
            for (var i = 0; i < Each; i++)
            {
                var kept = Kept(Patiently(() => store.Keep(Console($"writer {n} line {i}", $"go-{n}-{i}"))));
                // What the store as a whole last read or wrote, a moment later: the other thread may have written since.
                answers.Add((kept.Id, kept.Anchor, store.Anchor));
            }
        });
        // A third thread only reads, with the same store: it is never told of a list put back, since none was.
        var done = false;
        var refusals = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var reader = Task.Run(() =>
        {
            while (!Volatile.Read(ref done))
                if (store.List(Run) is { Value: null, Code: not AppRefused.Busy } refused) refusals.Enqueue(refused.Code + ": " + refused.Why);
        });
        await Task.WhenAll(Writer(1), Writer(2));
        Volatile.Write(ref done, true);
        await reader;
        Assert.Empty(refusals);

        var listed = Kept(store.List(Run));
        Assert.Equal(2 * Each, listed.Count);
        var answered = answers.ToDictionary(a => a.Id, a => a.Anchor);
        for (var place_ = 0; place_ < listed.Count; place_++)
        {
            // The list was written once when pictures were allowed, and then once for each thing kept, in the order the list holds them: each call is answered the list of its own write, as it was written.
            var anchor = answered[listed[place_].Artifact.Id];
            Assert.NotNull(anchor);
            Assert.Equal(place_ + 2, anchor!.Generation);
            Assert.Equal(files.Written[anchor.Generation], anchor.Digest);
        }
        Assert.Equal(2 * Each, answered.Values.Distinct().Count());
        Assert.Equal(store.Anchor, answered[listed[^1].Artifact.Id]);
        // (What the store as a whole knew a moment after each call is never an earlier list than the call's own.)
        Assert.All(answers, a => Assert.True(a.Seen!.Generation >= a.Anchor!.Generation));
    }

    public static TheoryData<string, string> Fills() => new()
    {
        { "quotes and letters of other alphabets", "é\"ü\" «ß» \\ " },
        { "markup", "<b>&amp;</b>'+' " },
        { "short secrets", "pw=x " },
        { "lines in the shape of a credential", "AKIAIOSFODNN7EXAMPLE\n" },
        { "marks that turn the reading and are not seen", "a\u202Eb\u200B\u2028\u001B[31m" },
        { "what the driver writes where it has no room", AppHttpDelivery.NoRoom + " " },
    };

    /// <summary>A trace in the shape the HTTP driver delivers, filled until it is as large as that driver ever makes one.</summary>
    private static JsonObject Largest(string fill)
    {
        string Value(int length) => string.Concat(Enumerable.Repeat(fill, length / fill.Length + 1))[..length];
        JsonObject Exchange(int n) => new()
        {
            ["step"] = "step-" + n, ["method"] = "POST", ["route"] = "/bookings/{id}", ["given"] = Value(600), ["result"] = "answered", ["tries"] = 1, ["durationMs"] = 12, ["status"] = 201, ["bytes"] = 4096, ["why"] = Value(300), ["inspection"] = false, ["comparedLeftOut"] = 0,
            ["compared"] = new JsonArray([.. Enumerable.Range(0, 4).Select(c => (JsonNode)new JsonObject { ["id"] = "json.thing" + c, ["outcome"] = "held", ["expected"] = Value(600), ["observed"] = Value(600), ["absent"] = false, ["reason"] = null, ["rule"] = "equals", ["why"] = Value(200) })]),
        };
        var trace = new JsonObject
        {
            ["scenario"] = Scenario, ["scenarioVersion"] = 1, ["completion"] = AppCompletion.Complete, ["why"] = Value(600), ["unknownOutcome"] = null, ["again"] = false, ["target"] = "http://127.0.0.1:5123", ["closed"] = AppCleanup.Complete, ["exchangesLeftOut"] = 0,
            ["exchanges"] = new JsonArray(),
        };
        var exchanges = trace["exchanges"]!.AsArray();
        var (head, one) = (Utf8(trace.ToJsonString()).Length, Utf8(Exchange(100).ToJsonString()).Length + 1);
        for (var n = 0; head + (exchanges.Count + 1) * one <= AppHttpDelivery.MaxTraceBytes; n++) exchanges.Add(Exchange(100 + n % 800));
        return trace;
    }

    [Theory]
    [MemberData(nameof(Fills))]
    public void The_largest_trace_the_HTTP_driver_delivers_is_kept_after_the_pass_whatever_is_in_it(string what, string fill)
    {
        using var place = new Place();
        var store = place.Store();
        Keep(store, Evidence());
        var trace = Largest(fill);
        var offered = Utf8(trace.ToJsonString());
        // As large as that driver ever makes one, to within one exchange; and that is within what may be handed over.
        Assert.InRange(offered.Length, AppHttpDelivery.MaxTraceBytes - 32 * 1024, AppHttpDelivery.MaxTraceBytes);
        Assert.True(AppHttpDelivery.MaxTraceBytes <= AppArtifactLimits.MaxTraceBytes);
        var kept = store.Keep(new AppArtifactOffer(AppArtifactKind.Trace, Go, Scenario, offered));
        Assert.True(kept.Value != null, $"A trace of {offered.Length} bytes with {what} in it was refused: {kept.Code}: {kept.Why}");
        Assert.Equal((AppRedaction.Redacted, true, true), (kept.Value!.Redaction, kept.Value.Required, kept.Value.Complete));
        Assert.InRange(kept.Value.Bytes, 1, (long)AppArtifactLimits.MaxTraceBytes * AppArtifactLimits.TraceKeptTimes);
        var bytes = Kept(store.Read(Ref(kept.Value))).Bytes;
        // It is the same trace: one JSON object, every exchange there, with what is no text as it was.
        var read = JsonNode.Parse(bytes)!;
        Assert.Equal(trace["exchanges"]!.AsArray().Count, read["exchanges"]!.AsArray().Count);
        Assert.Equal((Scenario, 201, "json.thing3"), ((string)read["scenario"]!, (int)read["exchanges"]!.AsArray()[^1]!["status"]!, (string)read["exchanges"]![0]!["compared"]![3]!["id"]!));
        // Nothing in it acts where it is printed, and a secret in it is gone.
        var text = Text(bytes);
        Assert.DoesNotContain(text, c => c < ' ' || c is >= '\u007F' and <= '\u009F' || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator);
        Assert.DoesNotContain("pw=x", text);
        Assert.DoesNotContain("AKIAIOSFODNN7EXAMPLE", text);
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
    }

    [Fact]
    public void A_trace_is_held_to_its_size_as_it_is_handed_over_and_written_no_longer_for_how_it_is_written()
    {
        using var place = new Place();
        var store = place.Store();
        Keep(store, Evidence());
        // Quotes and letters of other alphabets: written with as little escaping as JSON needs, it is no longer than it came.
        var trace = TraceOf(string.Concat(Enumerable.Repeat("é\"ü\" ", 2000)));
        // (Handed over in the shortest way JSON is written, so that any escaping that is not needed would show as bytes more.)
        var offered = Utf8(trace.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        var kept = Keep(store, new AppArtifactOffer(AppArtifactKind.Trace, Go, Scenario, offered));
        Assert.InRange(kept.Bytes, 1, offered.Length);
        Assert.Equal((string)trace["why"]!, (string)JsonNode.Parse(Kept(store.Read(Ref(kept))).Bytes)!["why"]!);
        // One byte more than may be handed over is refused, and nothing of it is kept.
        var most = new AppArtifactLimits { TraceBytes = offered.Length - 1 };
        Assert.Equal(AppArtifactRefused.TooLarge, No(place.Store("run-small", limits: most).Keep(new AppArtifactOffer(AppArtifactKind.Trace, Go, Scenario, offered))));
        Assert.Equal(AppEvidence.MaxFileBytes, AppArtifactLimits.MaxEvidenceBytes);
        Assert.Equal(AppEvidence.MaxAssertions, AppEvidenceRecord.MaxThings);
    }

    public static TheoryData<string> PutBack() => ["to before the trace", "to before the go", "to when pictures were allowed", "to another list of the same count", "with its folder", "by removing the folder"];

    [Theory]
    [MemberData(nameof(PutBack))]
    public void A_list_put_back_to_an_earlier_sealed_state_is_invalid_where_the_caller_gives_the_anchor(string how)
    {
        using var place = new Place();
        var store = place.Store(key: Key);
        var copy = Path.Combine(place.Outside, "copy");
        void Copy()
        {
            Directory.CreateDirectory(Path.Combine(copy, AppArtifacts.KeptFolder));
            foreach (var file in Directory.GetFiles(place.Root(), "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy, Path.GetRelativePath(place.Root(), file)))!);
                File.Copy(file, Path.Combine(copy, Path.GetRelativePath(place.Root(), file)), overwrite: true);
            }
        }
        Kept(store.AllowCapture(Person));
        if (how is "to when pictures were allowed" or "to before the go" or "with its folder") Copy();
        var evidence = Keep(store, Evidence("go-1", (Count, "7")));
        if (how == "to before the trace") Copy();
        var trace = Keep(store, Trace(TraceOf(), "go-1"));
        if (how == "to another list of the same count") Copy();
        if (how == "to another list of the same count") Keep(store, Console("a line", "go-1"));
        else Kept(store.AllowCapture(Person, allowed: false));
        if (how == "to another list of the same count")
        {
            // Two lists written the same number of times, with other things in them: the one that was put back is the one with the trace and no line; then another line is kept on top of it.
            var anchorOfOne = store.Anchor!;
            File.Copy(Path.Combine(copy, AppArtifacts.IndexFile), place.Index(), overwrite: true);
            Keep(place.Store(key: Key), Crash("another thing", "go-1"));
            Assert.Equal(anchorOfOne.Generation, Kept(place.Store(key: Key).List(Run)).Count + 1);
            var told = place.Store(key: Key).Expect(anchorOfOne);
            Assert.Equal((AppProofState.Invalid, AppArtifactRefused.RolledBack), Proof(told, "go-1"));
            return;
        }
        var anchor = store.Anchor!;
        Assert.True(Kept(store.Proof(Run, "go-1")).Stands);

        if (how == "by removing the folder") Directory.Delete(place.Root(), recursive: true);
        else if (how == "with its folder")
        {
            Directory.Delete(place.Root(), recursive: true);
            Directory.CreateDirectory(place.Root());
            foreach (var file in Directory.GetFiles(copy, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(place.Root(), Path.GetRelativePath(copy, file)))!);
                File.Copy(file, Path.Combine(place.Root(), Path.GetRelativePath(copy, file)));
            }
        }
        else File.Copy(Path.Combine(copy, AppArtifacts.IndexFile), place.Index(), overwrite: true);

        // Told what the journal knows, the store goes by nothing the earlier list says.
        var asked = place.Store(key: Key).Expect(anchor);
        Assert.Equal((AppProofState.Invalid, AppArtifactRefused.RolledBack), Proof(asked, "go-1"));
        var delivered = Kept(asked.Observation(Run, "go-1", Scenario));
        Assert.Equal((AppDeliveredState.Unreadable, true), (delivered.State, delivered.Observation!.Said!.SequenceEqual([AppObservation.SomethingFailed])));
        Assert.NotEqual(AppFact.Passed, Judged(asked, Feature, "go-1").State);
        Assert.Equal(AppArtifactRefused.RolledBack, No(asked.List(Run)));
        Assert.Equal(AppArtifactRefused.RolledBack, No(asked.Keep(Evidence("go-1"))));
        Assert.Equal(AppArtifactRefused.RolledBack, No(asked.Keep(Shot())));
        Assert.Equal(AppArtifactRefused.RolledBack, No(asked.AllowCapture(Person)));
        Assert.Null(asked.Capture);
        Assert.Equal(AppArtifactRefused.RolledBack, No(asked.Recover()));
        if (how is "to before the trace" or "to before the go" or "to when pictures were allowed")
            Assert.True(File.Exists(place.KeptFile(evidence.Id)) && File.Exists(place.KeptFile(trace.Id)), "Clearing away removed a record that a list put back no longer names.");
        if (how == "by removing the folder") Assert.False(Directory.Exists(place.Root()), "A folder that was removed was made again as an empty one.");

        // The limit, said as it is: a store that is not told the anchor sees none of this, since the earlier list was the host's own.
        var untold = place.Store(key: Key);
        switch (how)
        {
            case "to before the trace":
                Assert.True(Kept(untold.Proof(Run, "go-1")).Stands);
                Assert.Single(Kept(untold.Proof(Run, "go-1")).Records);
                break;
            case "to before the go" or "with its folder" or "by removing the folder":
                Assert.Equal(AppProofState.NotKept, Kept(untold.Proof(Run, "go-1")).State);
                break;
            default:
                Assert.NotNull(untold.Capture);
                break;
        }
    }

    [Fact]
    public void Without_a_key_a_list_of_the_same_count_and_other_contents_is_not_the_one_expected()
    {
        using var place = new Place();
        var store = place.Store();
        Keep(store, Evidence());
        var anchor = store.Anchor!;
        var list = JsonNode.Parse(File.ReadAllText(place.Index()))!.AsObject();
        list["capture"] = new JsonObject { ["surface"] = "window", ["at"] = FactRules.Time(Start) };
        File.WriteAllText(place.Index(), list.ToJsonString());
        Assert.NotNull(place.Store().Capture);
        Assert.Equal(AppArtifactRefused.RolledBack, No(place.Store().Expect(anchor).List(Run)));
        // The store that wrote the list expects it without being told.
        Assert.Equal(AppArtifactRefused.RolledBack, No(store.List(Run)));
        Assert.Null(store.Capture);
    }

    // ---------------------------------------------------------------- files of any length

    /// <summary>Files that are never read whole where they are not what a file of the store may be: what is read is counted.</summary>
    private static (Place Place, ReadCounting Files, AppArtifacts Store) Counted(byte[]? key = null)
    {
        var place = new Place();
        var files = new ReadCounting();
        return (place, files, place.Store(key: key, files: files));
    }

    [HollowFact]
    public void A_kept_file_of_gigabytes_is_altered_and_is_not_read_and_no_call_throws()
    {
        var (place, files, store) = Counted();
        using (place)
        {
            var evidence = Keep(store, Evidence());
            var printed = Keep(store, Console("a line"));
            foreach (var length in new[] { 600L * 1024 * 1024, 2300L * 1024 * 1024, 5L * 1024 * 1024 * 1024 })
            {
                foreach (var kept in new[] { evidence, printed })
                {
                    File.Delete(place.KeptFile(kept.Id));
                    Assert.Null(Hollow(place.KeptFile(kept.Id), length));
                }
                files.Read_.Clear();
                Assert.Equal(AppArtifactRefused.Altered, No(store.Read(Ref(evidence))));
                Assert.Equal(AppArtifactRefused.Altered, No(store.Export(Person, Ref(printed))));
                Assert.Equal(AppPresence.Altered, Kept(store.Look(Ref(printed))).Presence);
                Assert.Equal([AppPresence.Altered, AppPresence.Altered], Kept(store.List(Run)).Select(s => s.Presence));
                Assert.Equal((AppProofState.Invalid, AppArtifactRefused.Altered), Proof(store));
                Assert.Equal(AppDeliveredState.Unreadable, Kept(store.Observation(Run, Go, Scenario)).State);
                Kept(store.Recover());
                Assert.DoesNotContain(files.Read_, name => name.EndsWith(AppArtifacts.KeptEnding, StringComparison.Ordinal));
            }
            foreach (var kept in new[] { evidence, printed }) File.Delete(place.KeptFile(kept.Id));
        }
    }

    [HollowFact]
    public void A_staged_file_a_word_or_a_list_of_gigabytes_is_not_read_and_no_call_throws()
    {
        var (place, files, store) = Counted();
        using (place)
        {
            var kept = Keep(store, Evidence());
            const long Huge = 2300L * 1024 * 1024;
            var staged = Kept(store.Stage(Console("a line")));
            File.Delete(place.StagingFile(staged));
            Assert.Null(Hollow(place.StagingFile(staged), Huge));
            files.Read_.Clear();
            Assert.Equal(AppArtifactRefused.Altered, No(store.Finalize(staged)));
            Assert.False(File.Exists(place.StagingFile(staged)));
            Assert.DoesNotContain(files.Read_, name => name.EndsWith(AppArtifacts.StagedEnding, StringComparison.Ordinal));

            // The list.
            var list = File.ReadAllBytes(place.Index());
            File.Delete(place.Index());
            Assert.Null(Hollow(place.Index(), Huge));
            files.Read_.Clear();
            Assert.Equal(AppRefused.Unreadable, No(store.List(Run)));
            Assert.Equal(AppRefused.Unreadable, No(store.Read(Ref(kept))));
            Assert.Equal((AppProofState.Invalid, AppRefused.Unreadable), Proof(store));
            Assert.Equal(AppRefused.Unreadable, No(store.Keep(Console("another line"))));
            Assert.Equal(AppRefused.Unreadable, No(store.Recover()));
            Assert.Null(store.Capture);
            Assert.DoesNotContain(AppArtifacts.IndexFile, files.Read_);
            File.Delete(place.Index());
            File.WriteAllBytes(place.Index(), list);
            Assert.True(Kept(store.Proof(Run, Go)).Stands);

            // The folder's word: one of a megabyte is not read either.
            var word = Path.Combine(place.Root(), AppArtifacts.OfFile);
            foreach (var length in new[] { 1024L * 1024, Huge })
            {
                File.Delete(word);
                Assert.Null(Hollow(word, length));
                files.Read_.Clear();
                Assert.Equal(AppRefused.Unreadable, No(store.List(Run)));
                Assert.Equal(AppRefused.Unreadable, No(store.Read(Ref(kept))));
                Assert.Equal((AppProofState.Invalid, AppRefused.Unreadable), Proof(store));
                Assert.Equal(AppDeliveredState.Unreadable, Kept(store.Observation(Run, Go, Scenario)).State);
                Assert.Equal(AppRefused.Unreadable, No(store.Stage(Console("another line"))));
                Assert.Equal(AppRefused.Unreadable, No(store.Keep(Console("another line"))));
                Assert.Equal(AppRefused.Unreadable, No(store.AllowCapture(Person)));
                Assert.Equal(AppRefused.Unreadable, No(store.Delete(Person, Ref(kept))));
                Assert.Equal(AppRefused.Unreadable, No(store.Recover()));
                Assert.Null(store.Capture);
                Assert.DoesNotContain(AppArtifacts.OfFile, files.Read_);
            }
            File.Delete(word);
        }
    }

    /// <summary>Files whose reading fails in a way nobody foresaw.</summary>
    private sealed class Failing : JournalFiles
    {
        public Func<Exception>? Throw;

        public override byte[]? Read(string path) => Throw is { } thrown ? throw thrown() : base.Read(path);
    }

    public static TheoryData<string> Thrown() => ["OverflowException", "InvalidOperationException", "NullReferenceException", "OutOfMemoryException", "IOException", "UnauthorizedAccessException"];

    [Theory]
    [MemberData(nameof(Thrown))]
    public void Whatever_reading_a_file_throws_no_call_throws_and_only_what_something_else_holds_is_busy(string thrown)
    {
        using var place = new Place();
        var files = new Failing();
        var store = place.Store(files: files);
        var kept = Keep(store, Evidence());
        var staged = Kept(store.Stage(Console("a line")));
        files.Throw = thrown switch
        {
            "OverflowException" => () => new OverflowException("a file of two gigabytes"),
            "InvalidOperationException" => () => new InvalidOperationException("unforeseen"),
            "NullReferenceException" => () => new NullReferenceException("unforeseen"),
            "OutOfMemoryException" => () => new OutOfMemoryException("unforeseen"),
            "IOException" => () => new IOException("held"),
            _ => () => new UnauthorizedAccessException("not this account's"),
        };
        var expected = thrown is "IOException" or "UnauthorizedAccessException" ? AppRefused.Busy : AppRefused.Unreadable;
        Assert.Equal(expected, No(store.Read(Ref(kept))));
        Assert.Equal(expected, No(store.Look(Ref(kept))));
        Assert.Equal(expected, No(store.List(Run)));
        if (expected == AppRefused.Busy)
        {
            Assert.Equal(expected, No(store.Proof(Run, Go)));
            Assert.Equal(expected, No(store.Observation(Run, Go, Scenario)));
        }
        else
        {
            // What nobody foresaw is the proof being invalid, said as a value that no caller can take for anything else; and a delivery that can't be read, which said something failed.
            var proof = Kept(store.Proof(Run, Go));
            Assert.Equal((AppProofState.Invalid, AppRefused.Unreadable, false), (proof.State, proof.Code, proof.Stands));
            Assert.Equal([AppObservation.SomethingFailed], proof.Said);
            Assert.False(string.IsNullOrWhiteSpace(proof.Why));
            var delivered = Kept(store.Observation(Run, Go, Scenario));
            Assert.Equal((AppDeliveredState.Unreadable, null, Go, Scenario), (delivered.State, delivered.Observation!.Evidence, delivered.Observation.Invocation, delivered.Observation.Scenario));
            Assert.Equal([AppObservation.SomethingFailed], delivered.Observation.Said);
            Assert.NotEqual(AppFact.Passed, Only(Ask(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate().Hosting(Feature, Go), [delivered.Observation]))).State);
            // Asked of another run than the store's, it is the caller's mistake and no proof of anything.
            Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Proof("run2", Go)));
        }
        Assert.Equal(expected, No(store.Export(Person, Ref(kept))));
        Assert.Equal(expected, No(store.Stage(Console("another"))));
        Assert.Equal(expected, No(store.Finalize(staged)));
        Assert.Equal(expected, No(store.Keep(Console("another"))));
        Assert.Equal(expected, No(store.AllowCapture(Person)));
        Assert.Equal(expected, No(store.Delete(Person, Ref(kept))));
        Assert.Equal(expected, No(store.Recover()));
        Assert.Null(store.Capture);
        // Being cancelled is the one thing that is thrown on.
        files.Throw = () => new OperationCanceledException();
        Assert.Throws<OperationCanceledException>(() => store.List(Run));
        files.Throw = null;
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
    }

    // ---------------------------------------------------------------- one answer for each condition

    [Fact]
    public void The_folder_s_word_held_by_something_else_is_busy_from_every_call()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        var staged = Kept(store.Stage(Console("a line")));
        using (new FileStream(Path.Combine(place.Root(), AppArtifacts.OfFile), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(AppRefused.Busy, No(store.Read(Ref(kept))));
            Assert.Equal(AppRefused.Busy, No(store.Look(Ref(kept))));
            Assert.Equal(AppRefused.Busy, No(store.List(Run)));
            Assert.Equal(AppRefused.Busy, No(store.Proof(Run, Go)));
            Assert.Equal(AppRefused.Busy, No(store.Observation(Run, Go, Scenario)));
            Assert.Equal(AppRefused.Busy, No(store.Stage(Console("another"))));
            Assert.Equal(AppRefused.Busy, No(store.Finalize(staged)));
            Assert.Equal(AppRefused.Busy, No(store.Recover()));
            Assert.Null(store.Capture);
        }
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
        Kept(store.Finalize(staged));
    }

    [Fact]
    public void A_list_with_a_member_twice_is_damage_like_any_other()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        var written = File.ReadAllText(place.Index());
        foreach (var twice in new[] { written.Replace("\"artifacts\":", "\"artifacts\":[],\"artifacts\":"), written.Replace("\"id\":", "\"id\":\"" + new string('a', 32) + "\",\"id\":"), written.Replace("\"run\":", "\"run\":\"run2\",\"run\":") })
        {
            Assert.NotEqual(written, twice);
            File.WriteAllText(place.Index(), twice);
            Assert.Equal(AppRefused.Unreadable, No(store.List(Run)));
            Assert.Equal(AppRefused.Unreadable, No(store.Read(Ref(kept))));
            Assert.Equal((AppProofState.Invalid, AppRefused.Unreadable), Proof(store));
            Assert.Equal(AppDeliveredState.Unreadable, Kept(store.Observation(Run, Go, Scenario)).State);
            Assert.Equal(AppRefused.Unreadable, No(store.Keep(Console("a line"))));
            Assert.Equal(AppRefused.Unreadable, No(store.Recover()));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Something_planted_under_the_id_among_what_is_kept_is_said_as_that_and_what_is_kept_next_gets_a_new_id(bool folder)
    {
        using var place = new Place();
        var store = place.Store();
        Keep(store, Evidence());
        var staged = Kept(store.Stage(Console("a line")));
        var planted = place.KeptFile(staged.Id);
        if (folder) Directory.CreateDirectory(planted); else File.WriteAllText(planted, "somebody's");
        // Not "busy, try again" for ever: it says what is there, removes what was staged, and neither reads nor replaces what was planted.
        Assert.Equal(AppArtifactRefused.IdTaken, No(store.Finalize(staged)));
        Assert.False(File.Exists(place.StagingFile(staged)));
        Assert.Equal(AppArtifactRefused.NotStaged, No(store.Finalize(staged)));
        if (!folder) Assert.Equal("somebody's", File.ReadAllText(planted));
        Assert.Single(Kept(store.List(Run)));
        // Staged again, it has another id and is kept.
        var again = Kept(store.Stage(Console("a line")));
        Assert.NotEqual(staged.Id, again.Id);
        Assert.Equal(again.Id, Kept(store.Finalize(again)).Id);
    }

    /// <summary>Files under which something is planted among what is kept, under the id of whatever is staged, the first times.</summary>
    private sealed class Planting(int times) : JournalFiles
    {
        public int Left = times;
        public List<string> Planted { get; } = [];

        public override void Write(string path, byte[] bytes)
        {
            base.Write(path, bytes);
            if (!path.EndsWith(AppArtifacts.StagedEnding, StringComparison.Ordinal) || Left-- <= 0) return;
            var kept = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(path)!)!, AppArtifacts.KeptFolder);
            Directory.CreateDirectory(kept);
            Planted.Add(Path.Combine(kept, Path.GetFileName(path)[..32] + AppArtifacts.KeptEnding));
            File.WriteAllText(Planted[^1], "somebody's");
        }
    }

    [Fact]
    public void Keeping_tries_again_under_a_new_id_where_the_id_was_taken_and_says_so_where_it_is_taken_every_time()
    {
        using var place = new Place();
        var files = new Planting(2);
        var store = place.Store(files: files);
        var kept = Keep(store, Evidence());
        Assert.Equal(2, files.Planted.Count);
        Assert.DoesNotContain(place.KeptFile(kept.Id), files.Planted);
        Assert.All(files.Planted, planted => Assert.Equal("somebody's", File.ReadAllText(planted)));
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
        files.Left = 100;
        Assert.Equal(AppArtifactRefused.IdTaken, No(store.Keep(Console("a line"))));
        Assert.Equal(2 + AppArtifactLimits.IdTries, files.Planted.Count);
        Assert.Empty(Directory.GetFiles(Path.Combine(place.Root(), AppArtifacts.StagingFolder)));
    }

    [Fact]
    public void A_run_folder_that_is_a_link_is_refused_as_a_link()
    {
        using var place = new Place();
        var store = place.Store("run-linked");
        var real = Path.Combine(place.Outside, "real-run");
        Directory.CreateDirectory(real);
        Directory.CreateDirectory(Path.GetDirectoryName(place.FolderOf("run-linked"))!);
        if (!LinkFolder(place.FolderOf("run-linked"), real)) return;   // this account makes no links here: nothing to show
        try
        {
            Assert.Equal(AppArtifactRefused.Linked, No(store.Stage(new AppArtifactOffer(AppArtifactKind.Console, Go, Scenario, Utf8("a line")))));
            Assert.Equal(AppArtifactRefused.Linked, No(store.List("run-linked")));
            Assert.Equal(AppArtifactRefused.Linked, No(store.Recover()));
            Assert.Empty(Directory.GetFileSystemEntries(real));
        }
        finally { Unlink(place.FolderOf("run-linked")); }
    }

    // ---------------------------------------------------------------- smaller things

    [Fact]
    public void A_trace_is_kept_only_beside_its_go_s_evidence_and_for_that_evidence_s_scenario()
    {
        using var place = new Place();
        var store = place.Store();
        Assert.Equal(AppArtifactRefused.NoEvidence, No(store.Keep(Trace(TraceOf()))));
        Assert.False(Directory.Exists(Path.Combine(place.Root(), AppArtifacts.StagingFolder)) && Directory.GetFiles(Path.Combine(place.Root(), AppArtifacts.StagingFolder)).Length > 0);
        Keep(store, Evidence("go-2"));
        // Another go's evidence is not this go's.
        Assert.Equal(AppArtifactRefused.NoEvidence, No(store.Keep(Trace(TraceOf()))));
        Keep(store, Evidence());
        Assert.Equal(AppArtifactRefused.NotAsDeclared, No(store.Keep(Trace(TraceOf()) with { Scenario = "booking.other" })));
        var trace = Keep(store, Trace(TraceOf()));
        Assert.Equal([AppArtifactKind.Evidence, AppArtifactKind.Trace], Kept(store.Proof(Run, Go)).Records.Select(r => r.Artifact.Kind));
        Assert.Equal(trace.Id, Keep(store, Trace(TraceOf())).Id);
    }

    [Fact]
    public void What_was_removed_is_no_longer_one_of_its_kind_and_the_same_bytes_again_answer_that_they_were_removed()
    {
        using var place = new Place();
        var store = place.Store(limits: Small);
        var first = Keep(store, Console("first"));
        Keep(store, Console("second"));
        Assert.Equal(AppArtifactRefused.QuotaKind, No(store.Keep(Console("third"))));
        var gone = Kept(store.Delete(Person, Ref(first)));
        Assert.Equal(AppPresence.Deleted, gone.Gone!.Why);
        // The same bytes again: the entry that says they were removed, and nothing is kept anew.
        var again = Keep(store, Console("first"));
        Assert.Equal((first.Id, AppPresence.Deleted), (again.Id, again.Gone?.Why));
        Assert.Equal(AppArtifactRefused.Deleted, No(store.Read(Ref(again))));
        Assert.Equal(2, Kept(store.List(Run)).Count);
        // And there is room for one of the kind again.
        var third = Keep(store, Console("third"));
        Assert.Null(third.Gone);
        Assert.Equal(AppArtifactRefused.QuotaKind, No(store.Keep(Console("fourth"))));
    }

    [Fact]
    public void Every_read_is_for_the_store_s_own_run_also_of_an_id_the_store_holds()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        var printed = Keep(store, Console("a line"));
        // The id is one this store holds, and the digest is right: the run named is another, and that alone refuses it.
        foreach (var other in new[] { "run2", "", "RUN1", Run + " " })
        {
            Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Read(new AppArtifactRef(other, kept.Id, kept.Digest))));
            Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Read(new AppArtifactRef(other, kept.Id))));
            Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Look(new AppArtifactRef(other, kept.Id, kept.Digest))));
            Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Export(Person, new AppArtifactRef(other, printed.Id, printed.Digest))));
            Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Delete(Person, new AppArtifactRef(other, printed.Id, printed.Digest))));
            Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.List(other)));
            Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Proof(other, Go)));
            Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Observation(other, Go, Scenario)));
        }
        Assert.Null(Kept(store.Look(Ref(printed))).Artifact.Gone);
        Assert.Equal(kept.Id, Kept(store.Read(Ref(kept))).Artifact.Id);
    }

    [Fact]
    public void What_is_optional_takes_none_of_the_records_room_in_count_or_in_bytes()
    {
        using var place = new Place();
        var evidence = Evidence();
        var trace = Trace(TraceOf());
        // Room for exactly two records of exactly these lengths; what is optional is larger than that in count and in bytes.
        var places = 0;
        var traceBytes = Utf8(AppArtifactText.Redact(JsonNode.Parse(trace.Bytes)!, [], Machine, ref places)!.ToJsonString()).Length;
        var store = place.Store(limits: Small with { RequiredCount = 2, RequiredBytes = evidence.Bytes.Length + traceBytes, GoOptionalBytes = 100_000, OptionalBytes = 100_000 });
        Keep(store, Console("first"));
        Keep(store, Console("second"));
        Keep(store, Crash(new string('x', 5000)));
        Assert.Equal(3, Kept(store.List(Run)).Count);
        Keep(store, evidence);
        Keep(store, trace);
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
        Assert.Equal(AppArtifactRefused.QuotaRun, No(store.Keep(Evidence("go-2"))));
        // And the other way: records take none of the room of what is optional.
        Keep(store, Console("a line", "go-2"));
    }

    [Fact]
    public void A_folder_whose_word_names_another_run_is_read_by_nobody_whatever_its_list_says()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        // The list says this run, and stands; the folder's own word says another.
        File.WriteAllText(Path.Combine(place.Root(), AppArtifacts.OfFile), "{\"schema\":1,\"run\":\"run2\"}");
        Assert.Contains("\"run\":\"" + Run + "\"", File.ReadAllText(place.Index()));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Read(Ref(kept))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.List(Run)));
        Assert.Equal((AppProofState.Invalid, AppArtifactRefused.NotThisRuns), Proof(store));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Keep(Console("a line"))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Recover()));
        Assert.Null(store.Capture);
        // And a store of that other run, pointed at this folder, is refused by the list.
        Assert.NotNull(No(new AppArtifacts(place.FolderOf(Run), "run2", [place.Repo], place.Clock, machine: Machine).List("run2")));
    }

    [Fact]
    public void A_clock_set_forward_and_a_clearing_away_remove_what_then_seems_past_its_time_for_good()
    {
        using var place = new Place();
        var store = place.Store();
        Keep(store, Evidence());
        var printed = Keep(store, Console("a line"));
        // The clock is set forward; nothing is cleared away yet; it is set back: what had seemed past its time is read again.
        place.Clock.Pass(TimeSpan.FromDays(400));
        Assert.Equal(AppArtifactRefused.Expired, No(store.Read(Ref(printed))));
        place.Clock.Pass(TimeSpan.FromDays(-400));
        Kept(store.Read(Ref(printed)));
        // Set forward and cleared away, it is gone for good, as the class says: the store has no other clock to hold this one to.
        place.Clock.Pass(TimeSpan.FromDays(400));
        Assert.Equal(1, Kept(store.Recover()).Expired);
        place.Clock.Pass(TimeSpan.FromDays(-400));
        Assert.Equal(AppArtifactRefused.Expired, No(store.Read(Ref(printed))));
        Assert.False(File.Exists(place.KeptFile(printed.Id)));
        // A record has no time, and is there whatever the clock says.
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
    }

    /// <summary>Files that refuse the one step that puts a list in place.</summary>
    private sealed class NoList : JournalFiles
    {
        public bool Refuse;

        public override void Replace(string temp, string path, string? backup)
        {
            if (Refuse && Path.GetFileName(path) == AppArtifacts.IndexFile) throw new IOException("stopped before the list was put in place");
            base.Replace(temp, path, backup);
        }
    }

    [Fact]
    public void The_list_says_a_thing_is_removed_before_its_file_goes_so_a_stop_never_leaves_it_named_and_not_there()
    {
        using var place = new Place();
        var files = new NoList();
        var store = place.Store(files: files);
        var printed = Keep(store, Console("a line"));
        files.Refuse = true;
        // The list could not be written: the file has to be there still, and the entry says nothing of being removed.
        Assert.Equal(AppRefused.Busy, No(store.Delete(Person, Ref(printed))));
        Assert.True(File.Exists(place.KeptFile(printed.Id)), "The file went before the list said so.");
        var state = Kept(place.Store().Look(Ref(printed)));
        Assert.Equal((AppPresence.Present, null), (state.Presence, state.Artifact.Gone));
        // The same of what has expired, when it is cleared away.
        place.Clock.Pass(TimeSpan.FromDays(400));
        Assert.Equal(AppRefused.Busy, No(store.Recover()));
        Assert.True(File.Exists(place.KeptFile(printed.Id)), "The file went before the list said its time was up.");
        files.Refuse = false;
        Assert.Equal(1, Kept(store.Recover()).Expired);
        Assert.False(File.Exists(place.KeptFile(printed.Id)));
        Assert.Equal(AppPresence.Expired, Kept(place.Store().Look(Ref(printed))).Artifact.Gone!.Why);
    }
}
