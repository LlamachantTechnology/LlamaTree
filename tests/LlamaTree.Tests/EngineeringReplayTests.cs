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
        Assert.Contains("  " + EngineeringBoard.Take(made) + "\n", said);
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
