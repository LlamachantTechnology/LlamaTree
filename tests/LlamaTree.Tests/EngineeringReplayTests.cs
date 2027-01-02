using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using Bench = LlamaTree.Tests.EngineeringReliabilityTests.Bench;

namespace LlamaTree.Tests;

/// <summary>
/// A run's record replayed on this computer: what it needs, what it would run, and, when asked to run, what matched
/// the record, what differed and what couldn't be compared. It lands nothing, is no run's evidence, leaves nothing
/// behind, and says how the result is taken as the separate step it is.
/// </summary>
public class EngineeringReplayTests
{
    private static string? S(JsonNode? n) => n?.GetValue<string>();
    private static string[] Missing(JsonObject report) => [.. report["prerequisites"]!.AsArray().Where(p => !p!["ok"]!.GetValue<bool>()).Select(p => S(p!["text"])!)];

    private static string Kept(TempFolder folder, JsonObject record, string name = "record.json")
    {
        File.WriteAllText(folder.File(name), record.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return folder.File(name);
    }

    [Fact]
    public async Task A_replay_says_what_it_would_run_then_runs_it_in_a_copy_and_says_what_matched_and_is_no_evidence_for_the_run()
    {
        var (b, made) = await EngineeringRecordTests.VerifiedAsync();
        await using var bench = b;
        await b.AgreeAsync("reviewed", RunStatus.Verified);
        using var files = new TempFolder();
        var record = b.Runs.RecordOf(b.Run, DateTime.UtcNow);
        var path = Kept(files, record);
        var (runBefore, evidenceBefore, headBefore) = (File.ReadAllText(b.Runs.Store.PathOf(b.RunId)), b.Run.Evidence.Count, b.Repo.Git("rev-parse", "HEAD").Trim());
        var scratch = files.File("scratch");

        // ---- Asked without --run: what it needs and each command in its parts. Nothing is run and nothing is made.
        var preview = await EngineeringReplay.ReplayAsync(path, b.Repo.Root, run: false, scratch: scratch);
        Assert.Equal((EngineeringReplay.Preview, false), (S(preview["state"]), preview["ran"]!.GetValue<bool>()));
        Assert.Empty(Missing(preview));
        Assert.False(Directory.Exists(scratch));
        var step = b.Run.Checks[0].Steps[0];
        var command = Assert.Single(preview["commands"]!.AsArray())!;
        Assert.Equal((step.Executable, EngineeringBoard.Line(step), true, step.TimeoutSeconds), (S(command["executable"]), S(command["command"]), command["canRun"]!.GetValue<bool>(), command["seconds"]!.GetValue<int>()));
        Assert.Equal(step.Arguments, command["arguments"]!.AsArray().Select(a => S(a)!));
        Assert.Equal(CheckRunner.Where(step.Executable), S(command["foundAt"]));
        Assert.Equal((made, b.Repo.Git("rev-parse", made + "^{tree}").Trim()), (S(preview["targets"]![0]!["commit"]), S(preview["targets"]![0]!["tree"])));
        var said = EngineeringReplay.Text(preview);
        Assert.Contains("(preview: nothing was run)", said);
        Assert.Contains("Add --run to run these commands", said);
        Assert.Contains("The record says the result was: " + ResultDecision.Of(b.Run).Text, said);

        // ---- Run: the same commands on the same commit, in a copy; every thing a second go can show is as the record has it.
        var report = await EngineeringReplay.ReplayAsync(path, b.Repo.Root, run: true, scratch: scratch);
        Assert.True(S(report["state"]) == EngineeringReplay.Matched, EngineeringReplay.Text(report));
        var result = Assert.Single(report["results"]!.AsArray())!;
        Assert.Empty(result["differed"]!.AsArray());
        Assert.Equal((CheckOutcome.Passed, "the result", made), (S(result["outcomeNow"]), S(result["what"]), S(result["commit"])));
        var matched = result["matched"]!.AsArray().Select(m => S(m)!).ToList();
        Assert.Contains(matched, m => m.StartsWith("The tree the commands ran on: " + b.Repo.Git("rev-parse", made + "^{tree}").Trim()));
        Assert.Contains(matched, m => m.Contains("exit code: 0, as then"));
        Assert.Contains(matched, m => m.Contains("tests: 3 ran, 3 passed, 0 failed, 0 skipped, as then"));
        Assert.Contains(matched, m => m.Contains("which tests by name and what each came to: the same list as then"));
        Assert.True(report["untouched"]!.GetValue<bool>());

        // It is no evidence for the run, and nothing of it is left: the run is byte for byte what it was, no go was
        // added, the result is called what it was called, the person's folder is where it was, and the replay's own folder is gone.
        Assert.Equal(runBefore, File.ReadAllText(b.Runs.Store.PathOf(b.RunId)));
        Assert.Equal(evidenceBefore, b.Run.Evidence.Count);
        Assert.Equal(headBefore, b.Repo.Git("rev-parse", "HEAD").Trim());
        Assert.False(Directory.Exists(scratch));
        Assert.Null(report["leftBehind"]);
        Assert.Equal(record["decision"]!.ToJsonString(), b.Runs.RecordOf(b.Run, DateTime.UtcNow)["decision"]!.ToJsonString());

        // What it says: what a second go can't show, that it is a look only, and how the result is taken, with what must be true afterwards.
        said = EngineeringReplay.Text(report);
        Assert.Contains(EngineeringReplay.Separate, said);
        Assert.Contains("The reviews aren't made again", said);
        Assert.Contains("The copies with a file broken on purpose", said);
        Assert.Contains("Taking the result is a separate step", said);
        // The command as what the record said then, in a sentence that says so: never on a line of its own, as a command to run would be.
        Assert.Contains($"When the record was written it said the result could be taken with \"{EngineeringBoard.Take(made)}\"", said);
        Assert.DoesNotContain("  " + EngineeringBoard.Take(made) + "\n", said);
        Assert.Contains(EngineeringBoard.Taken(made, b.Repo.Git("rev-parse", made + "^{tree}").Trim()), said);
        Assert.Contains("0 differed", said);

        // ---- A record that says otherwise than what happens here: said as a difference, by what differs, and never smoothed over.
        var other = record.DeepClone().AsObject();
        var go = other["goes"]!.AsArray().Last(g => S(g!["commit"]) == made && g["steps"] is JsonArray)!;
        (go["steps"]![0]!["tests"], go["steps"]![0]!["passed"], go["steps"]![0]!["namesInAnyOrder"]) = (4, 4, "sha256:" + new string('0', 64));
        var differs = await EngineeringReplay.ReplayAsync(Kept(files, other, "other.json"), b.Repo.Root, run: true, scratch: scratch);
        Assert.Equal(EngineeringReplay.Differed, S(differs["state"]));
        var differed = differs["results"]![0]!["differed"]!.AsArray().Select(d => S(d)!).ToList();
        Assert.Contains(differed, d => d.Contains("tests: 3 ran, 3 passed, 0 failed, 0 skipped now, 4 ran, 4 passed, 0 failed, 0 skipped in the record"));
        Assert.Contains(differed, d => d.Contains("a different list from the record's"));
        Assert.Contains("DIFFERED: ", EngineeringReplay.Text(differs));

        // ---- A record of the format before: its commands are read from their lines, and replayed the same.
        var earlier = record.DeepClone().AsObject();
        earlier["format"] = 3;
        foreach (var c in earlier["checks"]!.AsArray()) foreach (var s in c!["commands"]!.AsArray()) { s!.AsObject().Remove("executable"); s.AsObject().Remove("arguments"); s.AsObject().Remove("seconds"); }
        var old = await EngineeringReplay.ReplayAsync(Kept(files, earlier, "earlier.json"), b.Repo.Root, run: true, scratch: scratch);
        Assert.True(S(old["state"]) == EngineeringReplay.Matched, EngineeringReplay.Text(old));
        Assert.Equal(step.Arguments, old["commands"]![0]!["arguments"]!.AsArray().Select(a => S(a)!));

        // ---- The tests are compared whatever order a runner lists them in; a record that holds only the list as written can't say more than that it differs.
        Assert.Equal(EngineeringReplay.Unordered("h\n+ B\n- A"), EngineeringReplay.Unordered("- A\r\nh\n+ B"));
        Assert.NotEqual(EngineeringReplay.Unordered("h\n+ B\n- A"), EngineeringReplay.Unordered("h\n+ B\n+ A"));
        var written = record.DeepClone().AsObject();
        var writtenGo = written["goes"]!.AsArray().Last(g => S(g!["commit"]) == made && g["steps"] is JsonArray)!;
        writtenGo["steps"]![0]!.AsObject().Remove("namesInAnyOrder");
        writtenGo["steps"]![0]!["names"] = "sha256:" + new string('0', 64);
        var unsure = await EngineeringReplay.ReplayAsync(Kept(files, written, "written.json"), b.Repo.Root, run: true, scratch: scratch);
        Assert.Empty(unsure["results"]![0]!["differed"]!.AsArray());
        Assert.Contains(unsure["results"]![0]!["couldNot"]!.AsArray(), c => S(c)!.Contains("can't be told whether more than the order differs"));
    }

    [Fact]
    public async Task Tests_known_only_by_how_many_ran_both_then_and_now_are_not_matched_as_which_tests_ran_and_the_replay_is_partly_compared()
    {
        // A run whose one check prints how many tests passed and writes no report: neither the record nor a go now has a list of names.
        var counted = EngineeringVerificationTests.Fixture.Step("counted");
        await using var b = await Bench.StartAsync(new EngineeringStart("Change the library.",
            [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 1 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
            [EngineeringVerificationTests.Fixture.Profile(counted)]),
            [("lib.py", "x = 1\n"), .. EngineeringVerificationTests.Fixture.Script("counted",
                "findstr /c:\"@@@\" lib.py >nul && (echo Passed: 2 tests& echo test_x failed: lib.py is not code& exit /b 1)\necho Passed: 3 tests\nexit /b 0",
                "if grep -q '@@@' lib.py; then echo 'Passed: 2 tests'; echo 'test_x failed: lib.py is not code'; exit 1; fi\necho 'Passed: 3 tests'")]);
        await b.OkAsync("lead", "engineering_plan", new { requestId = "plan-1", expectedPlanRevision = 0,
            tasks = new[] { new { key = "fix", title = "Change the library", allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = new[] { "lib.py" }, acceptance = new[] { "x is 2" } } } });
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        File.WriteAllText(Path.Combine(b.Attempt("fix").Worktree!, "lib.py"), "x = 2\n");
        await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        using var files = new TempFolder();
        var record = b.Runs.RecordOf(b.Run, DateTime.UtcNow);
        var made = S(record["result"]?["commit"]) !;
        var then = record["goes"]!.AsArray().Last(g => S(g!["commit"]) == made && g["steps"] is JsonArray)!["steps"]![0]!;
        Assert.Equal((3, null, null), (then["tests"]!.GetValue<int>(), then["names"], then["namesInAnyOrder"]));

        var report = await EngineeringReplay.ReplayAsync(Kept(files, record), b.Repo.Root, run: true);
        Assert.True(report["results"]!.AsArray().Count == 1, EngineeringReplay.Text(report));
        var result = report["results"]![0]!;
        Assert.Empty(result["differed"]!.AsArray());
        // How many ran is compared, and matched; which ran is not, and is said as that: never as the same tests.
        Assert.Contains(result["matched"]!.AsArray(), m => S(m)!.Contains("tests: 3 ran, 3 passed"));
        Assert.DoesNotContain(result["matched"]!.AsArray(), m => S(m)!.Contains("which tests by name"));
        var could = S(Assert.Single(result["couldNot"]!.AsArray()))!;
        Assert.Contains("which tests by name: neither the record nor this go has a list of names", could);
        Assert.Contains("a test swapped for another isn't noticed", could);
        Assert.Equal((EngineeringReplay.Partly, 1), (S(report["state"]), report["couldNot"]!.GetValue<int>()));
        Assert.Contains("Partly compared: 1 thing couldn't be compared with the record, so this is not a full match.", EngineeringReplay.Text(report));
    }

    [Fact]
    public async Task A_replay_that_could_not_compare_something_is_partly_compared_never_a_full_match_and_ends_with_1()
    {
        var (b, made) = await EngineeringRecordTests.VerifiedAsync();
        await using var bench = b;
        using var files = new TempFolder();
        var record = b.Runs.RecordOf(b.Run, DateTime.UtcNow);
        // A record that holds the tests' names only as the list was written: whether the same tests ran can't be told, and nothing differs.
        var written = record.DeepClone().AsObject();
        var go = written["goes"]!.AsArray().Last(g => S(g!["commit"]) == made && g["steps"] is JsonArray)!;
        go["steps"]![0]!.AsObject().Remove("namesInAnyOrder");
        go["steps"]![0]!["names"] = "sha256:" + new string('0', 64);
        var path = Kept(files, written, "written.json");

        var unsure = await EngineeringReplay.ReplayAsync(path, b.Repo.Root, run: true);
        Assert.Equal((0, 1), (unsure["differed"]!.GetValue<int>(), unsure["couldNot"]!.GetValue<int>()));
        Assert.True(unsure["matched"]!.GetValue<int>() > 0);
        Assert.Equal(EngineeringReplay.Partly, S(unsure["state"]));
        var said = EngineeringReplay.Text(unsure);
        Assert.Contains("Partly compared: 1 thing couldn't be compared with the record, so this is not a full match.", said);
        // From the command line it ends as documented: 1, as for a replay that differed, never 0.
        var output = new StringWriter();
        Assert.Equal(EngineeringCli.Differs, await EngineeringCli.RunAsync([EngineeringCli.Replay, path, "--repo", b.Repo.Root, "--run"], b.Data.Path, output));
        Assert.Contains("Partly compared", output.ToString());

        // The control: the record as it was written matches in full, says so, and ends with 0.
        var whole = await EngineeringReplay.ReplayAsync(Kept(files, record), b.Repo.Root, run: true);
        Assert.Equal((EngineeringReplay.Matched, 0, 0), (S(whole["state"]), whole["differed"]!.GetValue<int>(), whole["couldNot"]!.GetValue<int>()));
        Assert.Contains("Everything compared matched the record.", EngineeringReplay.Text(whole));
        Assert.DoesNotContain("Partly compared", EngineeringReplay.Text(whole));
    }

    [Fact]
    public async Task What_the_record_said_of_taking_the_result_is_given_as_what_it_said_then_never_as_a_command_and_not_at_all_when_the_replay_differed_or_was_blocked()
    {
        var (b, made) = await EngineeringRecordTests.VerifiedAsync();
        await using var bench = b;
        using var files = new TempFolder();
        var record = b.Runs.RecordOf(b.Run, DateTime.UtcNow);
        var take = EngineeringBoard.Take(made);
        Assert.Equal(take, S(record["result"]!["take"]));

        // Matched, and before anything was run: what the record said, as history, in a sentence. No line of the report is the command.
        foreach (var run in new[] { false, true })
        {
            var report = await EngineeringReplay.ReplayAsync(Kept(files, record), b.Repo.Root, run);
            Assert.Equal(run ? EngineeringReplay.Matched : EngineeringReplay.Preview, S(report["state"]));
            Assert.Equal((take, made, null), (S(report["take"]!["recordSaid"]), S(report["take"]!["commit"]), report["take"]!["command"]));
            var said = EngineeringReplay.Text(report);
            Assert.Contains($"When the record was written it said the result could be taken with \"{take}\"", said);
            Assert.Contains("That is what the record said then, not a command to run now", said);
            Assert.DoesNotContain(said.Split('\n'), line => line.Trim() == take);
        }

        // Differed: the record doesn't describe what happens here, and nothing it said of taking the result is passed on.
        var other = record.DeepClone().AsObject();
        var go = other["goes"]!.AsArray().Last(g => S(g!["commit"]) == made && g["steps"] is JsonArray)!;
        (go["steps"]![0]!["tests"], go["steps"]![0]!["passed"]) = (4, 4);
        var differs = await EngineeringReplay.ReplayAsync(Kept(files, other, "other.json"), b.Repo.Root, run: true);
        Assert.Equal((EngineeringReplay.Differed, null), (S(differs["state"]), differs["take"]));
        Assert.DoesNotContain(take, differs.ToJsonString());
        Assert.DoesNotContain(take, EngineeringReplay.Text(differs));
        Assert.Contains("What the record said of taking the result isn't repeated here: the replay differed from the record.", EngineeringReplay.Text(differs));

        // Blocked (the record's commit isn't in the repository): the same.
        using var elsewhere = new TempRepo();
        var blocked = await EngineeringReplay.ReplayAsync(Kept(files, record), elsewhere.Root, run: true);
        Assert.Equal((EngineeringReplay.Blocked, null), (S(blocked["state"]), blocked["take"]));
        Assert.DoesNotContain(take, blocked.ToJsonString());
        Assert.DoesNotContain(take, EngineeringReplay.Text(blocked));
        Assert.Contains("What the record said of taking the result isn't repeated here: the replay couldn't be made.", EngineeringReplay.Text(blocked));
    }

    [Fact]
    public async Task How_many_report_files_a_step_is_to_write_is_kept_in_the_record_and_held_to_when_the_record_is_replayed()
    {
        // A real run whose step says it writes one report file each go, and does.
        var plain = EngineeringReliabilityTests.Checks().Steps[0];
        var step = new CheckStep { Executable = plain.Executable, Arguments = [.. plain.Arguments], TimeoutSeconds = 60, Tests = true, Report = TestReports.JUnit, ReportPath = "out/report.junit", ReportFiles = 1 };
        var start = EngineeringExamplesRunTests.Start(null) with { Checks = [EngineeringVerificationTests.Fixture.Profile(step)] };
        await using var b = await Bench.StartAsync(start, EngineeringExamplesRunTests.Project("&lt;", EngineeringExamplesRunTests.Asserts));
        await EngineeringExamplesRunTests.PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        EngineeringExamplesRunTests.Write(b.Attempt("fix"), "notes.txt", "2\n");
        var made = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        using var files = new TempFolder();
        var record = b.Runs.RecordOf(b.Run, DateTime.UtcNow);

        Assert.Equal(1, record["checks"]![0]!["commands"]![0]!["reportFiles"]?.GetValue<int>());
        var same = await EngineeringReplay.ReplayAsync(Kept(files, record), b.Repo.Root, run: true);
        Assert.True(S(same["state"]) == EngineeringReplay.Matched, EngineeringReplay.Text(same));

        // The same record saying two: the replay holds the step to two as a run would, finds one, and says the step came to something else than then.
        var two = record.DeepClone().AsObject();
        two["checks"]![0]!["commands"]![0]!["reportFiles"] = 2;
        var short1 = await EngineeringReplay.ReplayAsync(Kept(files, two, "two.json"), b.Repo.Root, run: true);
        Assert.Equal(EngineeringReplay.Differed, S(short1["state"]));
        Assert.Contains("is to write 2 report files at out/report.junit each go, and wrote 1", short1["results"]![0]!["noteNow"]!.GetValue<string>() + string.Join(" ", short1["results"]![0]!["differed"]!.AsArray().Select(d => S(d))));
        Assert.Equal(made, S(short1["results"]![0]!["commit"]));
    }

    [Fact]
    public async Task A_replay_deletes_only_the_folder_it_made_and_never_what_was_in_the_folder_it_was_given()
    {
        var (b, _) = await EngineeringRecordTests.VerifiedAsync();
        await using var bench = b;
        using var files = new TempFolder();
        var path = Kept(files, b.Runs.RecordOf(b.Run, DateTime.UtcNow));
        // A folder that was there before, with something of someone's in it.
        var given = files.File("given");
        Directory.CreateDirectory(Path.Combine(given, "theirs"));
        File.WriteAllText(Path.Combine(given, "sentinel.txt"), "keep me");
        File.WriteAllText(Path.Combine(given, "theirs", "notes.txt"), "and me");

        var report = await EngineeringReplay.ReplayAsync(path, b.Repo.Root, run: true, scratch: given);

        Assert.True(S(report["state"]) == EngineeringReplay.Matched, EngineeringReplay.Text(report));
        Assert.Null(report["leftBehind"]);
        Assert.Equal(("keep me", "and me"), (File.ReadAllText(Path.Combine(given, "sentinel.txt")), File.ReadAllText(Path.Combine(given, "theirs", "notes.txt"))));
        // What the replay made there is gone, and nothing else is: the folder holds what it held.
        Assert.Equal(["sentinel.txt", "theirs"], Directory.EnumerateFileSystemEntries(given).Select(Path.GetFileName).Order());
    }

    [Fact]
    public async Task A_replay_that_lacks_something_says_what_and_runs_nothing()
    {
        var (b, made) = await EngineeringRecordTests.VerifiedAsync();
        await using var bench = b;
        using var files = new TempFolder();
        var record = b.Runs.RecordOf(b.Run, DateTime.UtcNow);
        var scratch = files.File("scratch");
        async Task<string[]> BlockedAsync(JsonObject changed, string? repo = null)
        {
            var report = await EngineeringReplay.ReplayAsync(Kept(files, changed, Guid.NewGuid().ToString("N") + ".json"), repo ?? b.Repo.Root, run: true, scratch: scratch);
            Assert.Equal((EngineeringReplay.Blocked, false), (S(report["state"]), report["ran"]!.GetValue<bool>()));
            Assert.Empty(report["results"]!.AsArray());
            Assert.False(Directory.Exists(scratch));
            Assert.Contains("Nothing was run: what is marked MISSING above stands in the way.", EngineeringReplay.Text(report));
            return Missing(report);
        }
        JsonObject Changed(Action<JsonObject> how) { var copy = record.DeepClone().AsObject(); how(copy); return copy; }

        // The commit isn't in the repository given: said, and nothing is fetched.
        using var elsewhere = new TempRepo();
        Assert.Contains(await BlockedAsync(record, elsewhere.Root), m => m.Contains($"Commit {made} (the result) isn't in this repository") && m.Contains("Nothing is fetched for you."));
        // Not a repository at all.
        Assert.Contains(await BlockedAsync(record, files.Path), m => m.Contains("isn't a Git repository"));
        // A program that isn't installed here.
        Assert.Contains(await BlockedAsync(Changed(r => r["checks"]![0]!["commands"]![0]!["executable"] = "llamatree-no-such-tool")), m => m.Contains("\"llamatree-no-such-tool\" isn't found on the path here"));
        // The record's tree isn't the commit's: the record doesn't describe this commit.
        Assert.Contains(await BlockedAsync(Changed(r => r["result"]!["tree"] = new string('a', 40))), m => m.Contains("the record doesn't describe this commit, and nothing is run on it"));
        // A record from a later LlamaTree; a file that is no record; a run with no result.
        Assert.Contains(await BlockedAsync(Changed(r => r["format"] = EngineeringRecord.Format + 1)), m => m.Contains($"later than the format {EngineeringRecord.Format} this LlamaTree reads"));
        Assert.Contains(await BlockedAsync(new JsonObject { ["hello"] = 1 }), m => m.Contains("isn't a run's record"));
        Assert.Contains(await BlockedAsync(Changed(r => r["result"] = null)), m => m.Contains("names no result"));
        // A copy made to share, with part of a command taken out: what is left isn't what ran, so it isn't run.
        var shared = RecordRedaction.Shared(Changed(r => r["checks"]![0]!["commands"]![0]!["arguments"]!.AsArray().Add("--token=abc123")));
        Assert.Contains(await BlockedAsync(shared), m => m.Contains("part of its command was taken out when the record was made to share"));
        // A file that isn't there.
        var none = await EngineeringReplay.ReplayAsync(files.File("nothing.json"), b.Repo.Root, run: true, scratch: scratch);
        Assert.Equal(EngineeringReplay.Blocked, S(none["state"]));
        Assert.Contains("The record couldn't be read", Missing(none)[0]);
    }

    [Fact]
    public async Task From_the_command_line_a_replay_and_a_copy_to_share_are_refused_with_the_preview_off_and_do_what_they_say_with_it_on()
    {
        var (b, made) = await EngineeringRecordTests.VerifiedAsync();
        await using var bench = b;
        using var files = new TempFolder();
        using var off = new TempFolder();
        var record = b.Runs.RecordOf(b.Run, DateTime.UtcNow);
        record["goal"] = "Mend it (pushed with ghp_abc123abc123abc123abc123abc123abc123)";   // something a copy to share takes out, where no command reads it
        var path = Kept(files, record);
        async Task<(int Code, string Said)> CliAsync(string data, params string[] args)
        {
            var said = new StringWriter();
            return (await EngineeringCli.RunAsync(args, data, said), said.ToString());
        }
        Assert.True(EngineeringCli.Is([EngineeringCli.Replay, path]) && EngineeringCli.Is([EngineeringCli.Share, path]));
        Assert.False(EngineeringCli.Is([]) || EngineeringCli.Is(["--host"]) || EngineeringCli.Is(["--remote", "x@y"]));

        // ---- The preview off for the profile: each says so, runs nothing and writes nothing.
        foreach (var args in new[] { new[] { EngineeringCli.Replay, path, "--repo", b.Repo.Root, "--run" }, [EngineeringCli.Share, path] })
        {
            var (code, said) = await CliAsync(off.Path, args);
            Assert.Equal(EngineeringCli.Off, code);
            Assert.StartsWith(EngineeringCli.OffText, said);
            Assert.DoesNotContain("Replay of", said);
        }
        Assert.False(File.Exists(files.File("record.shared.json")));

        // ---- On: a replay without --run is the preview; with it, the comparison, ending with 0 when all matched.
        var data = b.Data.Path;
        var (previewCode, previewSaid) = await CliAsync(data, EngineeringCli.Replay, path, "--repo", b.Repo.Root);
        Assert.Equal(EngineeringCli.Done, previewCode);
        Assert.Contains("(preview: nothing was run)", previewSaid);
        var (ranCode, ranSaid) = await CliAsync(data, EngineeringCli.Replay, path, "--repo", b.Repo.Root, "--run");
        Assert.True(ranCode == EngineeringCli.Done, ranSaid);
        Assert.Contains("Compared with the record", ranSaid);
        Assert.Contains(EngineeringBoard.Take(made), ranSaid);
        // Something missing ends with its own number, and what was asked wrongly gets the usage.
        using var elsewhere = new TempRepo();
        Assert.Equal(EngineeringCli.Cannot, (await CliAsync(data, EngineeringCli.Replay, path, "--repo", elsewhere.Root, "--run")).Code);
        var (usageCode, usage) = await CliAsync(data, EngineeringCli.Replay, path);
        Assert.Equal(EngineeringCli.Cannot, usageCode);
        Assert.Contains("--engineering-replay <record.json> --repo <folder> [--run]", usage);

        // ---- A copy to share: written beside the record, which is left as it was; a copy isn't copied again.
        var before = File.ReadAllText(path);
        var (shareCode, shareSaid) = await CliAsync(data, EngineeringCli.Share, path);
        Assert.True(shareCode == EngineeringCli.Done, shareSaid);
        Assert.Equal(before, File.ReadAllText(path));
        var shared = JsonNode.Parse(File.ReadAllText(files.File("record.shared.json")))!;
        Assert.True(shared["shared"]!.GetValue<bool>());
        Assert.DoesNotContain("abc123", shared.ToJsonString());
        Assert.DoesNotContain("abc123", File.ReadAllText(files.File("record.shared.md")));
        Assert.Contains("Written: " + files.File("record.shared.json"), shareSaid);
        Assert.Contains("Nothing was sent anywhere", shareSaid);
        Assert.Equal(EngineeringCli.Cannot, (await CliAsync(data, EngineeringCli.Share, files.File("record.shared.json"))).Code);
    }
}
