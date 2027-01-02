using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppHttpGoes;
using Answer = LlamaTree.Tests.LoopbackApp.Answer;

namespace LlamaTree.Tests;

/// <summary>
/// The HTTP driver where a real failure could come out as trouble with the machine: what it reads and what a record
/// can keep, a reply that lacks what a step keeps, a status whose body is lost, the driver's own limits against a
/// field that is missing, what is shown beside a go, where it goes, and what a scenario can and can't say of the
/// sample. Every server here is a listener on 127.0.0.1 in this process, and every delivery is read back through
/// the record's strict reader (<see cref="AppHttpGoes.ReadBack"/>).
/// </summary>
public class EngineeringApplicationHttpLimitsTests
{
    private const string Held = AssertionOutcome.Held, Failed = AssertionOutcome.Failed, NotObserved = AssertionOutcome.NotObserved;

    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private static AppPinned Look(JsonObject json, string id = "booking.look") => Pinned(id, Get("look", "/look", 200, json));

    private static AppHttpCompared Compared(AppHttpDelivery go, string step, string id, bool inspection = false) => Exchange(go, step, inspection).Compared.Single(c => c.Id == id);

    private static string Ok(string body, string more = "") => $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n{more}Connection: close\r\n\r\n{body}";

    // ---------------------------------------------------------------- what is read can be kept and read back

    public static IEnumerable<object[]> Depths() => from depth in Enumerable.Range(26, 14) from lists in new[] { true, false } select new object[] { depth, lists };

    [Theory]
    [MemberData(nameof(Depths))]
    public async Task A_reply_as_deep_as_is_read_is_kept_and_reads_back_and_a_deeper_one_is_not_looked_at(int depth, bool lists)
    {
        // The body is that deep: an object, and in it "v", whose value is one less deep. Beside it something that is plainly wrong.
        var inner = lists ? new string('[', depth - 1) + new string(']', depth - 1) : string.Concat(Enumerable.Repeat("{\"a\":", depth - 1)) + "1" + new string('}', depth - 1);
        var pinned = Look(new JsonObject { ["v"] = new JsonObject { ["type"] = lists ? "array" : "object" }, ["n"] = 2 });
        await using var app = new LoopbackApp(_ => Answer.Json(200, $$"""{"n":1,"v":{{inner}}}"""));

        var go = await DriveAsync(pinned, app.Origin);

        Assert.Equal(30, AppHttpJson.MaxDepth);
        if (depth <= AppHttpJson.MaxDepth)
        {
            // Kept whole, and the failure beside it is a failure: the judge, reading the record back, says so.
            Assert.Equal((Held, inner), (Of(go, "look/json.v").Outcome, Of(go, "look/json.v").Actual));
            Assert.Equal((Failed, "1", AppCompletion.Complete), (Of(go, "look/json.n").Outcome, Of(go, "look/json.n").Actual, go.Completion));
            var result = Judged(pinned, go, go);
            Assert.True(result.State == AppFact.Failed, result.Explanation);
            Assert.Equal(["look/json.n"], result.Findings.Select(f => f.Name));
        }
        else
        {
            // Deeper than is read: the driver's own limit. Nothing of the body is called missing or wrong, and the go is no whole go.
            Assert.All(new[] { "look/json.v", "look/json.n" }, name => Assert.Equal((NotObserved, "null", false), (Of(go, name).Outcome, Of(go, name).Actual, Of(go, name).Absent)));
            Assert.Equal((AppHttpWhy.OverLimit, AppHttpNotJson.TooDeep), (Compared(go, "look", "json.v").Reason, Compared(go, "look", "json.v").Rule));
            Assert.Equal((Held, AppCompletion.Incomplete), (Of(go, "look/status").Outcome, go.Completion));
            Assert.Contains(AppHttpWhy.OverLimit, go.Why);
        }
    }

    /// <summary>A value an application might answer with, made from <paramref name="random"/>: deep, long, of many digits, of many items, or no JSON at all.</summary>
    private static string Hostile(Random random)
    {
        string Text(int length, string of) => "\"" + string.Concat(Enumerable.Range(0, length).Select(_ => of)) + "\"";
        switch (random.Next(12))
        {
            case 0:
                var depth = random.Next(1, 45);
                var opens = Enumerable.Range(0, depth).Select(_ => random.Next(2) == 0).ToList();
                return string.Concat(opens.Select(list => list ? "[" : "{\"k\":")) + "0" + string.Concat(Enumerable.Reverse(opens).Select(list => list ? "]" : "}"));
            case 1: return Text(random.Next(3990, 4012), "b");
            case 2: return Text(random.Next(1990, 2012), "\\\"");
            case 3: return Text(random.Next(600, 700), "\\u0001");
            case 4: return Text(random.Next(1990, 2012), "\U0001F600");
            case 5: return Text(random.Next(1, 5000), "\\ud800");                                   // half of a pair, standing alone
            case 6: return string.Concat(Enumerable.Range(0, random.Next(1, 45)).Select(_ => (char)('1' + random.Next(9)))) + (random.Next(3) == 0 ? "." + random.Next(1000) : "");
            case 7: return random.Next(2) == 0 ? "1e400" : "-0.0000000000000000000000000000000000001e-400";
            case 8: return "[" + string.Join(",", Enumerable.Range(0, random.Next(0, 3000))) + "]";
            case 9: return "{" + string.Join(",", Enumerable.Range(0, random.Next(0, 600)).Select(i => $"\"m{i}\":\"{new string('p', random.Next(20))}\"")) + "}";
            case 10: return """{"a":1,"a":2}""";
            default: return new[] { "null", "true", "\"b-2\"", "7", "\"\"", "\"b/2\"", "[]", "{}", "\"(not shown #1, 3 characters)\"" }[random.Next(9)];
        }
    }

