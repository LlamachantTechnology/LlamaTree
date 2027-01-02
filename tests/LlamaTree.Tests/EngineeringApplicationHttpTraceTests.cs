using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppHttpGoes;
using Answer = LlamaTree.Tests.LoopbackApp.Answer;

namespace LlamaTree.Tests;

/// <summary>
/// The HTTP driver after its last request: what writing a go down costs and how soon it ends when told to stop,
/// how large what is kept beside a go can be, and a scenario whose evidence no record could hold. Every server
/// here is a listener on 127.0.0.1 in this process.
/// </summary>
public class EngineeringApplicationHttpTraceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string Held = AssertionOutcome.Held, NotObserved = AssertionOutcome.NotObserved;

    private static AppHttpCompared Compared(AppHttpDelivery go, string step, string id) => Exchange(go, step).Compared.Single(c => c.Id == id);

    private static JsonObject AText() => new() { ["type"] = "string" };

    /// <summary>A booking whose id is kept, and then <paramref name="readings"/> readings of a note that is a text.</summary>
    private static List<JsonObject> KeepsAndReads(int readings)
    {
        var steps = new List<JsonObject> { Post("book", "/bookings", new JsonObject { ["start"] = "a", ["end"] = "b" }, 201, capture: new JsonObject { ["id"] = "id" }) };
        for (var g = 0; g < readings; g++) steps.Add(Get("g" + g, "/notes", 200, new JsonObject { ["note"] = AText() }));
        return steps;
    }

    // ---------------------------------------------------------------- what writing a go down costs

    [Fact]
    public async Task Told_to_stop_the_driver_ends_soon_however_long_what_it_kept_and_saw_is()
    {
        // The worst there is for looking for one text in another: an id of 250,000 letters is kept, and twelve notes follow that are that id but for their last letter.
        // Then a request that is never answered, and the driver is told to stop while it waits for it: everything before it is still to be written down.
        const int n = 250000;
        var (id, note) = (new string('a', n), new string('a', n - 1) + "b");
        var steps = KeepsAndReads(12);
        steps.Add(Get("last", "/last", 200));
        var pinned = Pinned("booking.long", [.. steps]);
        await using var app = new LoopbackApp(asked => asked.Method == "POST" ? Answer.Json(201, $$"""{"id":"{{id}}"}""") : asked.Target == "/last" ? Answer.Stalled : Answer.Json(200, $$"""{"note":"{{note}}"}"""));
        using var stop = new CancellationTokenSource();

        // Run on a worker as AppSession does. Timestamp the driver's return, including
        // delivery, before resuming the test or doing the fixture's evidence round trip.
        var driver = new AppHttpDriver(pinned, Quick with { Step = TimeSpan.FromSeconds(25), ObservationRetries = 0 });
        var driving = Task.Run(async () =>
        {
            await driver.DriveAsync(Bound(app.Origin), stop.Token);
            return Stopwatch.GetTimestamp();
        });
        Assert.Equal(14, await app.ArrivedAsync(14));
        Assert.False(driving.IsCompleted);
        var start = Stopwatch.GetTimestamp();
        stop.Cancel();
        var ended = await driving;
        var resumed = Stopwatch.GetTimestamp();
        var elapsed = Stopwatch.GetElapsedTime(start, ended);
        var go = ReadBack(Assert.IsType<AppHttpDelivery>(driver.Delivery));
        output.WriteLine($"Stop to delivery {elapsed}, test resumption {Stopwatch.GetElapsedTime(ended, resumed)}, evidence readback {Stopwatch.GetElapsedTime(resumed)}.");

        // A session leaves a driver behind that has not ended ten seconds after it was told to (and less where its cleanup is given less).
        Assert.True(elapsed >= TimeSpan.Zero && elapsed < TimeSpan.FromSeconds(5), $"Told to stop, the driver ended {elapsed} later.");
        Assert.Equal(AppCompletion.Interrupted, go.Completion);
        // What was seen is all there, whatever became of what is kept beside it.
        Assert.Equal(Held, Of(go, "book/capture.id").Outcome);
        Assert.All(Enumerable.Range(0, 12), g => Assert.Equal(Held, Of(go, $"g{g}/json.note").Outcome));
        Assert.Equal(NotObserved, Of(go, "last/status").Outcome);
        Assert.Equal(14, go.Exchanges.Count);
        // Beside the go every request is listed with how each thing came out. The values were more than is gone through after being told to stop, and say so.
        Assert.Equal(26, go.Exchanges.Sum(e => e.Compared.Count));
        Assert.Equal((Held, AppHttpDelivery.NoTime), (Compared(go, "g11", "json.note").Outcome, Compared(go, "g11", "json.note").Observed));
        Assert.DoesNotContain("aaaa", go.ToJson().ToJsonString());
    }

    [Fact]
    public async Task Long_texts_that_are_masked_are_found_inside_other_texts_each_as_itself_and_a_text_that_only_begins_like_one_is_shown()
    {
        // Three keys of 300 characters that begin alike for 100, each under a name that says a secret; and beside them texts that hold one of them, and one that holds only such a beginning.
        var begin = string.Concat(Enumerable.Range(0, 100).Select(i => (char)('a' + i % 26)));
        string Key(char c) => begin + new string(c, 200);
        var pinned = Pinned("booking.keys", Get("look", "/keys", 200, new JsonObject
        {
            ["apiKey"] = AText(), ["token"] = AText(), ["password"] = AText(), ["first"] = AText(), ["third"] = AText(), ["like"] = AText(), ["both"] = AText(),
        }));
        await using var app = new LoopbackApp(_ => Answer.Json(200, new JsonObject
        {
            ["apiKey"] = Key('x'), ["token"] = Key('y'), ["password"] = Key('z'),
            ["first"] = "the first is " + Key('x') + ".", ["third"] = "the third is " + Key('z') + ".", ["like"] = "no key: " + begin + new string('w', 200) + ".", ["both"] = Key('y') + Key('x'),
        }.ToJsonString()));

        var go = await DriveAsync(pinned, app.Origin);

        Assert.Equal((AppCompletion.Complete, 8), (go.Completion, go.Assertions.Count(a => a.Outcome == Held)));
        string Mask(string field) => Compared(go, "look", "json." + field).Observed.Trim('"');
        Assert.All(new[] { "apiKey", "token", "password" }, field => Assert.StartsWith("(not shown #", Mask(field)));
        Assert.Equal(3, new[] { Mask("apiKey"), Mask("token"), Mask("password") }.Distinct().Count());
        Assert.Equal(($"\"the first is {Mask("apiKey")}.\"", $"\"the third is {Mask("password")}.\"", $"\"{Mask("token")}{Mask("apiKey")}\""),
            (Compared(go, "look", "json.first").Observed, Compared(go, "look", "json.third").Observed, Compared(go, "look", "json.both").Observed));
        // What only begins like a key is none, and is shown as any text is: its beginning, and how long it is.
        Assert.StartsWith("\"no key: " + begin + "wwww", Compared(go, "look", "json.like").Observed);
        var kept = go.ToJson().ToJsonString();
        Assert.All("xyz", c => Assert.DoesNotContain(new string(c, 8), kept));
    }

    [Fact]
    public async Task A_long_text_that_is_all_but_what_was_kept_is_shown_as_its_beginning()
    {
        const int n = 250000;
        var (id, note) = (new string('a', n), new string('a', n - 1) + "b");
        var pinned = Pinned("booking.long", [.. KeepsAndReads(1)]);
        await using var app = new LoopbackApp(asked => asked.Method == "POST" ? Answer.Json(201, $$"""{"id":"{{id}}"}""") : Answer.Json(200, $$"""{"note":"{{note}}"}"""));

        var go = await DriveAsync(pinned, app.Origin);

        Assert.Equal((AppCompletion.Complete, Held, Held), (go.Completion, Of(go, "book/capture.id").Outcome, Of(go, "g0/json.note").Outcome));
        Assert.Equal("{id}", Compared(go, "book", "capture.id").Observed);
        var shown = Compared(go, "g0", "json.note").Observed;
        Assert.True(shown.StartsWith("\"aaaaaaaa", StringComparison.Ordinal) && shown.Length < 500 && shown.Contains("characters)", StringComparison.Ordinal), shown[..Math.Min(shown.Length, 600)]);
    }

    [Theory]
    [InlineData(8, true)]
    [InlineData(200, true)]
    [InlineData(201, false)]
    [InlineData(4000, false)]
    public async Task What_a_step_kept_is_written_as_its_name_inside_another_text_only_while_it_is_as_short_as_an_id(int length, bool named)
    {
        // What can stand in a path is 200 characters at most: anything longer that a step keeps is no id, and is not looked for inside other texts.
        var kept = string.Concat(Enumerable.Range(0, length).Select(i => (char)('a' + i % 26)));
        var pinned = Pinned("booking.kept",
            Post("book", "/bookings", new JsonObject { ["start"] = "a", ["end"] = "b" }, 201, capture: new JsonObject { ["id"] = "id" }),
            Get("read", "/notes", 200, new JsonObject { ["note"] = AText(), ["same"] = new JsonObject { ["captured"] = "id" } }));
        await using var app = new LoopbackApp(asked => asked.Method == "POST" ? Answer.Json(201, $$"""{"id":"{{kept}}"}""") : Answer.Json(200, $$"""{"note":"see {{kept}} here","same":"{{kept}}"}"""));

        var go = await DriveAsync(pinned, app.Origin);

        Assert.Equal((5, 5, AppCompletion.Complete), (go.Assertions.Count, go.Assertions.Count(a => a.Outcome == Held), go.Completion));
        // Where it is kept and where it is compared with, it is its name whatever its length.
        Assert.Equal(("{id}", "{id}"), (Compared(go, "book", "capture.id").Observed, Compared(go, "read", "json.same").Observed));
        var note = Compared(go, "read", "json.note").Observed;
        if (named) Assert.Equal("\"see {id} here\"", note);
        else Assert.StartsWith("\"see abcdefgh", note);
    }

    // ---------------------------------------------------------------- what could not be written down is not driven

    private static JsonObject Fields(int count, Func<int, string> name, Func<int, JsonNode> value)
    {
        var json = new JsonObject();
        for (var f = 0; f < count; f++) json[name(f)] = value(f);
        return json;
    }

    private static AppPinned Many(int steps, int fields, Func<int, string> name, Func<int, JsonNode> expected) =>
        Pinned("booking.many", [.. Enumerable.Range(0, steps).Select(i => Get($"s{i:000}", "/thing", 200, Fields(fields, name, expected)))]);

    [Fact]
    public async Task A_scenario_that_expects_more_than_a_record_lists_is_not_approved_and_not_driven_and_one_that_expects_as_many_is()
    {
        var body = Fields(199, f => $"f{f:000}", _ => 1).ToJsonString();
        await using var app = new LoopbackApp(_ => Answer.Json(200, body));

        // Ten steps of 199 fields and a status each: 2000 things, which is what a record lists.
        var most = await DriveAsync(Many(10, 199, f => $"f{f:000}", _ => 1), app.Origin);
        Assert.Equal((AppCompletion.Complete, AppEvidence.MaxAssertions, AppEvidence.MaxAssertions, 10), (most.Completion, most.Assertions.Count, most.Assertions.Count(a => a.Outcome == Held), app.Connections));

        // One step more: 2200 things. No record of such a go could be read. The first line of defence: it is not approved, so no go of it is asked for.
        var refused = Assert.ThrowsAny<Exception>(() => Many(11, 199, f => $"f{f:000}", _ => 1));
        Assert.Contains(AppRefused.InvalidExpectation, refused.Message);
        Assert.Contains("2200", refused.Message);

        // The driver without the store: an approved scenario given one step more afterwards, and handed to the driver as it is. The driver asks the
        // scenario's rules itself, which refuse it, and nothing is sent; nothing is listed as not looked at either, and what is delivered reads back
        // (DriveAsync). The driver's own count against the record's limit is behind that, and nothing reaches it: see AppHttpDriver.
        var approved = Many(10, 199, f => $"f{f:000}", _ => 1);
        var grown = approved with { Spec = approved.Spec with { Steps = [.. approved.Spec.Steps, approved.Spec.Steps[0] with { Id = "s010" }] } };
        Assert.Equal(11, grown.Spec.Steps.Count);
        var more = await DriveAsync(grown, app.Origin);
        Assert.Equal((AppCompletion.Unavailable, 10), (more.Completion, app.Connections));
        Assert.Empty(more.Exchanges);
        Assert.Empty(more.Assertions);
        Assert.Contains("The scenario is not one its driver can be given", more.Why);
    }

    // ---------------------------------------------------------------- what is read against what a record keeps

    [Theory]
    [InlineData("\\n", 43000, true)]
    [InlineData("\\n", 44000, false)]
    [InlineData("\\t", 44000, false)]
    [InlineData("\\u000a", 43000, true)]
    [InlineData("x", 250000, true)]
    public async Task A_list_full_of_line_ends_is_three_times_as_long_in_a_record_as_in_a_reply_and_past_what_a_record_keeps_it_is_not_looked_at(string escape, int count, bool kept)
    {
        // "\n" is two bytes in a reply and six characters ("\u000A") as a record writes it. So a reply well within what is read can hold a list that a record can't keep.
        var text = string.Concat(Enumerable.Repeat(escape, count));
        var pinned = Pinned("booking.look", Get("look", "/look", 200, new JsonObject { ["v"] = new JsonObject { ["type"] = "array" } }), Get("text", "/text", 200, new JsonObject { ["v"] = AText() }));
        await using var app = new LoopbackApp(asked => Answer.Json(200, asked.Target == "/look" ? "{\"v\":[\"" + text + "\"]}" : "{\"v\":\"" + text + "\"}"));

        var go = await DriveAsync(pinned, app.Origin, AppHttpPolicy.Default);

        Assert.True(Encoding.UTF8.GetByteCount(text) + 20 <= AppHttpPolicy.Default.MaxResponseBytes);
        // A text is kept whatever its length: whole, or as its beginning. It is always looked at.
        Assert.Equal(Held, Of(go, "text/json.v").Outcome);
        if (kept) Assert.Equal((Held, AppCompletion.Complete, (AppCut?)null), (Of(go, "look/json.v").Outcome, go.Completion, Of(go, "text/json.v").Cut));
        else
        {
            Assert.Equal((NotObserved, AppCompletion.Incomplete), (Of(go, "look/json.v").Outcome, go.Completion));
            Assert.Equal(AppHttpWhy.TooLargeToKeep, Compared(go, "look", "json.v").Reason);
            Assert.NotNull(Of(go, "text/json.v").Cut);
        }
    }

    // ---------------------------------------------------------------- how large what is kept beside a go can be

    private static int TraceBytes(AppHttpDelivery go) => Encoding.UTF8.GetByteCount(go.ToJson().ToJsonString());

    /// <summary>What the artifact service would keep of it: the same after its pass, as it writes it.</summary>
    private static int AfterThePass(AppHttpDelivery go)
    {
        var places = 0;
        return Encoding.UTF8.GetByteCount(AppArtifactText.Redact(go.ToJson(), AppArtifactText.Secrets(go.Pinned.Spec), null, ref places)!.ToJsonString());
    }

    [Fact]
    public async Task What_is_kept_beside_a_go_of_many_long_values_stays_within_its_size_and_says_what_it_left_out()
    {
        // 700 texts of 500 letters that are each written as six characters: as shown (400 of each) they would be some 1.7 million bytes.
        var value = new string('é', 500);
        var body = Fields(140, f => $"f{f:000}", _ => value).ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        await using var app = new LoopbackApp(_ => Answer.Json(200, body));

        var go = await DriveAsync(Many(5, 140, f => $"f{f:000}", _ => AText()), app.Origin);

        Assert.Equal((AppCompletion.Complete, 705, 705), (go.Completion, go.Assertions.Count, go.Assertions.Count(a => a.Outcome == Held)));
        Assert.True(TraceBytes(go) <= AppHttpDelivery.MaxTraceBytes, $"{TraceBytes(go)} bytes");
        var after = AfterThePass(go);
        Assert.True(after <= AppArtifactLimits.MaxTraceBytes, $"{after} bytes after the pass");
        // Every request and every thing compared is still named, with how it came out; values are left out from where the room ended, and say so.
        Assert.Equal((5, 0, 705, 0), (go.Exchanges.Count, go.LeftOut, go.Exchanges.Sum(e => e.Compared.Count), go.Exchanges.Sum(e => e.LeftOut)));
        Assert.All(go.Exchanges.SelectMany(e => e.Compared), c => Assert.Equal(Held, c.Outcome));
        Assert.StartsWith("\"éééé", Compared(go, "s000", "json.f000").Observed);
        Assert.Equal(AppHttpDelivery.NoRoom, Compared(go, "s004", "json.f139").Observed);
        Assert.True(go.Exchanges.SelectMany(e => e.Compared).Count(c => c.Observed != AppHttpDelivery.NoRoom) > 100);
    }

    [Fact]
    public async Task What_is_kept_beside_a_go_of_as_many_things_as_a_record_lists_under_the_longest_names_stays_within_its_size_and_counts_what_it_left_out()
    {
        // 2000 things, 1900 of them named in 200 characters ("json." and a field of 195): what a step expects is 4000 characters at most, which is nineteen such fields.
        // A name is 100 characters at most, so each is one inside another.
        static string Outer(int f) => $"f{f:000}".PadRight(97, 'n');
        var inner = new string('n', 97);
        string Name(int f) => Outer(f) + "." + inner;
        var body = Fields(19, Outer, _ => new JsonObject { [inner] = 1 }).ToJsonString();
        await using var app = new LoopbackApp(_ => Answer.Json(200, body));

        var go = await DriveAsync(Many(100, 19, Name, _ => 1), app.Origin);

        Assert.Equal((AppCompletion.Complete, 2000, 2000), (go.Completion, go.Assertions.Count, go.Assertions.Count(a => a.Outcome == Held)));
        Assert.True(TraceBytes(go) <= AppHttpDelivery.MaxTraceBytes, $"{TraceBytes(go)} bytes");
        var after = AfterThePass(go);
        Assert.True(after <= AppArtifactLimits.MaxTraceBytes, $"{after} bytes after the pass");
        // Every request is there. The things compared are there in the order of doing as far as there is room, and each request says how many of its own are not.
        Assert.Equal((100, 0, 2000), (go.Exchanges.Count, go.LeftOut, go.Exchanges.Sum(e => e.Compared.Count + e.LeftOut)));
        Assert.True(go.Exchanges.Sum(e => e.LeftOut) > 0 && go.Exchanges[0].LeftOut == 0 && go.Exchanges[0].Compared.Count == 20);
        Assert.Equal(go.Exchanges.Sum(e => e.LeftOut), go.ToJson()["exchanges"]!.AsArray().Sum(e => e!["comparedLeftOut"]!.GetValue<int>()));
    }
}
