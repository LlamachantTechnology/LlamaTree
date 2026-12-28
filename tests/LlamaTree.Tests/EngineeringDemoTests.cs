using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// The demonstration: a run with scripted sessions and real Git in a repository made for it. A weakened assertion
/// passes the project's own test and isn't verified; the correct repair is; a moved branch needs what would land
/// read again. It says it is a demonstration wherever it is shown, the window's page, the lead's tool, the record and
/// a replay of the record agree about it, and it leaves nothing behind.
/// </summary>
public class EngineeringDemoTests
{
    private static string? S(JsonNode? n) => n?.GetValue<string>();

    [Fact]
    public async Task The_demonstration_shows_the_issue_a_weakened_assertion_refused_the_repair_verified_and_a_moved_branch_reviewed_again_and_every_reading_of_it_agrees()
    {
        using var home = new TempFolder();
        var root = home.File("demo");
        var said = new List<string>();
        var examplesBefore = Directory.EnumerateDirectories(Path.GetTempPath(), "llamatree-demo-*").Count();
        var told = await EngineeringDemo.RunAsync(keep: true, say: said.Add, root: root);
        Assert.True(told.Problem == null, told.Problem);
        Assert.Empty(told.Disagreements);
        Assert.True(told.Ok);

        // ---- The story, by what LlamaTree itself called the result at each step.
        Assert.Equal(["The issue", "A weakened assertion", "Sent back", "The correct repair", "Reviewed", "The branch moved", "The combined result, reviewed"], told.Steps.Select(s => s.Title));
        Assert.Equal(told.Steps.Count, said.Count);
        var (issue, weakened, sentBack, repair, reviewed, moved, combined) = (told.Steps[0], told.Steps[1], told.Steps[2], told.Steps[3], told.Steps[4], told.Steps[5], told.Steps[6]);
        // The issue: the examples don't hold on the starting commit, and its own test fails there.
        Assert.Contains(issue.Said, s => s.Contains("failed-expectation") && s.Contains("doesn't hold there"));
        Assert.Contains(issue.Said, s => s == "The project's test on the starting commit: failed.");
        // The weakened assertion: the project's own command ends well with every test passing, and it is not verified.
        Assert.Contains(weakened.Said, s => s.Contains("ended with exit code 0: 2 passed, 0 failed"));
        Assert.Contains(weakened.Said, s => s.StartsWith("The checks came to: failed.") && s.Contains("the examples you gave for this run don't hold"));
        Assert.NotEqual(ResultLabel.Verified, weakened.Label);
        Assert.NotEqual(ResultLabel.Verified, sentBack.Label);
        Assert.Contains(sentBack.Said, s => s.Contains("sent back to be mended"));
        // The repair: passed and held to the examples, and not verified until someone has read it.
        Assert.Contains(repair.Said, s => s.StartsWith("The checks came to: passed."));
        Assert.Contains(repair.Said, s => s.Contains("breaking booking.py in a copy"));
        Assert.NotEqual(ResultLabel.Verified, repair.Label);
        Assert.Equal(ResultLabel.Verified, reviewed.Label);
        // The branch moved: what would land is another commit, checked and read by nobody until the review that is offered is made.
        Assert.Contains(moved.Said, s => s.Contains("nobody has reviewed them together"));
        Assert.Contains(moved.Said, s => s.StartsWith("In the way: ") && s.EndsWith("You can: Review current branch result."));
        Assert.DoesNotContain(combined.Said, s => s.StartsWith("In the way: "));
        Assert.Contains(combined.Said, s => s == "What would land is called: verified.");

        // ---- Read four ways, and each says the same: a demonstration, what the result is called, which commit, what there is to take.
        var (page, lead, record, replay) = (told.Page!, told.Lead!, told.Record!, told.Replay!);
        Assert.Equal([EngineeringDemo.Notice, EngineeringDemo.Notice, EngineeringDemo.Notice, EngineeringDemo.Notice], new[] { S(page["demo"]), S(lead["demo"]), S(record["demo"]), S(replay["demo"]) });
        Assert.Equal([ResultLabel.Verified, ResultLabel.Verified, ResultLabel.Verified, ResultLabel.Verified],
            new[] { S(page["decision"]!["label"]), S(lead["decision"]!["label"]), S(record["decision"]!["label"]), S(replay["recordSays"]!["label"]) });
        var result = S(record["result"]!["commit"])!;
        Assert.Equal([result, result, result], new[] { S(page["decision"]!["commit"]), S(lead["decision"]!["commit"]), S(replay["targets"]![0]!["commit"]) });
        var take = S(record["result"]!["take"])!;
        Assert.StartsWith("git merge --ff-only ", take);
        Assert.Equal([take, take], new[] { S(page["take"]!["command"]), S(replay["take"]!["command"]) });
        Assert.NotEqual(EngineeringBoard.Take(result), take);   // what would land on the moved branch, not the result alone
        Assert.Contains("> **A demonstration.** " + EngineeringDemo.Notice, EngineeringRecord.Text(record));
        Assert.Contains(EngineeringDemo.Notice, EngineeringReplay.Text(replay));
        // The replay ran the record's command on both commits and everything it can show matched; it made nothing verified.
        Assert.Equal((EngineeringReplay.Matched, 0), (S(replay["state"]), replay["differed"]!.GetValue<int>()));
        Assert.Equal(2, replay["results"]!.AsArray().Count);
        // What a developer is to be able to see: the original failure, which code ran, what changed, who reviewed the exact result, what was accepted, the branch, and what it cost.
        Assert.Contains("failed-expectation", record["acceptance"]!.ToJsonString());
        Assert.NotEmpty(record["checks"]![0]!["commands"]![0]!["arguments"]!.AsArray());
        Assert.NotEmpty(record["cases"]!.AsArray());
        Assert.Contains(record["decision"]!["review"]!.AsArray(), r => S(r!["reviewed"]) == result && S(r["state"]) == ReviewFact.Clean);
        Assert.Empty(record["accepted"]!.AsArray());
        Assert.NotNull(record["target"]);
        Assert.NotNull(record["numbers"]!["sessions"]);
        // And a wrong word in any one of them is found: the comparison isn't a formality.
        var other = told with { Lead = lead.DeepClone().AsObject(), Disagreements = [] };
        other.Lead!["decision"]!["label"] = ResultLabel.ChecksPassed;
        Assert.Contains(EngineeringDemo.Disagreements(other), d => d.StartsWith("What the result is called: "));
        Assert.Contains(EngineeringDemo.Disagreements(told with { Replay = new JsonObject { ["state"] = EngineeringReplay.Differed, ["results"] = new JsonArray() } }), d => d.Contains("The replay of the record came to \"differed\""));

        // ---- It is the demonstration's own: everything is under its folder, with a data folder of its own, and the temporary folder got nothing else from it.
        Assert.True(told.Kept && !told.Removed && told.Folder == root);
        Assert.Equal(["data", "repo"], Directory.EnumerateDirectories(root).Select(Path.GetFileName).Where(n => !n!.StartsWith("repo-eng-")).Order());
        Assert.True(File.Exists(Path.Combine(root, "data", EngineeringFeature.FileName)));
        Assert.Equal(examplesBefore, Directory.EnumerateDirectories(Path.GetTempPath(), "llamatree-demo-*").Count());
        var closing = EngineeringDemo.Closing(told);
        Assert.Contains("agree on what the result is called (Verified)", closing);
        Assert.Contains("Kept, as asked: " + root, closing);
        Assert.EndsWith(EngineeringDemo.Notice + "\n", closing);
    }

