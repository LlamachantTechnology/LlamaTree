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

    /// <param name="dotnet">
    /// False: the project whose test is a script, which needs only Git and a shell. Its repair is checked, reviewed
    /// clean and not called verified, with LlamaTree's reason and what verified would need. True: the same story of a
    /// real .NET project, built, restored and tested for real by "dotnet test" (as the positive control of
    /// <see cref="EngineeringCombinedReviewTests"/> is), whose test process is seen to load the candidate's build: verified.
    /// </param>
    [Theory, InlineData(false), InlineData(true)]
    public async Task The_demonstration_shows_the_issue_a_weakened_assertion_refused_the_repair_called_verified_only_where_its_tests_were_seen_to_load_it_and_a_moved_branch_reviewed_again_and_every_reading_of_it_agrees(bool dotnet)
    {
        var label = dotnet ? ResultLabel.Verified : ResultLabel.ChecksPassed;
        using var home = new TempFolder();
        var root = home.File("demo");
        var said = new List<string>();
        var told = await EngineeringDemo.RunAsync(keep: true, say: said.Add, root: root, dotnet: dotnet);
        Assert.True(told.Problem == null, told.Problem);
        Assert.Empty(told.Disagreements);
        Assert.True(told.Ok);

        // ---- The story, by what LlamaTree itself called the result at each step.
        Assert.Equal(["The issue", "A weakened assertion", "Sent back", "The correct repair", "Reviewed", "The branch moved", "The combined result, reviewed"], told.Steps.Select(s => s.Title));
        Assert.Equal(told.Steps.Count, said.Count);
        var (issue, weakened, sentBack, repair, reviewed, moved, combined) = (told.Steps[0], told.Steps[1], told.Steps[2], told.Steps[3], told.Steps[4], told.Steps[5], told.Steps[6]);
        // The issue: the examples don't hold on the starting commit, and its own test fails there.
        Assert.Contains(issue.Said, s => s.Contains("failed-expectation") && s.Contains("doesn't hold there"));
        // (The .NET project's own tests don't have the case that is wrong, and pass there: only the examples show the issue.)
        Assert.Contains(issue.Said, s => s == $"The project's test on the starting commit: {(dotnet ? "passed" : "failed")}.");
        // The weakened assertion: the project's own command ends well with every test passing, and it is not verified.
        Assert.Contains(weakened.Said, s => s.Contains("ended with exit code 0: 2 passed, 0 failed"));
        Assert.Contains(weakened.Said, s => s.StartsWith("The checks came to: failed.") && s.Contains("the examples you gave for this run don't hold"));
        if (dotnet) Assert.Contains(weakened.Said, s => s == "Flagged for the reviewer: In tests/App.Tests/BookingTests.cs the work rewrote an assertion.");
        Assert.NotEqual(ResultLabel.Verified, weakened.Label);
        Assert.NotEqual(ResultLabel.Verified, sentBack.Label);
        Assert.Contains(sentBack.Said, s => s.Contains("sent back to be mended"));
        // The repair: passed and held to the examples, and not verified until someone has read it.
        Assert.Contains(repair.Said, s => s.StartsWith("The checks came to: passed."));
        // Its evaluator reports each of the four examples by name: that, and not ending well, is what shows them to hold.
        Assert.Contains(repair.Said, s => s == "Your examples on it: passed. 4 of 4 reported: 4 held, 0 failed.");
        Assert.Contains(repair.Said, s => s.StartsWith($"Where its tests took their code from ({(dotnet ? OriginGrade.Strict : OriginGrade.Noticed)}): "));
        Assert.NotEqual(ResultLabel.Verified, repair.Label);
        Assert.Equal(label, reviewed.Label);
        Assert.Contains(reviewed.Said, s => s == "The review: clean.");
        var everything = told.Steps.SelectMany(s => s.Said).ToList();
        if (dotnet)
        {
            // Seen to load the candidate's own build: nothing is said to be short of anything.
            Assert.Contains(repair.Said, s => s.Contains("App.dll"));
            Assert.DoesNotContain(everything, s => s.StartsWith(ResultDecision.NotStrict) || s == EngineeringDemo.WouldNeed);
        }
        else
        {
            // Checked and reviewed clean, and called what that is: with LlamaTree's own reason, and once what verified would need.
            Assert.Equal("The result is called: Checks passed, not verified.", reviewed.Said[0]);
            Assert.Contains(reviewed.Said, s => s.StartsWith(ResultDecision.NotStrict) && s.Contains("which shows that they read the copy, and not which application code they loaded"));
            Assert.Single(everything, s => s == EngineeringDemo.WouldNeed);
            Assert.Contains("--engineering-demo --dotnet", EngineeringDemo.WouldNeed);
            Assert.DoesNotContain(told.Steps, s => s.Label == ResultLabel.Verified);
            Assert.DoesNotContain(everything, s => System.Text.RegularExpressions.Regex.IsMatch(s, @"called: [Vv]erified"));
        }
        // The branch moved: what would land is another commit, checked and read by nobody until the review that is offered is made.
        Assert.Contains(moved.Said, s => s.Contains("nobody has reviewed them together"));
        Assert.Contains(moved.Said, s => s.StartsWith("In the way: ") && s.EndsWith("You can: Review current branch result."));
        Assert.DoesNotContain(combined.Said, s => s.StartsWith("In the way: "));
        Assert.Contains(combined.Said, s => dotnet ? s == "What would land is called: verified." : s.StartsWith("What would land is not called verified: ") && s.Contains("not which application code they loaded"));

        // ---- Read four ways, and each says the same: a demonstration, what the result is called, which commit, what there is to take.
        var (page, lead, record, replay) = (told.Page!, told.Lead!, told.Record!, told.Replay!);
        Assert.Equal([EngineeringDemo.Notice, EngineeringDemo.Notice, EngineeringDemo.Notice, EngineeringDemo.Notice], new[] { S(page["demo"]), S(lead["demo"]), S(record["demo"]), S(replay["demo"]) });
        Assert.Equal([label, label, label, label],
            new[] { S(page["decision"]!["label"]), S(lead["decision"]!["label"]), S(record["decision"]!["label"]), S(replay["recordSays"]!["label"]) });
        var result = S(record["result"]!["commit"])!;
        Assert.Equal([result, result, result], new[] { S(page["decision"]!["commit"]), S(lead["decision"]!["commit"]), S(replay["targets"]![0]!["commit"]) });
        var take = S(record["result"]!["take"])!;
        Assert.StartsWith("git merge --ff-only ", take);
        // The replay gives it as what the record said when it was written, and as no command of its own.
        Assert.Equal([take, take], new[] { S(page["take"]!["command"]), S(replay["take"]!["recordSaid"]) });
        Assert.Null(replay["take"]!["command"]);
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
        other.Lead!["decision"]!["label"] = dotnet ? ResultLabel.ChecksPassed : ResultLabel.Verified;
        Assert.Contains(EngineeringDemo.Disagreements(other), d => d.StartsWith("What the result is called: "));
        // The command to take it is compared in all four as well: the lead's tool gives the same one, and one that gave another, or none, is caught.
        Assert.Equal(take, S(lead["take"]!["command"]));
        foreach (var wrong in new[] { "git merge --ff-only 0000000000000000000000000000000000000000", null })
        {
            var differing = lead.DeepClone().AsObject();
            if (wrong == null) differing.Remove("take"); else differing["take"]!["command"] = wrong;
            Assert.Contains(EngineeringDemo.Disagreements(told with { Lead = differing, Disagreements = [] }), d => d.StartsWith("The command to take it: ") && d.Contains("the lead's tool says " + (wrong ?? "nothing")));
        }
        Assert.Contains(EngineeringDemo.Disagreements(told with { Replay = new JsonObject { ["state"] = EngineeringReplay.Differed, ["results"] = new JsonArray() } }), d => d.Contains("The replay of the record came to \"differed\""));

        // ---- It is the demonstration's own: everything is under its folder, with a data folder of its own, and the temporary folder got nothing else from it.
        Assert.True(told.Kept && !told.Removed && told.Folder == root);
        Assert.Equal(["data", "repo"], Directory.EnumerateDirectories(root).Select(Path.GetFileName).Where(n => !n!.StartsWith("repo-eng-")).Order());
        Assert.True(File.Exists(Path.Combine(root, "data", EngineeringFeature.FileName)));
        var closing = EngineeringDemo.Closing(told);
        Assert.Contains($"agree on what the result is called ({(dotnet ? "Verified" : "Checks passed, not verified")})", closing);
        // What is said to be compared is what is: four ways where a replay has something to say, three where it has
        // nothing (it runs the commands again, and reads no review, acceptance or block), and the cost from the record alone.
        Assert.Contains("and a replay of the record agree on what the result is called", closing);
        Assert.Contains("that it is a demonstration, and the command to take it (the replay gives that as what the record said).", closing);
        Assert.Contains("The window's page, the lead's tool and the record agree on who reviewed it, what was accepted (nothing) and what stands in the way: three ways, since a replay runs the record's commands again and says nothing of these.", closing);
        Assert.Contains("What it cost is the record's count alone, compared with nothing:", closing);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(closing, "a replay of the record agree").Count);
        // A difference in what is compared three ways is found, said as that, and the closing says which of the two disagrees.
        var blocked = lead.DeepClone().AsObject();
        blocked["blocks"] = new JsonArray(new JsonObject { ["reason"] = "Something else." });
        var three = EngineeringDemo.Disagreements(told with { Lead = blocked, Disagreements = [] });
        Assert.StartsWith("What stands in the way (compared three ways: a replay says nothing of it): ", Assert.Single(three));
        var differing3 = EngineeringDemo.Closing(told with { Lead = blocked, Disagreements = three });
        Assert.Contains("and a replay of the record agree on what the result is called", differing3);
        Assert.Contains("The window's page, the lead's tool and the record DISAGREE on who reviewed it", differing3);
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
        var (offCode, off) = await CliAsync(EngineeringCli.Demo);
        Assert.Equal(EngineeringCli.Off, offCode);
        Assert.StartsWith(EngineeringCli.OffText, off);
        // (Other folders of the kind may come and go in the temporary folder while this runs, from other runs of these tests: only this one's is looked for.)
        Assert.DoesNotContain("demonstration", off);
        Assert.DoesNotContain("llamatree-demo-", off);

        // On: it opens and closes by saying what it is, tells the story, and its folder is gone afterwards. The profile it was asked from holds nothing of it.
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        var (code, said) = await CliAsync(EngineeringCli.Demo);
        Assert.True(code == EngineeringCli.Done, said);
        Assert.StartsWith("LlamaTree: a demonstration of an engineering run\n" + EngineeringDemo.Notice, said);
        // It says before it starts what it will not show, and at the repair that it is not verified, why, and what would be needed.
        Assert.Contains("its repair ends checked and reviewed and is not called verified", said);
        Assert.Contains("The result is called: Checks passed, not verified.", said);
        Assert.Contains(ResultDecision.NotStrict, said);
        Assert.Contains(EngineeringDemo.WouldNeed, said);
        Assert.DoesNotContain("The result is called: Verified", said);
        Assert.EndsWith(EngineeringDemo.Notice + "\n", said);
        foreach (var title in new[] { "1. The issue", "2. A weakened assertion", "4. The correct repair", "6. The branch moved", "7. The combined result, reviewed", "The same run, read four ways" }) Assert.Contains(title, said);
        var folder = System.Text.RegularExpressions.Regex.Match(said, @"The demonstration's folder was deleted: (.+llamatree-demo-[0-9a-f]{12})\r?\n").Groups[1].Value;
        Assert.True(folder.Length > 0, said);
        Assert.False(Directory.Exists(folder));
        Assert.DoesNotContain("DISAGREE", said);
        Assert.Equal([EngineeringFeature.FileName], Directory.EnumerateFileSystemEntries(data.Path).Select(Path.GetFileName));
        Assert.Empty(new EngineeringRuns(data.Path).Store.Load().Runs);
        // Asked for wrongly: the usage, and nothing is played.
        Assert.Equal(EngineeringCli.Cannot, (await CliAsync(EngineeringCli.Demo, "--forever")).Code);
        Assert.Equal(EngineeringCli.Cannot, (await CliAsync(EngineeringCli.Demo, "--dotnet", "--dotnet")).Code);
    }

    [Fact]
    public async Task The_dotnet_demonstration_says_before_it_starts_that_a_restore_may_download_and_without_the_sdk_says_what_is_missing_and_makes_nothing()
    {
        Assert.Contains("runs dotnet restore on the project, which may download its test packages from NuGet unless they are already on this computer", EngineeringDemo.Opening(dotnet: true));
        Assert.DoesNotContain("restore", EngineeringDemo.Opening());
        // No SDK by that name: said, with what to do, and no folder of the try is left.
        var tries = Directory.EnumerateDirectories(Path.GetTempPath(), "llamatree-demo-try-*").ToHashSet();
        var missing = await EngineeringDemo.DotNetMissingAsync(executable: "llamatree-no-such-dotnet");
        Assert.Contains("The .NET SDK isn't installed here: \"llamatree-no-such-dotnet\" isn't found on the path.", missing);
        Assert.Contains("or play the demonstration without --dotnet", missing);
        Assert.Empty(Directory.EnumerateDirectories(Path.GetTempPath(), "llamatree-demo-try-*").Except(tries));
        // What is told then: nothing was started and nothing made, and it ends as unable to.
        var told = new EngineeringDemo.Told([], null, null, null, null, [], "nowhere", false, true, missing) { Nothing = true };
        Assert.False(told.Ok);
        Assert.StartsWith("\nThe demonstration wasn't started, and nothing was made: The .NET SDK isn't installed here", EngineeringDemo.Closing(told));
    }

    [Fact]
    public async Task A_demonstration_given_a_folder_that_is_there_already_makes_nothing_and_deletes_nothing_of_it()
    {
        using var theirs = new TempFolder();
        File.WriteAllText(theirs.File("sentinel.txt"), "keep me");
        Directory.CreateDirectory(theirs.File("repo"));
        File.WriteAllText(Path.Combine(theirs.File("repo"), "work.txt"), "and me");

        // Not asked to keep anything: a demonstration deletes its folder when it is done, and this folder is not its own.
        var told = await EngineeringDemo.RunAsync(keep: false, root: theirs.Path);

        Assert.Contains("is there already: the demonstration is made in a folder of its own", told.Problem);
        Assert.Equal((true, false, false, false), (told.Nothing, told.Ok, told.Removed, told.Kept));
        Assert.Equal(("keep me", "and me"), (File.ReadAllText(theirs.File("sentinel.txt")), File.ReadAllText(Path.Combine(theirs.File("repo"), "work.txt"))));
        Assert.Equal(["repo", "sentinel.txt"], Directory.EnumerateFileSystemEntries(theirs.Path).Select(Path.GetFileName).Order());
        var closing = EngineeringDemo.Closing(told);
        Assert.StartsWith("\nThe demonstration wasn't started, and nothing was made: ", closing);
        Assert.DoesNotContain("was deleted", closing);
        // A file by that name is no folder of the demonstration's either, and is left as it is.
        var file = await EngineeringDemo.RunAsync(keep: false, root: theirs.File("sentinel.txt"));
        Assert.True(file.Nothing);
        Assert.Equal("keep me", File.ReadAllText(theirs.File("sentinel.txt")));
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