    [Fact]
    public async Task Whatever_an_application_answers_the_evidence_of_the_go_reads_back_and_has_no_problem()
    {
        var pinned = Pinned("booking.hostile",
            Post("make", "/h", new JsonObject { ["n"] = 1 }, 201, new JsonObject { ["v"] = new JsonObject { ["type"] = "string" }, ["w"] = 1, ["x.y"] = new JsonObject { ["absent"] = true } },
                capture: new JsonObject { ["id"] = "v", ["other"] = "w" }, headers: new JsonObject { ["x-a"] = "1" }),
            Get("read", "/h/{id}", 200, new JsonObject { ["v"] = new JsonObject { ["captured"] = "id" }, ["w"] = new JsonObject { ["captured"] = "other" }, ["x"] = new JsonObject { ["type"] = "array", ["count"] = 1, ["where"] = new JsonObject { ["y"] = 1 } } }));
        var random = new Random(244);
        var (body, type) = (Encoding.UTF8.GetBytes("{}"), (string?)"application/json");
        await using var app = new LoopbackApp(_ => new Answer(201, type, body) { Headers = [KeyValuePair.Create("X-A", "1")] });
        var outcomes = new Dictionary<string, int>();
        var completions = new HashSet<string>();

        for (var i = 0; i < 300; i++)
        {
            var whole = random.Next(8) switch
            {
                0 => Hostile(random),                                                              // the whole body is it
                1 => $$"""{"v":{{Hostile(random)}},"w":{{Hostile(random)}},"x":{"y":{{Hostile(random)}}}""",   // cut short
                _ => $$"""{"v":{{Hostile(random)}},"w":{{Hostile(random)}},"x":{{(random.Next(2) == 0 ? "{\"y\":" + Hostile(random) + "}" : "[{\"y\":1},{\"y\":" + Hostile(random) + "}]")}}}""",
            };
            body = random.Next(20) == 0 ? [.. Encoding.UTF8.GetBytes(whole), 0xC3, 0x28] : Encoding.UTF8.GetBytes(whole);
            type = random.Next(10) switch { 0 => "text/html", 1 => null, 2 => "application/json; charset=utf-16", _ => "application/json" };

            // Read back by the strict reader inside, whatever came.
            var go = await DriveAsync(pinned, app.Origin, Quick with { MaxResponseBytes = 16 * 1024 });

            Assert.Equal(AppActions.Expected(pinned.Spec).Select(x => x.Step + "/" + x.Id), go.Assertions.Select(a => a.Step + "/" + a.Id));
            Assert.Contains(go.Completion, new[] { AppCompletion.Complete, AppCompletion.Incomplete });
            // Not looked at for a limit: never in a go that calls itself whole.
            Assert.True(go.Completion == AppCompletion.Incomplete || !go.Exchanges.SelectMany(e => e.Compared).Any(c => AppHttpWhy.Limit(c.Outcome, c.Reason)), "A go that did not see everything calls itself complete.");
            // Absent is said only of a body that was read as JSON.
            Assert.All(go.Exchanges.SelectMany(e => e.Compared).Where(c => c.Absent && c.Id.StartsWith("json.", StringComparison.Ordinal)), c => Assert.Null(c.Reason));
            completions.Add(go.Completion);
            foreach (var a in go.Assertions) outcomes[a.Outcome] = outcomes.GetValueOrDefault(a.Outcome) + 1;
        }

        // The answers were of every kind: things held, failed and were not looked at, in whole goes and in others.
        Assert.All(new[] { Held, Failed, NotObserved }, o => Assert.True(outcomes.GetValueOrDefault(o) > 20, $"{o}: {outcomes.GetValueOrDefault(o)}"));
        Assert.Equal(2, completions.Count);
    }

    [Fact]
    public void A_scenario_whose_field_the_evidence_record_cannot_name_is_refused_when_it_is_approved()
    {
        // A scenario may name a field in 400 characters; a record names what was seen in 200. It is not approved, so no go of it is asked for and no
        // driver is given it. (The driver has a check of its own for it, which nothing reaches any more: see AppHttpDriver, where it says why it stays.)
        var path = string.Join(".", "abcdefgh".Select(c => new string(c, 30)));
        Assert.Equal(247, path.Length);

        var refused = Assert.ThrowsAny<Exception>(() => Look(new JsonObject { ["count"] = 1, [path] = new JsonObject { ["absent"] = true } }));

        Assert.Contains(AppRefused.InvalidExpectation, refused.Message);
        Assert.Contains("252", refused.Message);   // as it is reported: "json." and the field
        // One of 200 characters as it is reported ("json." and the field) is approved.
        Assert.NotNull(Look(new JsonObject { [path[..195]] = new JsonObject { ["absent"] = true } }));
    }

    // ---------------------------------------------------------------- read whole, and more than a record keeps

    public static IEnumerable<object[]> TooLarge() =>
    [
        ["""{"type":"array","count":1}""", "[" + string.Join(",", Enumerable.Range(0, 60000)) + "]"],                                                                     // more than a record keeps of one thing
        ["""{"type":"object"}""", $$"""{"a":"{{new string('p', 200000)}}","b":"{{new string('p', 200000)}}"}"""],
        ["1", "1e400"],
        ["1", "12345678901234567890123456789"],                                                                                                                          // 29 digits
    ];

    public static IEnumerable<object[]> Decidable() =>
    [
        ["""{"type":"array","count":1}""", "[" + string.Join(",", Enumerable.Range(0, 2000)) + "]"],                                                                      // 2000 items where one is expected
        ["""{"type":"array","count":1,"where":{"id":"x"}}""", $$"""[{"id":"x"},{"id":"x"},{"id":"pad","note":"{{new string('p', 4000)}}"}]"""],                            // a row twice, behind a long note in another
        ["""{"type":"array"}""", $$"""{"note":"{{new string('p', 4000)}}"}"""],
    ];

    [Theory]
    [MemberData(nameof(Decidable))]
    public async Task What_was_read_whole_and_is_wrong_has_failed_however_long_it_is_and_the_judge_says_so_from_the_record(string expected, string value)
    {
        var pinned = Look(new JsonObject { ["v"] = JsonNode.Parse(expected) });
        await using var app = new LoopbackApp(_ => Answer.Json(200, $$"""{"v":{{value}}}"""));

        var (first, second) = (await DriveAsync(pinned, app.Origin), await DriveAsync(pinned, app.Origin));

        // Kept whole, so the judge can compare again: a go that is whole, and a failure.
        Assert.All(new[] { first, second }, go => Assert.Equal((Failed, value, (AppCut?)null, AppCompletion.Complete), (Of(go, "look/json.v").Outcome, Of(go, "look/json.v").Actual, Of(go, "look/json.v").Cut, go.Completion)));
        Assert.True(value.Length > FactObject.MaxText);
        // Seen once it is a failure to be seen again; seen twice, a finding.
        var once = Judged(pinned, first);
        Assert.True(once.State != AppFact.Passed && once.State != AppFact.Inconclusive, once.Explanation);
        var twice = Judged(pinned, first, second);
        Assert.True(twice.State == AppFact.Failed, twice.Explanation);
        Assert.Equal(["look/json.v"], twice.Findings.Select(f => f.Name));
    }