    [Fact]
    public async Task From_the_command_line_the_demonstration_is_refused_with_the_preview_off_and_with_it_on_says_what_it_is_and_deletes_its_folder()
    {
        using var data = new TempFolder();
        async Task<(int Code, string Said)> CliAsync(params string[] args)
        {
            var said = new StringWriter();
            return (await EngineeringCli.RunAsync(args, data.Path, said), said.ToString());
        }
        Assert.True(EngineeringCli.Is([EngineeringCli.Demo]));

        // Off: said, and nothing is made.
        var before = Directory.EnumerateDirectories(Path.GetTempPath(), "llamatree-demo-*").ToHashSet();
        var (offCode, off) = await CliAsync(EngineeringCli.Demo);
        Assert.Equal(EngineeringCli.Off, offCode);
        Assert.StartsWith(EngineeringCli.OffText, off);
        Assert.DoesNotContain("demonstration", off);
        Assert.Equal(before, Directory.EnumerateDirectories(Path.GetTempPath(), "llamatree-demo-*").ToHashSet());

        // On: it opens and closes by saying what it is, tells the story, and its folder is gone afterwards. The profile it was asked from holds nothing of it.
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        var (code, said) = await CliAsync(EngineeringCli.Demo);
        Assert.True(code == EngineeringCli.Done, said);
        Assert.StartsWith("LlamaTree: a demonstration of an engineering run\n" + EngineeringDemo.Notice, said);
        Assert.EndsWith(EngineeringDemo.Notice + "\n", said);
        foreach (var title in new[] { "1. The issue", "2. A weakened assertion", "4. The correct repair", "6. The branch moved", "7. The combined result, reviewed", "The same run, read four ways" }) Assert.Contains(title, said);
        Assert.Contains("The demonstration's folder was deleted: ", said);
        Assert.DoesNotContain("DISAGREE", said);
        Assert.Equal(before, Directory.EnumerateDirectories(Path.GetTempPath(), "llamatree-demo-*").ToHashSet());
        Assert.Equal([EngineeringFeature.FileName], Directory.EnumerateFileSystemEntries(data.Path).Select(Path.GetFileName));
        Assert.Empty(new EngineeringRuns(data.Path).Store.Load().Runs);
        // Asked for wrongly: the usage, and nothing is played.
        Assert.Equal(EngineeringCli.Cannot, (await CliAsync(EngineeringCli.Demo, "--forever")).Code);
    }

    [Fact]
    public void Only_the_demonstration_can_start_a_run_marked_as_one()
    {
        // The window's message for starting a run has no word for it: whatever it sends, a run started from the window is never a demonstration.
        var message = System.Text.Json.JsonDocument.Parse("""{ "goal": "g", "writer": "claude", "checks": "x", "demo": true, "Demo": "yes" }""").RootElement;
        Assert.False(EngineeringBoard.Start(message, ["claude", "codex"]).Demo);
        Assert.False(new EngineeringStart("x", [], []).Demo);
    }
}
