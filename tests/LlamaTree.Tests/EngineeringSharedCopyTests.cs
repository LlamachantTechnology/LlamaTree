using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using Bench = LlamaTree.Tests.EngineeringReliabilityTests.Bench;

namespace LlamaTree.Tests;

/// <summary>
/// The copy of a record made to share (<see cref="RecordRedaction.Shared"/>), on real runs whose check is started
/// with secrets written every way one was found getting through, or taking something else with it: a value that is
/// part of the mark's own word, one that begins with a dash, one in single quotes split at its spaces, one written
/// again in other case or as a URL writes it; and a value that is also an outcome's name, or a number.
/// </summary>
public class EngineeringSharedCopyTests
{
    private static readonly MachineDetails Machine = new("deborah", OperatingSystem.IsWindows() ? @"C:\Users\deborah" : "/home/deborah", OperatingSystem.IsWindows() ? @"C:\Users\deborah\AppData\Local\Temp" : "/tmp/deborah-tmp", "DEB-LAPTOP");

    /// <summary>
    /// A real run whose one check is started with <paramref name="secrets"/> after the wrapper's own arguments (it
    /// takes no notice of them), to its review, which says <paramref name="review"/>; then the branch moves and the
    /// result is checked against it. The record as it stands then, and the command's line as the run wrote it.
    /// </summary>
    private static async Task<(JsonObject Record, string Line, string[] Plain)> RecordAsync(string goal, string review, params string[] secrets)
    {
        var plain = EngineeringReliabilityTests.Checks().Steps[0];
        var step = new CheckStep { Executable = plain.Executable, TimeoutSeconds = 60, Tests = true, Report = TestReports.JUnit, ReportPath = "out/report.junit", Arguments = [.. plain.Arguments, .. secrets] };
        var start = EngineeringExamplesRunTests.Start(null) with { Goal = goal, Checks = [EngineeringVerificationTests.Fixture.Profile(step)] };
        await using var b = await Bench.StartAsync(start, EngineeringExamplesRunTests.Project("&lt;", EngineeringExamplesRunTests.Asserts));
        await EngineeringExamplesRunTests.PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        EngineeringExamplesRunTests.Write(b.Attempt("fix"), "notes.txt", "2\n");
        await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        var a = b.Attempt(b.Kind(TaskKind.Review));
        await b.OkAsync(a.SessionId!, "engineering_submit", new { requestId = "review-1", taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, verdict = EngineeringScheduler.Clean, summary = review });
        await b.UntilAsync(() => b.Kind(TaskKind.Review).Status == WorkStatus.Accepted && b.Dispatch.Idle, "the review to be recorded");
        b.Repo.Commit(("moved.txt", "1\n"));
        await b.LandAsync();
        return (b.Runs.RecordOf(b.Run, DateTime.UtcNow), EngineeringBoard.Line(step), [plain.Executable, .. plain.Arguments]);
    }