    [Theory]
    [InlineData("p", 30)]
    [InlineData("\\\"", 30)]                                   // a quote, which a record's file writes in six characters
    [InlineData("\u00e9", 30)]
    public async Task What_is_together_more_than_a_record_may_be_is_not_looked_at_from_where_it_no_longer_fits_and_the_record_reads_back(string fill, int fields)
    {
        // Thirty fields, each a text near the most a record keeps of one thing: a quarter of a million characters as it is written.
        var units = fill.StartsWith('\\') && fill.Length == 2 ? 125000 : 250000;
        var one = "\"" + string.Concat(Enumerable.Repeat(fill, units)) + "\"";
        var json = new JsonObject();
        for (var i = 0; i < fields; i++) json["f" + i.ToString("00")] = new JsonObject { ["type"] = "string" };
        var pinned = Look(json);
        var body = "{" + string.Join(",", Enumerable.Range(0, fields).Select(i => $"\"f{i:00}\":{one}")) + ",\"n\":1}";
        await using var app = new LoopbackApp(_ => Answer.Json(200, body));

        // Read back by the strict reader inside, written as the judge writes it.
        var go = await DriveAsync(pinned, app.Origin, Quick with { MaxResponseBytes = AppHttpPolicy.MostResponseBytes });

        var seen = go.Assertions.Where(a => a.Id.StartsWith("json.", StringComparison.Ordinal)).ToList();
        var kept = seen.TakeWhile(a => a.Outcome == Held).Count();
        // Some fit, and from the first that doesn't none is called anything but not looked at; the go is not whole.
        Assert.InRange(kept, 2, 16);
        Assert.All(seen.Skip(kept), a => Assert.Equal((NotObserved, "null"), (a.Outcome, a.Actual)));
        Assert.All(seen.Take(kept), a => Assert.Null(a.Cut));
        Assert.Equal((AppHttpWhy.TooLargeToKeep, AppCompletion.Incomplete), (Compared(go, "look", seen[kept].Id).Reason, go.Completion));
        Assert.True(Encoding.UTF8.GetByteCount(Evidence(go, AppJudging.Candidate(), "go-1").ToJson().ToJsonString()) <= FactObject.MaxBytes);
    }

    [Fact]
    public async Task The_most_that_is_read_of_a_reply_is_by_default_what_a_record_keeps_of_one_thing()
    {
        Assert.Equal((262144, AppEvidence.MaxValue), (AppHttpPolicy.Default.MaxResponseBytes, AppHttpPolicy.Default.MaxResponseBytes));
        // A reply of plain text as long as is read is kept whole as one value, without a cut.
        var text = new string('t', AppEvidence.MaxValue - 9);   // with the nine characters around it, the body is as long as is read to the byte
        var pinned = Look(new JsonObject { ["v"] = new JsonObject { ["type"] = "string" } });
        await using var app = new LoopbackApp(_ => Answer.Json(200, $$"""{"v":"{{text}}"} """));

        var go = await DriveAsync(pinned, app.Origin, AppHttpPolicy.Default);

        Assert.Equal((AppEvidence.MaxValue, (long?)AppEvidence.MaxValue), (Encoding.UTF8.GetByteCount($$"""{"v":"{{text}}"} """), Exchange(go, "look").Bytes));
        Assert.Equal((Held, text.Length + 2, (AppCut?)null, AppCompletion.Complete), (Of(go, "look/json.v").Outcome, Of(go, "look/json.v").Actual.Length, Of(go, "look/json.v").Cut, go.Completion));
    }

    [Fact]
    public async Task A_server_of_these_tests_can_be_put_away_at_any_moment()
    {
        // Put away while it is still beginning to listen for its next connection: nothing is thrown, however the two fall.
        for (var i = 0; i < 400; i++)
        {
            var app = new LoopbackApp(_ => Answer.Json(200, "{}"));
            if (i % 2 == 0) await Task.Yield();
            await app.DisposeAsync();
        }
    }

    [Theory]
    [MemberData(nameof(TooLarge))]
    public async Task What_was_read_whole_and_cannot_be_kept_is_not_looked_at_for_a_reason_of_its_own_and_the_go_is_incomplete(string expected, string value)
    {
        var pinned = Look(new JsonObject { ["v"] = JsonNode.Parse(expected), ["n"] = 2 });
        await using var app = new LoopbackApp(_ => Answer.Json(200, $$"""{"n":1,"v":{{value}}}"""));

        var go = await DriveAsync(pinned, app.Origin, Quick with { MaxResponseBytes = 1024 * 1024 });

        Assert.Equal((NotObserved, "null", false), (Of(go, "look/json.v").Outcome, Of(go, "look/json.v").Actual, Of(go, "look/json.v").Absent));
        Assert.Equal((AppHttpWhy.TooLargeToKeep, (string?)null), (Compared(go, "look", "json.v").Reason, Compared(go, "look", "json.v").Rule));
        // What could be kept of the same reply is compared as ever; and the go is not called whole.
        Assert.Equal((Failed, "1", AppCompletion.Incomplete), (Of(go, "look/json.n").Outcome, Of(go, "look/json.n").Actual, go.Completion));
        Assert.Contains(AppHttpWhy.TooLargeToKeep, go.Why);
        Assert.Contains("json.v", go.Why);
    }

    [Fact]
    public async Task A_number_is_kept_as_its_digits_as_far_as_a_record_keeps_digits()
    {
        var digits = "1234567890123456789012345678";
        var pinned = Look(new JsonObject { ["v"] = JsonNode.Parse(digits), ["text"] = new JsonObject { ["type"] = "string" } });
        await using var app = new LoopbackApp(_ => Answer.Json(200, $$"""{"v":{{digits}}.00,"text":"{{new string('b', 3998)}}"}"""));

        var go = await DriveAsync(pinned, app.Origin);

        Assert.Equal((Canonical.MaxDigits, FactObject.MaxText), (digits.Length, 4000));
        Assert.Equal((Held, digits, AppCompletion.Complete), (Of(go, "look/json.v").Outcome, Of(go, "look/json.v").Actual, go.Completion));
        // A text that fits a record to the character is kept whole.
        Assert.Equal((Held, 4000, (AppCut?)null), (Of(go, "look/json.text").Outcome, Of(go, "look/json.text").Actual.Length, Of(go, "look/json.text").Cut));
    }

    // ---------------------------------------------------------------- what a step keeps, and a reply that lacks it

    [Theory]
    [InlineData("""{"start":"2030-01-15T12:00:00Z"}""", "application/json", true, null, null)]                    // answered as made, and no id
    [InlineData("""{"id":null}""", "application/json", false, null, null)]                                         // the id there, as null
    [InlineData("""<p>made b-2</p>""", "text/html", false, AppHttpWhy.NotJson, AppHttpNotJson.ContentType)]         // no JSON at all
    public async Task An_answered_whole_reply_that_lacks_what_the_step_keeps_has_failed_and_the_go_is_whole(string body, string type, bool absent, string? reason, string? rule)
    {
        var pinned = Adjacent();
        await using var app = new LoopbackApp(asked => asked.Method == "POST" ? Answer.Of(201, type, body) : Answer.Json(200, """{"count":2,"bookings":[]}"""));

        var go = await DriveAsync(pinned, app.Origin);

        var kept = Of(go, "book/capture.id");
        Assert.Equal((Failed, "null", absent), (kept.Outcome, kept.Actual, kept.Absent));
        Assert.Equal((reason, rule), (Compared(go, "book", "capture.id").Reason, Compared(go, "book", "capture.id").Rule));
        Assert.Equal(Held, Of(go, "book/status").Outcome);
        // The step that needs the id has nothing to ask with: not sent, not looked at. The rest is asked as ever.
        Assert.Equal((AppHttpResult.NotSent, 0), (Exchange(go, "one").Result, app.Requests.Count(r => r.Target.StartsWith("/bookings/", StringComparison.Ordinal))));
        Assert.All(go.Assertions.Where(a => a.Step == "one"), a => Assert.Equal(NotObserved, a.Outcome));
        Assert.Equal((Held, "2"), (Of(go, "after/json.count").Outcome, Of(go, "after/json.count").Actual));
        // The go went to its end and the failure is the change's: a whole go, which can't pass and does fail.
        Assert.Equal((AppCompletion.Complete, (string?)null), (go.Completion, go.Unknown));
        Assert.Contains("book/capture.id", AppHttpGoes.Failed(go));
    }

    [Theory]
    [InlineData("1e400")]
    [InlineData("12345678901234567890123456789")]
    public async Task An_id_that_a_record_cannot_keep_is_no_id_and_the_step_that_was_to_keep_it_has_failed(string id)
    {
        var pinned = Adjacent();
        await using var app = new LoopbackApp(asked => asked.Method == "POST" ? Answer.Json(201, $$"""{"id":{{id}}}""") : Answer.Json(200, """{"count":2,"bookings":[]}"""));

        var go = await DriveAsync(pinned, app.Origin);

        // Answered, whole, and read: not "not looked at". The status is in the same delivery, which is how it is known to be answered.
        Assert.Equal((Failed, "null", false, Held), (Of(go, "book/capture.id").Outcome, Of(go, "book/capture.id").Actual, Of(go, "book/capture.id").Absent, Of(go, "book/status").Outcome));
        Assert.Equal(AppHttpWhy.TooLargeToKeep, Compared(go, "book", "capture.id").Reason);
        Assert.Equal((AppHttpResult.NotSent, AppCompletion.Complete), (Exchange(go, "one").Result, go.Completion));
    }

    [Fact]
    public async Task A_step_that_keeps_something_and_expects_no_status_is_refused_when_it_is_approved_and_a_scenario_changed_afterwards_is_not_driven()
    {
        // The first line of defence: a step that keeps a value and expects no status is not approved.
        var keeps = new JsonObject { ["id"] = "book", ["action"] = "postJson", ["path"] = "/bookings", ["body"] = new JsonObject { ["start"] = Start, ["end"] = End }, ["capture"] = new JsonObject { ["id"] = "id" } };
        var refused = Assert.ThrowsAny<Exception>(() => Pinned("booking.silent", keeps, Get("one", "/bookings/{id}", 200)));
        Assert.Contains(AppRefused.InvalidExpectation, refused.Message);
        Assert.Contains("expects no status", refused.Message);

        // The only other way to such a scenario is to change one after it was approved, and that is seen as that before anything else is looked at:
        // the driver sends nothing. (Its own check for a step with no status is behind this, and nothing reaches it: see AppHttpDriver.)
        var approved = Adjacent();
        var pinned = approved with { Spec = approved.Spec with { Steps = [.. approved.Spec.Steps.Select(s => s.Id == "book" ? s with { Expect = null } : s)] } };
        await using var app = new FakeBookings().Start();

        var go = await DriveAsync(pinned, app.Origin);

        Assert.Equal((AppCompletion.Unavailable, 0, 0), (go.Completion, app.Connections, go.Exchanges.Count));
        Assert.Contains("something was changed after it was approved", go.Why);
        Assert.All(go.Assertions, a => Assert.Equal(NotObserved, a.Outcome));
    }

    [Fact]
    public async Task A_value_that_was_kept_and_cannot_stand_in_a_path_leaves_the_go_incomplete()
    {
        var pinned = Adjacent();
        await using var app = new LoopbackApp(asked => asked.Method == "POST" ? Answer.Json(201, """{"id":"b/2"}""") : Answer.Json(200, """{"count":2,"bookings":[{"id":"b/2"}]}"""));

        var go = await DriveAsync(pinned, app.Origin);

        // Nothing the scenario declares has failed by it: the id is a text, and was kept.
        Assert.Equal((Held, "\"b/2\""), (Of(go, "book/capture.id").Outcome, Of(go, "book/capture.id").Actual));
        Assert.Equal((AppHttpResult.NotSent, AppCompletion.Incomplete), (Exchange(go, "one").Result, go.Completion));
        Assert.Contains("The step one was not sent", go.Why);
        Assert.Equal(["POST /bookings", "GET /bookings"], app.Requests.Select(r => r.Method + " " + r.Target));
        // The steps after it were asked all the same.
        Assert.Equal(Held, Of(go, "after/json.bookings").Outcome);
    }

    // ---------------------------------------------------------------- a status that was read

    [Fact]
    public async Task A_status_that_was_read_counts_whatever_becomes_of_the_body()
    {
        var pinned = Contained();
        // 408, no length said, a body begun in a piece that says it is 0x20 bytes long, five of them, and the connection ended.
        await using var app = new LoopbackApp(asked => asked.Method == "POST"
            ? Answer.Wire("HTTP/1.1 408 Request Timeout\r\nContent-Type: application/json\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n20\r\n{\"co")
            : Answer.Json(200, """{"count":1,"bookings":[]}"""));

        var go = await DriveAsync(pinned, app.Origin);

        Assert.True(Exchange(go, "book").Result == AppHttpResult.CutShort, $"{Exchange(go, "book").Result}: {Exchange(go, "book").Why}; {Exchange(go, "book").Bytes} bytes");
        Assert.Equal((Failed, "408"), (Of(go, "book/status").Outcome, Of(go, "book/status").Actual));
        Assert.Equal((NotObserved, "null", false), (Of(go, "book/json.code").Outcome, Of(go, "book/json.code").Actual, Of(go, "book/json.code").Absent));
        Assert.Equal((AppHttpResult.CutShort, 408, 1, AppHttpWhy.BodyLost), (Exchange(go, "book").Result, Exchange(go, "book").Status, Exchange(go, "book").Tries, Compared(go, "book", "json.code").Reason));
        // The go goes on, and is a whole go: every request got a status.
        Assert.Equal((Held, "1", AppCompletion.Complete, (string?)null), (Of(go, "after/json.count").Outcome, Of(go, "after/json.count").Actual, go.Completion, go.Unknown));
        Assert.Equal((1, 1), (app.Count("POST"), app.Count("GET")));
        // So the judge takes the status for what it is: a failure of the change, and no trouble with the machine.
        var result = Judged(pinned, go, go);
        Assert.True(result.State == AppFact.Failed, result.Explanation);
        Assert.Contains("book/status", result.Findings.Select(f => f.Name));
    }