    /// <summary>Every string of <paramref name="node"/> with where it is, but a command's own parts.</summary>
    private static IEnumerable<(string Path, string Text)> Strings(JsonNode? node, string path = "")
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (name, child) in o) if (name != "arguments") foreach (var s in Strings(child, path + "." + name)) yield return s;
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) foreach (var s in Strings(a[i], $"{path}[{i}]")) yield return s;
                break;
            case JsonValue v when v.TryGetValue<string>(out var text):
                yield return (path, text);
                break;
        }
    }

    private static string Around(string all, string what) => all.IndexOf(what, StringComparison.OrdinalIgnoreCase) is var at and >= 0 ? all[Math.Max(0, at - 100)..Math.Min(all.Length, at + what.Length + 40)] : "";

    [Fact]
    public async Task A_shared_copy_of_a_real_run_holds_none_of_its_commands_secrets_however_each_was_written_or_written_again()
    {
        var (record, line, plain) = await RecordAsync(
            "Let bookings that only touch stand side by side. It ran with -SAMPLE-VALUE and ZEBRA-CROSSING9: 0 red marks.",
            "Read all of it. The log echoed p%40ss%2Fw0rd%2B1, \"Open-Sesame7\" and 'my multi word'; 0 failed and nothing is red. It was started with --token red.",
            // Part of the mark's own word; beginning with a dash; in single quotes, split at its spaces as a check's line is; after "/"; given to a name with "=" and with ":".
            "--token", "red", "--api-key", "-sample-value", "--password", "'my", "multi", "word'", "/secret", "Zebra-Crossing9", "--signature=p@ss/w0rd+1", "auth:Open-Sesame7");
        var before = record.ToJsonString();
        // The control: the step really ran with them, and the full record says so in what the step is said to have done, in other sentences and in what people wrote.
        var said = record["goes"]![0]!["steps"]![0]!["said"]!.GetValue<string>();
        Assert.StartsWith($"`{line}`: passed (exit code 0), 3 tests seen to run.", said);
        Assert.Contains("--token red --api-key -sample-value --password 'my multi word' /secret Zebra-Crossing9 --signature=p@ss/w0rd+1 auth:Open-Sesame7", line);
        Assert.Contains(line, record["decision"]!["originWhy"]!.GetValue<string>());

        var copy = RecordRedaction.Shared(record, Machine, windows: OperatingSystem.IsWindows(), exists: _ => false);
        var (json, text) = (copy.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), EngineeringRecord.Text(copy));

        Assert.Equal(before, record.ToJsonString());   // the record it was made from is as it was
        string[] secrets = ["--token red", "sample-value", "multi", "'my", "word'", "Zebra-Crossing9", "p@ss/w0rd+1", "p%40ss%2Fw0rd%2B1", "Open-Sesame7"];
        foreach (var (where, all) in new[] { ("the shared JSON", json), ("the shared JSON as it is written", copy.ToJsonString()), ("the shared Markdown", text) })
            foreach (var secret in secrets) Assert.False(all.Contains(secret, StringComparison.OrdinalIgnoreCase), $"{where} still holds {secret}: {Around(all, secret)}");

        // The command in its parts: each option stays and its value doesn't, the three parts of the quoted one all gone.
        var m = RecordRedaction.Mark;
        string[] shown = [.. plain.Skip(1), "--token", m, "--api-key", m, "--password", m, m, m, "/secret", m, "--signature=" + m, "auth:" + m];
        Assert.Equal(shown, copy["checks"]![0]!["commands"]![0]!["arguments"]!.AsArray().Select(a => a!.GetValue<string>()));
        // Its line, and each sentence of LlamaTree's that quotes it, is written again from those parts: nothing else of the sentence is touched.
        var again = EngineeringBoard.Line(plain[0], shown);
        Assert.Equal(again, copy["checks"]![0]!["commands"]![0]!["command"]!.GetValue<string>());
        Assert.Equal(again, copy["goes"]![0]!["steps"]![0]!["command"]!.GetValue<string>());
        Assert.Equal(said.Replace(line, again), copy["goes"]![0]!["steps"]![0]!["said"]!.GetValue<string>());
        Assert.Equal(record["decision"]!["originWhy"]!.GetValue<string>().Replace(line, again), copy["decision"]!["originWhy"]!.GetValue<string>());
        Assert.Contains($"- Step: `{again}`: passed (exit code 0), 3 tests seen to run.", text);
        // And the copy lists which those were; nothing had to be left out of this one.
        var regenerated = copy["redacted"]!["regenerated"]!.AsArray().Select(p => p!.GetValue<string>()).ToList();
        foreach (var path in new[] { "checks[0].commands[0].command", "goes[0].steps[0].command", "goes[0].steps[0].said", "decision.originWhy" }) Assert.Contains(path, regenerated);
        Assert.Empty(copy["redacted"]!["leftOut"]!.AsArray());

        // What people wrote keeps its words. A value is replaced where it is written again, in other case, as a URL
        // writes it and in quotes; a short one only right after its option, so "red" and "0" in a sentence stay.
        Assert.Equal($"Let bookings that only touch stand side by side. It ran with {m} and {m}: 0 red marks.", copy["goal"]!.GetValue<string>());
        Assert.Contains(copy["attempts"]!.AsArray(), a => a!["summary"]?.GetValue<string>() == $"Read all of it. The log echoed {m}, \"{m}\" and {m}; 0 failed and nothing is red. It was started with --token {m}.");
        // The mark holds "red", and stands; nothing was looked for inside it.
        Assert.DoesNotContain("<" + m, json.Replace(m, "").Replace("<temp>", "").Replace("<user>", "").Replace("<host>", ""));
        Assert.DoesNotContain("<<", json);
    }

    [Fact]
    public async Task A_secret_that_is_an_outcomes_name_or_a_number_leaves_every_outcome_and_number_of_the_shared_copy_as_it_was()
    {
        var (record, line, plain) = await RecordAsync("Let bookings that only touch stand side by side, with 0 left over.", "Read all of it: 0 findings.", "--token", "passed", "--token", "0");

        var copy = RecordRedaction.Shared(record, Machine);
        var (json, text) = (copy.ToJsonString(), EngineeringRecord.Text(copy));

        foreach (var all in new[] { json, text }) foreach (var secret in new[] { "--token passed", "--token 0" }) Assert.False(all.Contains(secret), $"The copy still holds {secret}: {Around(all, secret)}");
        string[] shown = [.. plain.Skip(1), "--token", RecordRedaction.Mark, "--token", RecordRedaction.Mark];
        Assert.Equal(shown, copy["checks"]![0]!["commands"]![0]!["arguments"]!.AsArray().Select(a => a!.GetValue<string>()));

        // Everything with a fixed set of values is as it was: each outcome, state and label, wherever "passed" is one, and every number.
        var (was, now) = (Strings(record).ToDictionary(s => s.Path, s => s.Text), Strings(copy).ToDictionary(s => s.Path, s => s.Text));
        var outcomes = was.Where(s => s.Value is "passed" or "0" or "clean" or "checksPassed").ToList();
        Assert.True(outcomes.Count(s => s.Value == "passed") >= 5, string.Join(", ", outcomes.Select(s => s.Key)));
        foreach (var (path, value) in outcomes) Assert.Equal((path, value), (path, now[path]));
        Assert.Equal(("passed", "passed", "passed", "passed"), (copy["decision"]!["checks"]!.GetValue<string>(), copy["goes"]![0]!["outcome"]!.GetValue<string>(), copy["goes"]![0]!["steps"]![0]!["outcome"]!.GetValue<string>(), copy["landings"]![0]!["outcome"]!.GetValue<string>()));
        Assert.Equal(record["decision"]!["text"]!.GetValue<string>(), copy["decision"]!["text"]!.GetValue<string>());
        Assert.Equal(record["decision"]!["checksText"]!.GetValue<string>(), copy["decision"]!["checksText"]!.GetValue<string>());
        Assert.Equal((0, 3, 0), (copy["goes"]![0]!["steps"]![0]!["exitCode"]!.GetValue<int>(), copy["goes"]![0]!["steps"]![0]!["passed"]!.GetValue<int>(), copy["goes"]![0]!["steps"]![0]!["failed"]!.GetValue<int>()));
        Assert.Equal(record["numbers"]!.ToJsonString(), copy["numbers"]!.ToJsonString());
        Assert.Contains("**passed**", text);
        // A zero in what a person wrote is a zero still.
        Assert.Equal((record["goal"]!.GetValue<string>(), "Read all of it: 0 findings."), (copy["goal"]!.GetValue<string>(), copy["attempts"]!.AsArray().Select(a => a!["summary"]?.GetValue<string>()).Single(s => s?.StartsWith("Read") == true)));

        // A sentence of LlamaTree's that says "passed" beside the command is not mended word by word (it would then
        // say something else than what was seen): it is left out whole, says so, and is listed; what it said is in the
        // step's own outcome, exit code and numbers above.
        var said = copy["goes"]![0]!["steps"]![0]!["said"]!.GetValue<string>();
        Assert.Equal(RecordRedaction.LeftOutValue, said);
        Assert.Contains("goes[0].steps[0].said", copy["redacted"]!["leftOut"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.Contains("- Step: " + RecordRedaction.LeftOutValue, text);
        Assert.DoesNotContain(RecordRedaction.Mark + " (exit code", json);
        Assert.Contains(line, record["goes"]![0]!["steps"]![0]!["said"]!.GetValue<string>());   // the control: it was there
    }

    [Fact]
    public void An_option_that_names_a_secret_is_known_with_a_slash_where_that_cant_be_a_path_and_its_value_goes_whatever_it_begins_with()
    {
        var m = RecordRedaction.Mark;
        // Off Windows a slash begins a path: "/password" is an option unless something of that name is there.
        Assert.Equal(["tool", "/password", m, "/tmp/secrets", "kept"], RecordRedaction.Arguments(["tool", "/password", "hunter2", "/tmp/secrets", "kept"], windows: false, exists: _ => false));
        Assert.Equal(["cat", "/password", "kept"], RecordRedaction.Arguments(["cat", "/password", "kept"], windows: false, exists: path => path == "/password"));
        // On Windows it always is one, whatever is on the disk.
        Assert.Equal(["tool", "/password", m], RecordRedaction.Arguments(["tool", "/password", "hunter2"], windows: true, exists: _ => true));
        // The value after such an option is replaced whatever it begins with: a dash, a slash, a quote.
        Assert.Equal(["--api-key", m, "--token", m, "-pwd", m, "next"], RecordRedaction.Arguments(["--api-key", "-sample-value", "--token", "/x/y", "-pwd", "\"quoted\"", "next"], windows: true));
        // An option that names a secret where a value was expected is replaced as one, and what follows it too.
        Assert.Equal(["--use-auth", m, m, "next"], RecordRedaction.Arguments(["--use-auth", "--password", "hunter2", "next"], windows: true));
        // A quote that is never closed takes only its own argument with it.
        Assert.Equal(["--password", m, "and", "the", "rest"], RecordRedaction.Arguments(["--password", "'open", "and", "the", "rest"], windows: true));
        // Given to a name in the same argument, with "=" or ":", and in a URL's query.
        Assert.Equal(["--token=" + m, "Password:" + m, "/p:ApiKey=" + m, "https://example.invalid/feed?page=2&access_token=" + m + "&x=1"],
            RecordRedaction.Arguments(["--token=abc", "Password:abc", "/p:ApiKey=abc", "https://example.invalid/feed?page=2&access_token=abc&x=1"], windows: true));
        // And nothing that isn't one is taken for one.
        Assert.Equal(["test", "--no-build", "--filter", "Category=Fast", "-c", "Release", "tests/Auth.Tests", "/d", "/c"], RecordRedaction.Arguments(["test", "--no-build", "--filter", "Category=Fast", "-c", "Release", "tests/Auth.Tests", "/d", "/c"], windows: false, exists: _ => false));
    }

    /// <summary>
    /// A check's line is split at spaces with only double quotes keeping a part together, so <c>--token='first second'</c>
    /// is two arguments: the value given to the name runs to where its quote closes, and all of it goes. And a value
    /// taken out after its option that stands again as another argument is gone from the command's line and from the
    /// sentence that quotes it, as it is from the arguments.
    /// </summary>
    [Fact]
    public void A_quoted_value_given_to_a_name_goes_to_where_its_quote_closes_and_a_value_written_again_as_another_argument_is_gone_from_the_line_and_what_quotes_it()
    {
        var m = RecordRedaction.Mark;
        Assert.Equal(["--token='first", "second'"], EngineeringBoard.Step("tool --token='first second'", 60).Arguments);
        Assert.Equal(["--token=" + m, m, "next"], RecordRedaction.Arguments(["--token='first", "second'", "next"], windows: true));
        Assert.Equal(["Password:" + m, m, m, "next"], RecordRedaction.Arguments(["Password:'a", "b", "c'", "next"], windows: true));
        // A quote closed in its own argument takes nothing with it, and one never closed only its own argument.
        Assert.Equal(["--token=" + m, "kept"], RecordRedaction.Arguments(["--token='whole'", "kept"], windows: true));
        Assert.Equal(["--token=" + m, "and", "the", "rest"], RecordRedaction.Arguments(["--token='open", "and", "the", "rest"], windows: true));

        static JsonObject Command(params string[] arguments) => new() { ["command"] = EngineeringBoard.Line("tool", arguments), ["executable"] = "tool", ["arguments"] = new JsonArray([.. arguments.Select(a => (JsonNode)a)]) };
        JsonObject Record(params string[] arguments)
        {
            var step = Command(arguments);
            (step["outcome"], step["said"]) = ("passed", $"`{EngineeringBoard.Line("tool", arguments)}`: passed (exit code 0).");
            return new JsonObject
            {
                ["format"] = 4, ["goal"] = "Do it.",
                ["checks"] = new JsonArray(new JsonObject { ["commands"] = new JsonArray(Command(arguments)) }),
                ["goes"] = new JsonArray(new JsonObject { ["outcome"] = "passed", ["steps"] = new JsonArray(step) }),
            };
        }

        var quoted = RecordRedaction.Shared(Record("--token='first", "second'", "run"), Machine, windows: true);
        Assert.DoesNotContain("second", quoted.ToJsonString());
        Assert.DoesNotContain("first", quoted.ToJsonString());
        Assert.Equal($"tool --token={m} {m} run", quoted["checks"]![0]!["commands"]![0]!["command"]!.GetValue<string>());
        Assert.Equal($"`tool --token={m} {m} run`: passed (exit code 0).", quoted["goes"]![0]!["steps"]![0]!["said"]!.GetValue<string>());

        var record = Record("--token", "abcDEF123", "--label", "abcDEF123", "--tag=x-abcDEF123");
        var again = RecordRedaction.Shared(record, Machine, windows: true);
        Assert.Contains("--label abcDEF123", record.ToJsonString());   // the control: it was there
        Assert.DoesNotContain("abcDEF123", again.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["--token", m, "--label", m, "--tag=x-" + m], again["checks"]![0]!["commands"]![0]!["arguments"]!.AsArray().Select(a => a!.GetValue<string>()));
        Assert.Equal($"tool --token {m} --label {m} --tag=x-{m}", again["checks"]![0]!["commands"]![0]!["command"]!.GetValue<string>());
        Assert.Equal($"tool --token {m} --label {m} --tag=x-{m}", again["goes"]![0]!["steps"]![0]!["command"]!.GetValue<string>());
        Assert.Equal($"`tool --token {m} --label {m} --tag=x-{m}`: passed (exit code 0).", again["goes"]![0]!["steps"]![0]!["said"]!.GetValue<string>());
        Assert.Equal(("passed", "passed"), (again["goes"]![0]!["outcome"]!.GetValue<string>(), again["goes"]![0]!["steps"]![0]!["outcome"]!.GetValue<string>()));
        foreach (var path in new[] { "checks[0].commands[0].command", "goes[0].steps[0].command", "goes[0].steps[0].said" }) Assert.Contains(path, again["redacted"]!["regenerated"]!.AsArray().Select(p => p!.GetValue<string>()));
    }

    /// <summary>
    /// The account is called "passed" and the computer "verified". What has a fixed set of values is never searched
    /// for them: every outcome, state and label is as it was. Where LlamaTree or a person wrote a sentence, and in a
    /// folder's path, the two are still taken out.
    /// </summary>
    [Fact]
    public void An_account_or_a_computer_named_as_an_outcome_is_leaves_every_outcome_state_and_label_of_the_shared_copy_as_it_was()
    {
        var home = OperatingSystem.IsWindows() ? @"C:\Users\passed" : "/home/passed";
        var named = new MachineDetails("passed", home, OperatingSystem.IsWindows() ? @"C:\Users\passed\AppData\Local\Temp" : "/tmp/passed-tmp", "verified");
        var record = new JsonObject
        {
            ["format"] = 4, ["goal"] = "Do it.", ["status"] = "verified", ["label"] = "verified", ["wasCalled"] = "verified",
            ["decision"] = new JsonObject { ["text"] = "Checks passed, not verified", ["checks"] = "passed", ["checksText"] = "passed: 3 tests seen to run", ["reviews"] = "clean", ["label"] = "verified" },
            ["goes"] = new JsonArray(new JsonObject
            {
                ["outcome"] = "passed", ["note"] = $"Ran in {home}{Path.DirectorySeparatorChar}repo as passed on verified.",
                ["steps"] = new JsonArray(new JsonObject { ["outcome"] = "passed", ["state"] = "passed", ["grade"] = "verified", ["identity"] = home + Path.DirectorySeparatorChar + "repo" }),
            }),
        };
        var copy = RecordRedaction.Shared(record, named, windows: OperatingSystem.IsWindows());
        Assert.Equal(("verified", "verified", "verified"), (copy["status"]!.GetValue<string>(), copy["label"]!.GetValue<string>(), copy["wasCalled"]!.GetValue<string>()));
        Assert.Equal(record["decision"]!.ToJsonString(), copy["decision"]!.ToJsonString());
        var (go, step) = (copy["goes"]![0]!, copy["goes"]![0]!["steps"]![0]!);
        Assert.Equal(("passed", "passed", "passed", "verified"), (go["outcome"]!.GetValue<string>(), step["outcome"]!.GetValue<string>(), step["state"]!.GetValue<string>(), step["grade"]!.GetValue<string>()));
        // A sentence, and a folder wherever it stands, still lose them.
        Assert.Equal($"Ran in ~{Path.DirectorySeparatorChar}repo as <user> on <host>.", go["note"]!.GetValue<string>());
        Assert.Equal($"~{Path.DirectorySeparatorChar}repo", step["identity"]!.GetValue<string>());
    }

    [Fact]
    public void A_text_that_quotes_a_command_and_cant_be_written_again_from_its_parts_is_left_out_whole_and_listed()
    {
        var record = new JsonObject
        {
            ["format"] = 4, ["goal"] = "Do it.",
            ["checks"] = new JsonArray(new JsonObject { ["commands"] = new JsonArray(new JsonObject { ["command"] = "tool --token red9 run", ["executable"] = "tool", ["arguments"] = new JsonArray("--token", "red9", "run") }) }),
            ["goes"] = new JsonArray(new JsonObject
            {
                ["outcome"] = "passed",
                // The command cut short where the sentence was, another the record doesn't hold in its parts, and a sentence with no command in it.
                ["why"] = new JsonArray("It stopped: `tool --token re…", "Compared with `other --token red9`.", "3 tests ran."),
                ["note"] = "The checks printed LONG-SECRET-1 and stopped.",
                ["steps"] = new JsonArray(new JsonObject { ["command"] = "old --password hunter2 run", ["outcome"] = "passed", ["said"] = "`tool --token red9 run`: passed (exit code 0)." }),
            }),
            ["reviews"] = new JsonArray(new JsonObject { ["launch"] = new JsonObject { ["command"] = "claude", ["asked"] = "--disallowedTools Edit,Write", ["startedAs"] = "claude --api-key abc --disallowedTools Edit,Write" } }),
            ["acceptance"] = new JsonObject { ["command"] = "eval --secret LONG-SECRET-1", ["executable"] = "eval", ["arguments"] = new JsonArray("--secret", "LONG-SECRET-1") },
        };
        var copy = RecordRedaction.Shared(record, Machine, windows: true);
        var go = copy["goes"]![0]!;
        Assert.Equal([RecordRedaction.LeftOutCommand, RecordRedaction.LeftOutCommand, "3 tests ran."], go["why"]!.AsArray().Select(w => w!.GetValue<string>()));
        Assert.Equal(RecordRedaction.LeftOutValue, go["note"]!.GetValue<string>());
        // A line with no parts to write it again from: left out when it names a secret, kept as it is when it names none.
        Assert.Equal(RecordRedaction.LeftOutCommand, go["steps"]![0]!["command"]!.GetValue<string>());
        Assert.Equal(("claude", "--disallowedTools Edit,Write", RecordRedaction.LeftOutCommand), (copy["reviews"]![0]!["launch"]!["command"]!.GetValue<string>(), copy["reviews"]![0]!["launch"]!["asked"]!.GetValue<string>(), copy["reviews"]![0]!["launch"]!["startedAs"]!.GetValue<string>()));
        Assert.Equal("`tool --token <redacted> run`: passed (exit code 0).", go["steps"]![0]!["said"]!.GetValue<string>());
        Assert.Equal(("eval --secret <redacted>", "passed"), (copy["acceptance"]!["command"]!.GetValue<string>(), go["outcome"]!.GetValue<string>()));
        Assert.Equal(["goes[0].why[0]", "goes[0].why[1]", "goes[0].note", "goes[0].steps[0].command", "reviews[0].launch.startedAs"], copy["redacted"]!["leftOut"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.Equal(["checks[0].commands[0].command", "goes[0].steps[0].said", "acceptance.command"], copy["redacted"]!["regenerated"]!.AsArray().Select(p => p!.GetValue<string>()));
        var all = copy.ToJsonString() + EngineeringRecord.Text(new JsonObject { ["shared"] = true, ["redacted"] = copy["redacted"]!.DeepClone(), ["accepted"] = new JsonArray(), ["checks"] = new JsonArray(), ["goes"] = new JsonArray(), ["beforeTheWork"] = new JsonArray(), ["reviews"] = new JsonArray(), ["landings"] = new JsonArray() });
        foreach (var secret in new[] { "red9", "hunter2", "LONG-SECRET-1", "--api-key abc" }) Assert.DoesNotContain(secret, all);
        Assert.Contains("(3 texts)", copy["redacted"]!["text"]!.GetValue<string>());
        Assert.Contains("(5 texts)", copy["redacted"]!["text"]!.GetValue<string>());
    }
}