    [Fact]
    public async Task A_reading_whose_body_is_lost_after_its_status_is_not_asked_again_and_cannot_pass()
    {
        var pinned = Pinned("booking.read", Get("after", "/bookings", 200, new JsonObject { ["count"] = 1 }));
        await using var app = new LoopbackApp(_ => Answer.Wire("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 50\r\nConnection: close\r\n\r\n{\"count\""));

        var go = await DriveAsync(pinned, app.Origin, Quick with { ObservationRetries = 2 });

        Assert.Equal([("after/status", Held), ("after/json.count", NotObserved)], Outcomes(go));
        Assert.Equal((AppHttpResult.CutShort, 1, 1, AppCompletion.Complete), (Exchange(go, "after").Result, Exchange(go, "after").Tries, app.Count("GET"), go.Completion));
        var result = Judged(pinned, go, go);
        Assert.True(result.State == AppFact.Inconclusive, result.Explanation);
        Assert.Empty(result.Findings);
    }

    [Fact]
    public async Task A_body_that_stops_coming_after_the_headers_is_waited_for_no_longer_than_the_step()
    {
        var pinned = Pinned("booking.read", Get("after", "/bookings", 200, new JsonObject { ["count"] = 1 }));
        var watch = new Stopwatch();

        // A step of two seconds, short against a wait without end, which this would be without the limit. Where a busy computer did not get the headers
        // in that time at the first asking, the go is made again with a longer step (InTimeAsync).
        var (app, go, seconds) = await InTimeAsync(() => new LoopbackApp(_ => Answer.Wire("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 11\r\n\r\n{\"cou", Answer.Open)), (to, s) =>
        {
            watch.Restart();
            return DriveAsync(pinned, to.Origin, Within(s) with { ObservationRetries = 2 });
        }, (_, went) => Task.FromResult(Exchange(went, "after") is { Result: AppHttpResult.CutShort, Tries: 1 }));
        watch.Stop();
        await using var putAway = app;

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60 + seconds), $"A step of {seconds} s took {watch.Elapsed}.");
        var asked = Exchange(go, "after");
        Assert.Equal((AppHttpResult.CutShort, 200, 1, 1), (asked.Result, asked.Status, asked.Tries, app.Count("GET")));
        Assert.True(asked.DurationMs >= seconds * 1000 - 100 && asked.DurationMs < 60000 + seconds * 1000, $"{asked.DurationMs} ms");
        Assert.Equal([("after/status", Held), ("after/json.count", NotObserved)], Outcomes(go));
        Assert.Equal(AppHttpWhy.BodyLost, Compared(go, "after", "json.count").Reason);
        Assert.Contains($"within {seconds} s", Compared(go, "after", "json.count").Why);
    }

    // ---------------------------------------------------------------- the driver's limits are not a missing field

    private static byte[] Gzip(string text)
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Optimal)) gzip.Write(Encoding.UTF8.GetBytes(text));
        return packed.ToArray();
    }

    [Theory]
    [InlineData("longer than is read, and says so", NotObserved, AppHttpWhy.OverLimit, AppHttpNotJson.TooLong, AppCompletion.Incomplete)]
    [InlineData("longer than is read, and does not say", NotObserved, AppHttpWhy.OverLimit, AppHttpNotJson.TooLong, AppCompletion.Incomplete)]
    [InlineData("deeper than is read", NotObserved, AppHttpWhy.OverLimit, AppHttpNotJson.TooDeep, AppCompletion.Incomplete)]
    [InlineData("packed", Failed, AppHttpWhy.NotJson, AppHttpNotJson.Encoding, AppCompletion.Complete)]
    [InlineData("a page", Failed, AppHttpWhy.NotJson, AppHttpNotJson.ContentType, AppCompletion.Complete)]
    [InlineData("no content type", Failed, AppHttpWhy.NotJson, AppHttpNotJson.ContentType, AppCompletion.Complete)]
    [InlineData("two content types", Failed, AppHttpWhy.NotJson, AppHttpNotJson.ContentType, AppCompletion.Complete)]
    [InlineData("the encoding said twice", Failed, AppHttpWhy.NotJson, AppHttpNotJson.Charset, AppCompletion.Complete)]
    [InlineData("half a document", Failed, AppHttpWhy.NotJson, AppHttpNotJson.Syntax, AppCompletion.Complete)]
    [InlineData("a name twice", Failed, AppHttpWhy.NotJson, AppHttpNotJson.DuplicateName, AppCompletion.Complete)]
    [InlineData("not UTF-8", Failed, AppHttpWhy.NotJson, AppHttpNotJson.NotUtf8, AppCompletion.Complete)]
    [InlineData("the content type twice, the same", Held, null, null, AppCompletion.Complete)]
    [InlineData("said to be as it is", Held, null, null, AppCompletion.Complete)]
    public async Task A_field_is_called_absent_only_of_a_body_that_was_read_as_json(string what, string outcome, string? reason, string? rule, string completion)
    {
        const string right = """{"count":1}""";
        var pad = $$"""{"count":1,"pad":"{{new string('p', 3000)}}"}""";
        var answer = what switch
        {
            "longer than is read, and says so" => Answer.Json(200, pad),
            "longer than is read, and does not say" => Answer.Wire(Ok(pad)),
            "deeper than is read" => Answer.Json(200, $$"""{"count":1,"deep":{{new string('[', 40) + new string(']', 40)}}}"""),
            "packed" => new Answer(200, "application/json", Gzip(right)) { Headers = [KeyValuePair.Create("Content-Encoding", "gzip")] },
            "a page" => Answer.Of(200, "text/html", right),
            "no content type" => Answer.Of(200, null, right),
            "two content types" => new Answer(200, "application/json", Encoding.UTF8.GetBytes(right)) { Headers = [KeyValuePair.Create("Content-Type", "text/html")] },
            "the encoding said twice" => Answer.Of(200, "application/json; charset=utf-8; charset=utf-16", right),
            "half a document" => Answer.Of(200, "application/json", """{"count":1"""),
            "a name twice" => Answer.Of(200, "application/json", """{"count":1,"count":1}"""),
            "not UTF-8" => new Answer(200, "application/json", [.. Encoding.UTF8.GetBytes("""{"count":1,"a":" """), 0xC3, 0x28, (byte)'"', (byte)'}']),
            "the content type twice, the same" => new Answer(200, "application/json", Encoding.UTF8.GetBytes(right)) { Headers = [KeyValuePair.Create("Content-Type", "application/json")] },
            _ => new Answer(200, "application/json", Encoding.UTF8.GetBytes(right)) { Headers = [KeyValuePair.Create("Content-Encoding", "identity")] },
        };
        // One field that is expected, and one that is expected not to be there.
        var pinned = Look(new JsonObject { ["count"] = 1, ["gone"] = new JsonObject { ["absent"] = true } });
        await using var app = new LoopbackApp(_ => answer);

        var go = await DriveAsync(pinned, app.Origin, Quick with { MaxResponseBytes = 2000 });

        var (count, gone) = (Of(go, "look/json.count"), Of(go, "look/json.gone"));
        Assert.Equal((Held, 1), (Of(go, "look/status").Outcome, app.Count("GET")));
        Assert.Equal((outcome, outcome == Held ? "1" : "null", false), (count.Outcome, count.Actual, count.Absent));
        // A field expected not to be there is found not to be there only in a body that was read.
        Assert.Equal((outcome, "null", outcome == Held), (gone.Outcome, gone.Actual, gone.Absent));
        Assert.All(new[] { "json.count", "json.gone" }, id => Assert.Equal((reason, rule), (Compared(go, "look", id).Reason, Compared(go, "look", id).Rule)));
        Assert.Equal(completion, go.Completion);
        if (outcome == Failed)
        {
            // An answered, whole reply that is no JSON where JSON is expected: a failure of the change for the judge too.
            var result = Judged(pinned, go, go);
            Assert.True(result.State == AppFact.Failed, result.Explanation);
        }
    }

    // ---------------------------------------------------------------- what is kept beside a go

    [Fact]
    public async Task A_text_that_is_masked_once_in_a_go_is_masked_everywhere_in_what_is_kept_beside_it()
    {
        const string key = "K-9f8e7d6c5b4a39281706", session = "ref-0123456789abcdef", pin = "731";
        var pinned = Pinned("booking.signin",
            Post("signin", "/session", new JsonObject { ["user"] = "ann", ["note"] = "ask for " + key + " again" }, 200,
                new JsonObject { ["notes"] = new JsonObject { ["type"] = "string" }, ["data"] = new JsonObject { ["type"] = "string" }, ["code"] = new JsonObject { ["type"] = "string" }, ["apiKey"] = new JsonObject { ["type"] = "string" }, ["pin"] = new JsonObject { ["type"] = "string" } },
                capture: new JsonObject { ["sid"] = "handle" }, headers: new JsonObject { ["x-trace"] = "t-1" }),
            Get("mine", "/sessions/{sid}", 200, new JsonObject { ["handle"] = new JsonObject { ["captured"] = "sid" }, ["echo"] = new JsonObject { ["type"] = "string" }, ["rows"] = new JsonObject { ["type"] = "array", ["count"] = 1 } }));
        await using var app = new LoopbackApp(asked => asked.Method == "POST"
            ? Answer.Json(200, $$"""{"handle":"{{session}}","notes":"the key is {{key}}, keep it","data":"Bearer {{key}}","code":"{{pin}}","apiKey":"{{key}}","pin":"{{pin}}"}""", ("X-Trace", key))
            : Answer.Json(200, $$"""{"handle":"{{session}}","echo":"seen {{session}} with {{pin}}","rows":[{"who":"{{key}}","of":"{{session}}"}]}"""));

        var go = await DriveAsync(pinned, app.Origin);

        var kept = go.ToJson().ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        // The key stands under a name that says a secret once. It is shown nowhere: not under another name, not inside another text, not in a header, not in a row, not in what the step was given.
        Assert.StartsWith("\"(not shown #", Compared(go, "signin", "json.apiKey").Observed);
        Assert.DoesNotContain(key, kept);
        var mask = Compared(go, "signin", "json.apiKey").Observed.Trim('"');
        Assert.All(new[] { ("signin", "json.notes"), ("signin", "json.data"), ("signin", "header.x-trace"), ("mine", "json.rows") }, at => Assert.Contains(mask, Compared(go, at.Item1, at.Item2).Observed));
        Assert.Contains(mask, Exchange(go, "signin").Given);
        Assert.Equal($"\"Bearer {mask}\"", Compared(go, "signin", "json.data").Observed);
        // A short one (a PIN) is masked where it is the whole of a value, under whatever name; inside another text three characters are no finding.
        Assert.Equal(Compared(go, "signin", "json.pin").Observed, Compared(go, "signin", "json.code").Observed);
        Assert.StartsWith("\"(not shown #", Compared(go, "signin", "json.code").Observed);
        // What a step kept is written as its name, where it is kept, where it is compared with, and inside other values.
        Assert.DoesNotContain(session, kept);
        Assert.Equal(("{sid}", "{sid}", "\"seen {sid} with 731\""), (Compared(go, "signin", "capture.sid").Observed, Compared(go, "mine", "json.handle").Observed, Compared(go, "mine", "json.echo").Observed));
        Assert.Equal("/sessions/{sid}", Exchange(go, "mine").Route);
        // The evidence holds what was compared as it was seen: the judge compares from it. It is the record's to protect.
        Assert.Equal(($"\"{key}\"", $"\"{session}\""), (Of(go, "signin/json.apiKey").Actual, Of(go, "signin/capture.sid").Actual));
        Assert.Equal("/sessions/" + session, app.Requests[1].Target);
    }

    [Fact]
    public async Task What_a_step_kept_is_kept_whole_for_later_steps_however_long_it_is()
    {
        var note = new string('a', 270000);   // longer than a record keeps of one thing: kept as its beginning, and compared whole all the same
        var pinned = Pinned("booking.note",
            Post("write", "/notes", new JsonObject { ["n"] = 1 }, 201, capture: new JsonObject { ["note"] = "text" }),
            Get("same", "/notes/1", 200, new JsonObject { ["text"] = new JsonObject { ["captured"] = "note" } }),
            Get("other", "/notes/2", 200, new JsonObject { ["text"] = new JsonObject { ["captured"] = "note" } }));
        // The second note is the first as far as a record keeps a text, and another after that.
        await using var app = new LoopbackApp(asked => asked.Method == "POST" ? Answer.Json(201, $$"""{"text":"{{note}}tail"}""")
            : Answer.Json(200, $$"""{"text":"{{note}}{{(asked.Target == "/notes/1" ? "tail" : "tale")}}"}"""));

        var go = await DriveAsync(pinned, app.Origin, Quick with { MaxResponseBytes = 1024 * 1024 });

        Assert.True(note.Length + 6 > AppEvidence.MaxValue);
        Assert.Equal((Held, 270004), (Of(go, "write/capture.note").Outcome, Of(go, "write/capture.note").Cut?.Characters));
        Assert.Equal((Held, Failed, AppCompletion.Complete), (Of(go, "same/json.text").Outcome, Of(go, "other/json.text").Outcome, go.Completion));
        Assert.Equal(Of(go, "same/json.text").Actual, Of(go, "other/json.text").Actual);
        Assert.NotEqual(Of(go, "same/json.text").Cut, Of(go, "other/json.text").Cut);
    }

    // ---------------------------------------------------------------- where it goes

    [Theory]
    [InlineData("/bookings")]                           // no address at all
    [InlineData("bookings/1")]
    [InlineData("http://127.0.0.2:{port}/")]            // this computer, and not where a host binds
    [InlineData("http://[::1]:{port}/")]
    [InlineData("http://[::ffff:127.0.0.1]:{port}/")]
    [InlineData("http://localhost:{port}/")]
    [InlineData("http://127.0.0.1:80/")]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://127.0.0.1:0/")]
    [InlineData("https://127.0.0.1:{port}/")]
    [InlineData("")]
    public async Task Any_address_but_the_one_a_host_binds_gives_a_delivery_that_says_unavailable_and_never_an_exception(string written)
    {
        await using var app = new FakeBookings().Start();
        var origin = written.Length == 0 ? null : new Uri(written.Replace("{port}", app.Port.ToString()), written.StartsWith("http", StringComparison.Ordinal) ? UriKind.Absolute : UriKind.Relative);
        var pinned = Contained();

        var go = await DriveAsync(pinned, origin);

        Assert.NotNull(AppHttpTransport.Problem(origin));
        Assert.Equal((AppCompletion.Unavailable, 0, 0, AppCleanup.NotRun), (go.Completion, go.Exchanges.Count, app.Connections, go.Closed));
        Assert.Equal(AppActions.Expected(pinned.Spec).Select(x => (x.Step + "/" + x.Id, NotObserved)), Outcomes(go));
        Assert.False(string.IsNullOrWhiteSpace(go.Why));
        if (origin is { IsAbsoluteUri: true }) Assert.Throws<ArgumentException>(() => new AppHttpTransport(origin, Quick));
    }

    [Fact]
    public async Task A_path_written_with_an_escape_that_needs_none_is_asked_for_as_the_character_it_is()
    {
        var pinned = Pinned("booking.read", Get("after", "/%41bc", 200, new JsonObject { ["count"] = 1 }));
        await using var app = new LoopbackApp(_ => Answer.Json(200, """{"count":1}"""));

        var go = await DriveAsync(pinned, app.Origin);

        // The same address, written the other way: said in the transport's doc, and held here so that it stays said.
        Assert.Equal(("/Abc", "/%41bc", AppCompletion.Complete), (app.Requests.Single().Target, Exchange(go, "after").Route, go.Completion));
    }

    // ---------------------------------------------------------------- asked once, timed whole, and one reply or none

    [Fact]
    public async Task What_the_application_kept_after_a_lost_booking_is_asked_for_once_and_never_again()
    {
        var pinned = Adjacent();
        // The booking is kept and its reply lost; and after that nothing is answered at all.
        var bookings = new FakeBookings { Instead = (asked, made) => made != null || asked.Method == "GET" ? Answer.Dropped : null };
        await using var app = bookings.Start();

        var go = await DriveAsync(pinned, app.Origin, Quick with { ObservationRetries = 5 });

        Assert.Equal(("book", AppCompletion.Incomplete, 1, 1), (go.Unknown, go.Completion, app.Count("POST"), app.Count("GET")));
        var looked = Exchange(go, "after", inspection: true);
        Assert.Equal((AppHttpResult.NoReply, 1), (looked.Result, looked.Tries));
        Assert.Empty(looked.Compared);
        Assert.All(go.Assertions, a => Assert.Equal(NotObserved, a.Outcome));
    }

    [Fact]
    public async Task How_long_a_step_took_is_all_of_it_with_every_time_it_was_asked()
    {
        var pinned = Pinned("booking.read", Get("after", "/bookings", 200, new JsonObject { ["count"] = 1 }));
        var asked = 0;
        await using var app = new LoopbackApp(_ => ++asked <= 2 ? Answer.Dropped : Answer.Json(200, """{"count":1}"""));

        var go = await DriveAsync(pinned, app.Origin, Quick with { ObservationRetries = 2, RetryPause = TimeSpan.FromMilliseconds(200) });

        var step = Exchange(go, "after");
        Assert.Equal((AppHttpResult.Answered, 3, 3, AppCompletion.Complete), (step.Result, step.Tries, app.Count("GET"), go.Completion));
        // Two pauses of 200 ms are in it; the last time it was asked took a few milliseconds.
        Assert.True(step.DurationMs >= 380, $"{step.DurationMs} ms for three times with two pauses of 200 ms.");
    }

    [Theory]
    [InlineData("a length that is no number", "Content-Length: -1\r\n", """{"count":1}""")]
    [InlineData("two lengths in one line", "Content-Length: 11, 11\r\n", """{"count":1}""")]
    [InlineData("two lengths that differ", "Content-Length: 11\r\nContent-Length: 5\r\n", """{"count":1}""")]
    [InlineData("a length and chunks", "Content-Length: 11\r\nTransfer-Encoding: chunked\r\n", "b\r\n{\"count\":1}\r\n0\r\n\r\n")]
    [InlineData("chunks said twice", "Transfer-Encoding: chunked, chunked\r\n", "b\r\n{\"count\":1}\r\n0\r\n\r\n")]
    [InlineData("a longer length than any body", "Content-Length: 18446744073709551616\r\n", """{"count":1}""")]
    public async Task What_says_its_own_length_in_no_way_or_in_two_is_not_taken_for_a_reply(string what, string framing, string body)
    {
        var read = Pinned("booking.read", Get("after", "/bookings", 200, new JsonObject { ["count"] = 1 }));
        var wire = Ok(body, framing);
        await using var app = new LoopbackApp(_ => Answer.Wire(wire));

        // A reading: no reply, asked again as often as the limits say, and then not looked at. Never held, though the body reads as the right one.
        var go = await DriveAsync(read, app.Origin, Quick with { ObservationRetries = 1 });

        Assert.True(Exchange(go, "after").Result == AppHttpResult.NoReply, $"{what}: {Exchange(go, "after").Result}");
        Assert.Equal((2, 2, AppCompletion.Incomplete), (Exchange(go, "after").Tries, app.Count("GET"), go.Completion));
        Assert.All(go.Assertions, a => Assert.Equal(NotObserved, a.Outcome));
        Assert.Contains("not taken for one reply", go.Why);

        // A booking: it may have been made, so its outcome is unknown, and it is not sent again.
        var book = Contained();
        await using var second = new LoopbackApp(asked => asked.Method == "POST" ? Answer.Wire(wire.Replace("200 OK", "409 Conflict").Replace("""{"count":1}""", """{"code":"o"}""")) : Answer.Json(200, """{"count":1}"""));
        var booked = await DriveAsync(book, second.Origin, Quick with { ObservationRetries = 1 });
        Assert.Equal(("book", AppHttpResult.UnknownOutcome, 1, AppCompletion.Incomplete), (booked.Unknown, Exchange(booked, "book").Result, second.Count("POST"), booked.Completion));
    }

    [Theory]
    [InlineData("HTTP/1.1 101 Switching Protocols\r\nContent-Type: application/json\r\nContent-Length: 11\r\nConnection: close\r\n\r\n{\"count\":1}")]
    [InlineData("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n\r\n{\"count\":1}")]
    public async Task A_status_that_only_comes_before_a_reply_is_no_reply(string wire)
    {
        var pinned = Pinned("booking.read", Get("after", "/bookings", 200, new JsonObject { ["count"] = 1 }));
        // Two seconds, and more only where a busy computer made no connection in them (InTimeAsync).
        var (app, go, _) = await InTimeAsync(() => new LoopbackApp(_ => Answer.Wire(wire)), (to, s) => DriveAsync(pinned, to.Origin, Within(s) with { ObservationRetries = 0 }));
        await using var putAway = app;

        Assert.Equal((AppHttpResult.NoReply, AppCompletion.Incomplete), (Exchange(go, "after").Result, go.Completion));
        Assert.All(go.Assertions, a => Assert.Equal(NotObserved, a.Outcome));
    }

    [Fact]
    public async Task A_length_said_twice_in_the_same_way_is_one_length()
    {
        var pinned = Pinned("booking.read", Get("after", "/bookings", 200, new JsonObject { ["count"] = 1 }));
        await using var app = new LoopbackApp(_ => Answer.Wire(Ok("""{"count":1}""", "Content-Length: 11\r\nContent-Length: 11\r\n")));

        var go = await DriveAsync(pinned, app.Origin);

        Assert.Equal([("after/status", Held), ("after/json.count", Held)], Outcomes(go));
    }

    // ---------------------------------------------------------------- what a scenario says of the sample, and what it can't

    private const string Start = "2030-01-15T12:00:00Z", End = "2030-01-15T13:00:00Z";

    private static string Row(string id, string start = Start, string end = End) => $$"""{"id":"{{id}}","start":"{{start}}","end":"{{end}}"}""";

    private static readonly string Seed = Row("b-1", SeedStart, SeedEnd);

    /// <summary>An application that answers a booking as made under "b-2", reads it by that id as <paramref name="one"/>, and says of its bookings what the test says.</summary>
    private static LoopbackApp Says(int count, string one, params string[] rows) => new(asked =>
        asked.Method == "POST" ? Answer.Json(201, Row("b-2"))
        : asked.Target == "/bookings" ? Answer.Json(200, $$"""{"count":{{count}},"bookings":[{{string.Join(",", rows)}}]}""")
        : Answer.Json(200, one));

    [Theory]
    [InlineData("kept twice, under two ids, and the count says 2", new[] { "length/json.bookings" })]
    [InlineData("the seed's booking deleted and the new one kept twice under two ids", new[] { "seed/json.bookings" })]
    [InlineData("kept with another end than was asked for", new[] { "one/json.end", "after/json.bookings" })]
    [InlineData("the count says 2 and the list holds the new one alone", new[] { "length/json.bookings", "seed/json.bookings" })]
    [InlineData("kept twice under its own id, and the count says 2", new[] { "after/json.bookings", "length/json.bookings", "ids/json.bookings" })]
    public async Task An_application_that_keeps_wrongly_and_counts_rightly_fails_on_what_it_keeps(string what, string[] fails)
    {
        const string late = "2031-01-01T00:00:00Z";
        LoopbackApp App() => what switch
        {
            "kept twice, under two ids, and the count says 2" => Says(2, Row("b-2"), Seed, Row("b-2"), Row("b-3")),
            "the seed's booking deleted and the new one kept twice under two ids" => Says(2, Row("b-2"), Row("b-2"), Row("b-3")),
            "kept with another end than was asked for" => Says(2, Row("b-2", Start, late), Seed, Row("b-2", Start, late)),
            "the count says 2 and the list holds the new one alone" => Says(2, Row("b-2"), Row("b-2")),
            _ => Says(2, Row("b-2"), Seed, Row("b-2"), Row("b-2")),
        };

        // As the scenario was first written, with the application's own count taken for the number of bookings: the first four of these pass.
        await using (var app = App())
        {
            var loose = await DriveAsync(Adjacent(), app.Origin);
            Assert.Equal(what.StartsWith("kept twice under its own id", StringComparison.Ordinal) ? ["after/json.bookings"] : [], AppHttpGoes.Failed(loose));
        }

        // Written with everything a scenario can say: each fails, on what is wrong with it and on nothing else.
        var pinned = AdjacentTight();
        var goes = new List<AppHttpDelivery>();
        for (var i = 0; i < 2; i++)
        {
            await using var app = App();
            goes.Add(await DriveAsync(pinned, app.Origin));
        }
        Assert.All(goes, go => Assert.Equal(fails, AppHttpGoes.Failed(go)));
        Assert.All(goes, go => Assert.Equal(AppCompletion.Complete, go.Completion));
        Assert.All(goes, go => Assert.DoesNotContain(go.Assertions, a => a.Outcome == NotObserved));
        var result = Judged(pinned, [.. goes]);
        Assert.True(result.State == AppFact.Failed, result.Explanation);
        Assert.Equal(fails, result.Findings.Select(f => f.Name));
    }

    [Fact]
    public async Task An_application_that_keeps_the_booking_once_as_asked_holds_everything_the_tight_scenario_says()
    {
        var pinned = AdjacentTight();
        var goes = new List<AppHttpDelivery>();
        for (var i = 0; i < 4; i++)
        {
            await using var app = new FakeBookings().Start();
            goes.Add(await DriveAsync(pinned, app.Origin));
            Assert.Equal(["POST /bookings", "GET /bookings/b-2", "GET /bookings", "GET /bookings", "GET /bookings", "GET /bookings"], app.Requests.Select(r => r.Method + " " + r.Target));
        }

        Assert.All(goes, go => Assert.Equal((AppCompletion.Complete, 15), (go.Completion, go.Assertions.Count(a => a.Outcome == Held))));
        Assert.All(goes, go => Assert.Equal(15, go.Assertions.Count));
        var result = Judged(pinned, [goes[0], goes[1]], [goes[2], goes[3]]);
        Assert.True(result.State == AppFact.Passed, result.Explanation);
    }
}
