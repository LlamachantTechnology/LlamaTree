using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using Bench = LlamaTree.Tests.EngineeringReliabilityTests.Bench;

namespace LlamaTree.Tests;

/// <summary>
/// A run's record since format 4: each test before and after, the rules in force, what is missing, each acceptance by
/// number, every go at every task, the branch and the tree the reviews read; and the copy made to share, with what
/// is this computer's and what looks like a secret taken out. The run is a real one (the bench of
/// <see cref="EngineeringReliabilityTests"/>); only the agents are played.
/// </summary>
public class EngineeringRecordTests
{
    private static readonly MachineDetails Machine = new("deborah", OperatingSystem.IsWindows() ? @"C:\Users\deborah" : "/home/deborah", OperatingSystem.IsWindows() ? @"C:\Users\deborah\AppData\Local\Temp" : "/tmp/deborah-tmp", "DEB-LAPTOP");

    /// <summary>A small change to a project whose rule is right already, checked and reviewed: a run that ends verified.</summary>
    internal static async Task<(Bench Bench, string Result)> VerifiedAsync()
    {
        var b = await Bench.StartAsync(EngineeringExamplesRunTests.Start(null), EngineeringExamplesRunTests.Project("&lt;", EngineeringExamplesRunTests.Asserts));
        await EngineeringExamplesRunTests.PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        EngineeringExamplesRunTests.Write(b.Attempt("fix"), "notes.txt", "2\n");
        var made = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        return (b, made);
    }

    [Fact]
    public async Task The_record_gives_each_test_before_and_after_the_rules_what_is_missing_every_go_and_the_tree_the_reviews_read()
    {
        var (b, made) = await VerifiedAsync();
        await using var bench = b;
        var shown = await b.AgreeAsync("reviewed", RunStatus.Verified);
        var (record, text) = (shown.Record, shown.Text);

        Assert.Equal((4, EngineeringRecord.Observations, false), (record["format"]!.GetValue<int>(), record["observations"]!.GetValue<string>(), record["shared"]!.GetValue<bool>()));
        Assert.Contains("> " + EngineeringRecord.Observations, text);
        Assert.Contains("not a guarantee", EngineeringRecord.Observations);

        // Each command in its parts, as it was started: what a replay runs.
        var step = b.Run.Checks[0].Steps[0];
        var command = record["checks"]![0]!["commands"]![0]!;
        Assert.Equal((step.Executable, step.TimeoutSeconds), (command["executable"]!.GetValue<string>(), command["seconds"]!.GetValue<int>()));
        Assert.Equal(step.Arguments, command["arguments"]!.AsArray().Select(a => a!.GetValue<string>()));

        // Before and after: the three tests of the report by name, on the starting commit and on the result, none of them changed.
        var cases = Assert.Single(record["cases"]!.AsArray())!;
        Assert.True(cases["byName"]!.GetValue<bool>(), cases.ToJsonString());
        Assert.Equal((b.Run.BaseCommit, made, 3, 3, 0, 3), (cases["before"]!["commit"]!.GetValue<string>(), cases["after"]!["commit"]!.GetValue<string>(), cases["before"]!["tests"]!.GetValue<int>(),
            cases["after"]!["tests"]!.GetValue<int>(), cases["changedInAll"]!.GetValue<int>(), cases["same"]!.GetValue<int>()));
        Assert.Contains("## Before and after, test by test", text);
        Assert.Contains("3 stand the same in both.", text);

        // The rules in force, with where a check's commands ran and with what.
        Assert.Equal((CheckPolicy.Version, true, CheckAccess.Text), (record["policy"]!["rules"]!.GetValue<int>(), record["policy"]!["reviewAsked"]!.GetValue<bool>(), record["policy"]!["access"]!.GetValue<string>()));
        Assert.Contains("this is no sandbox", CheckAccess.Text);
        Assert.Contains("ANTHROPIC_", CheckAccess.Text);
        Assert.Contains("- " + CheckAccess.Text, text);

        // What it can't say: this run was given no examples, and says so; nothing is said to be missing that isn't.
        var missing = record["missingEvidence"]!.AsArray().Select(m => m!["what"]!.GetValue<string>()).ToList();
        Assert.Contains(missing, m => m.StartsWith("No examples were given for the run"));
        Assert.DoesNotContain(missing, m => m.Contains("No review was asked for") || m.Contains("no longer kept") || m.Contains("never kept"));
        Assert.Contains("## What this record can't say", text);

        // Every go at every task, with the commits: the writer's from the starting commit to what it handed in, the review of that very commit.
        var attempts = record["attempts"]!.AsArray();
        Assert.Equal(b.Run.Attempts.Count, attempts.Count);
        var wrote = attempts.Single(a => a!["kind"]!.GetValue<string>() == TaskKind.Implementation)!;
        Assert.Equal((b.Run.BaseCommit, "Writer", "accepted"), (wrote["startedFrom"]!.GetValue<string>(), wrote["by"]!.GetValue<string>(), wrote["status"]!.GetValue<string>()));
        var reviewed = attempts.Single(a => a!["kind"]!.GetValue<string>() == TaskKind.Review)!;
        Assert.Equal((made, EngineeringScheduler.Clean), (reviewed["startedFrom"]!.GetValue<string>(), reviewed["verdict"]!.GetValue<string>()));
        Assert.Contains("## Every go at every task", text);

        // The tree the reviews read is the result's own; the branch was never looked at, and that is said.
        var target = record["target"]!;
        Assert.Equal((made, b.TreeOf(made), b.TreeOf(made)), (target["reviewed"]!.GetValue<string>(), target["reviewedTree"]!.GetValue<string>(), target["resultTree"]!.GetValue<string>()));
        Assert.Null(target["branch"]);
        Assert.Contains("never checked against a branch", target["text"]!.GetValue<string>());
        Assert.Empty(record["approvals"]!.AsArray());

        // The branch moves and the result is checked against it: the record says where the branch was, and that what would land was reviewed by nobody as a whole.
        b.Repo.Commit(("moved.txt", "1\n"));
        var tip = b.Head();
        await b.LandAsync();
        var landed = (await b.AgreeAsync("checked against a branch that moved", RunStatus.Verified, landing: EngineeringBoard.Take(b.Run.Landings[^1].Commit!))).Record;
        Assert.Equal((tip, b.Run.Landings[^1].Commit, false), (landed["target"]!["branchWasAt"]!.GetValue<string>(), landed["target"]!["wouldLand"]!.GetValue<string>(), landed["target"]!["wouldLandReviewed"]!.GetValue<bool>()));
        Assert.Equal(made, landed["target"]!["reviewed"]!.GetValue<string>());   // the reviews read the result, not what would land
        Assert.Contains(landed["missingEvidence"]!.AsArray(), m => m!["what"]!.GetValue<string>() == "What it combined was checked, and reviewed by nobody as a whole.");
        Assert.Contains("reviewed by nobody as a whole", EngineeringRecord.Text(landed));

        // Written where the run is kept, and nowhere else: the full record by default, the copy to share only when asked for and beside it.
        var folder = Path.GetDirectoryName(b.Runs.Store.PathOf(b.RunId))!;
        var path = b.Runs.Store.WriteRecord(b.RunId, landed.ToJsonString(), EngineeringRecord.Text(landed));
        Assert.Equal(Path.Combine(folder, "record.md"), path);
        Assert.False(File.Exists(Path.Combine(folder, "record.shared.json")));
        var copy = RecordRedaction.Shared(landed, Machine);
        Assert.Equal(Path.Combine(folder, "record.shared.md"), b.Runs.Store.WriteRecord(b.RunId, copy.ToJsonString(), EngineeringRecord.Text(copy), shared: true));
        Assert.Equal(landed.ToJsonString(), File.ReadAllText(Path.Combine(folder, "record.json")));   // the full one is as it was
        // The copy holds the same result for the same tree, and says it is a copy.
        Assert.Null(EngineeringRecord.Holds(copy, b.TreeOf(made)));
        Assert.True(copy["shared"]!.GetValue<bool>());
        Assert.StartsWith("This is a copy made to share.", copy["redacted"]!["text"]!.GetValue<string>());
        Assert.Contains("> This is a copy made to share.", File.ReadAllText(Path.Combine(folder, "record.shared.md")));
        Assert.All(copy["goes"]!.AsArray(), g => Assert.Equal(RecordRedaction.Mark, g!["machine"]!.GetValue<string>()));
        Assert.All(landed["goes"]!.AsArray(), g => Assert.NotEqual(RecordRedaction.Mark, g!["machine"]!.GetValue<string>()));
    }

    [Fact]
    public async Task A_shared_copy_of_a_real_run_holds_no_secret_of_a_steps_arguments_anywhere_and_the_record_it_was_made_from_is_unchanged()
    {
        // A real run whose one check is started with a secret after a flag that names one, a token in a well-known
        // shape, and this computer's account, home folder and name: the wrapper takes no notice of any of them.
        var home = Machine.Home!;
        string[] secrets = ["sample-value", "ghp_0123456789abcdefghij0123456789abcdef"];
        var plain = EngineeringReliabilityTests.Checks().Steps[0];
        var step = new CheckStep
        {
            Executable = plain.Executable, TimeoutSeconds = 60, Tests = true, Report = TestReports.JUnit, ReportPath = "out/report.junit",
            Arguments = [.. plain.Arguments, "--api-key", secrets[0], secrets[1], "--owner", Machine.User!, "--on", Machine.Host!, Path.Combine(home, "src")],
        };
        var start = EngineeringExamplesRunTests.Start(null) with { Checks = [EngineeringVerificationTests.Fixture.Profile(step)] };
        await using var b = await Bench.StartAsync(start, EngineeringExamplesRunTests.Project("&lt;", EngineeringExamplesRunTests.Asserts));
        await EngineeringExamplesRunTests.PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        EngineeringExamplesRunTests.Write(b.Attempt("fix"), "notes.txt", "2\n");
        await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Dispatch.Idle, "the checks to pass");

        var record = b.Runs.RecordOf(b.Run, DateTime.UtcNow);
        var before = record.ToJsonString();
        var homeInJson = home.Replace("\\", "\\\\");
        // The control: the step really ran with them, and the full record says so, in the command's parts and in what a step is said to have done.
        Assert.Contains(secrets[0], record["goes"]![0]!["steps"]![0]!["said"]!.GetValue<string>());
        foreach (var held in new[] { secrets[0], secrets[1], Machine.User!, Machine.Host!, homeInJson }) Assert.Contains(held, before);

        var copy = RecordRedaction.Shared(record, Machine);
        var (json, text) = (copy.ToJsonString(), EngineeringRecord.Text(copy));

        Assert.Equal(before, record.ToJsonString());   // the record it was made from is as it was
        foreach (var (where, all) in new[] { ("the shared JSON", json), ("the shared Markdown", text) })
        {
            foreach (var secret in secrets) Assert.False(all.Contains(secret), $"{where} still holds {secret}: {Around(all, secret)}");
            foreach (var mine in new[] { Machine.User!, Machine.Host!, home, homeInJson, home.Replace('\\', '/') }.Distinct())
                Assert.False(all.Contains(mine, StringComparison.OrdinalIgnoreCase), $"{where} still holds {mine}: {Around(all, mine)}");
        }
        // The command can still be read for what it does: the flag stays, its value doesn't.
        Assert.Contains("--api-key " + RecordRedaction.Mark, copy["goes"]![0]!["steps"]![0]!["said"]!.GetValue<string>());
        Assert.Contains("--api-key " + RecordRedaction.Mark, text);

        static string Around(string all, string what) => all.IndexOf(what, StringComparison.OrdinalIgnoreCase) is var at and >= 0 ? all[Math.Max(0, at - 80)..Math.Min(all.Length, at + what.Length + 40)] : "";
    }

    [Fact]
    public void A_shared_copy_takes_out_secret_looking_arguments_tokens_and_this_computers_details_and_leaves_commits_and_the_original_alone()
    {
        var home = Machine.Home!;
        var commit = new string('a', 40);
        var record = new JsonObject
        {
            ["format"] = 4, ["shared"] = false, ["goal"] = "Deploy with ghp_0123456789abcdefghij0123456789abcdef for deborah on DEB-LAPTOP",
            ["result"] = new JsonObject { ["commit"] = commit, ["tree"] = new string('b', 40), ["take"] = "git merge --ff-only " + commit },
            ["checks"] = new JsonArray(new JsonObject
            {
                ["commands"] = new JsonArray(new JsonObject
                {
                    ["command"] = $"dotnet test --api-key s3cr3t-value -p:Password=hunter2 --logger trx {home}{Path.DirectorySeparatorChar}src",
                    ["executable"] = "dotnet",
                    ["arguments"] = new JsonArray("test", "--api-key", "s3cr3t-value", "-p:Password=hunter2", "--logger", "trx", "DB_PASSWORD=pw", "https://bob:pw123@example.invalid/feed", Path.Combine(home, "src")),
                }),
            }),
            ["goes"] = new JsonArray(new JsonObject { ["machine"] = "0123456789ab", ["commit"] = commit, ["note"] = $"\"cmd\" wrote {Machine.Temp}{Path.DirectorySeparatorChar}llamatree-check-1 for undeborahs" }),
        };
        var before = record.ToJsonString();

        var copy = RecordRedaction.Shared(record, Machine);

        Assert.Equal(before, record.ToJsonString());   // the record it was made from is untouched
        var command = copy["checks"]![0]!["commands"]![0]!;
        Assert.Equal(["test", "--api-key", "<redacted>", "-p:Password=<redacted>", "--logger", "trx", "DB_PASSWORD=<redacted>", "https://<redacted>@example.invalid/feed", "~" + Path.DirectorySeparatorChar + "src"],
            command["arguments"]!.AsArray().Select(a => a!.GetValue<string>()));
        // The line is written again from the redacted parts, whatever the line was: here it left two of them out, and the copy's doesn't.
        Assert.Equal($"dotnet test --api-key <redacted> -p:Password=<redacted> --logger trx DB_PASSWORD=<redacted> https://<redacted>@example.invalid/feed ~{Path.DirectorySeparatorChar}src", command["command"]!.GetValue<string>());
        Assert.Equal("Deploy with <redacted> for <user> on <host>", copy["goal"]!.GetValue<string>());
        // A name inside another word is not the account's name; the temporary folder goes before the home folder it is in.
        Assert.Equal($"\"cmd\" wrote <temp>{Path.DirectorySeparatorChar}llamatree-check-1 for undeborahs", copy["goes"]![0]!["note"]!.GetValue<string>());
        Assert.Equal(RecordRedaction.Mark, copy["goes"]![0]!["machine"]!.GetValue<string>());
        // What the record is checked by stays: commits, trees and the command to take the result with.
        Assert.Equal((commit, "git merge --ff-only " + commit), (copy["result"]!["commit"]!.GetValue<string>(), copy["result"]!["take"]!.GetValue<string>()));
        var all = copy.ToJsonString();
        foreach (var secret in new[] { "s3cr3t-value", "hunter2", "pw123", "ghp_0123456789", "DEB-LAPTOP", "0123456789ab\"" }) Assert.DoesNotContain(secret, all);
        Assert.DoesNotContain(home.Replace("\\", "\\\\"), all);
        // Three arguments in the parts (the line is written again from them, and no longer counted for itself); a sign-in in a URL and a token in the goal.
        Assert.Equal((3, 2), (copy["redacted"]!["arguments"]!.GetValue<int>(), copy["redacted"]!["tokens"]!.GetValue<int>()));
        Assert.Contains("a secret written any other way is not found", copy["redacted"]!["text"]!.GetValue<string>());
        Assert.Contains("can't be replayed from this copy", copy["redacted"]!["text"]!.GetValue<string>());

        // Nothing that isn't a secret is taken for one: an ordinary command comes through as it was.
        Assert.Equal(["test", "--no-build", "--filter", "Category=Fast", "-c", "Release", "tests/Auth.Tests"], RecordRedaction.Arguments(["test", "--no-build", "--filter", "Category=Fast", "-c", "Release", "tests/Auth.Tests"]));
        // A command kept as a line only (a record of an earlier format) has no parts to be written again from, and a line isn't taken apart
        // word by word: one that names a secret is left out whole, one that names none stays.
        var lines = RecordRedaction.Shared(new JsonObject { ["checks"] = new JsonArray(new JsonObject { ["commands"] = new JsonArray(new JsonObject { ["command"] = "npm run test -- --token abc" }, new JsonObject { ["command"] = "npm run test" }) }) }, Machine);
        Assert.Equal([RecordRedaction.LeftOutCommand, "npm run test"], lines["checks"]![0]!["commands"]!.AsArray().Select(c => c!["command"]!.GetValue<string>()));
    }

    [Fact]
    public void Approvals_are_numbered_in_the_order_they_were_decided_and_a_number_is_one_decision_for_good()
    {
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var run = new EngineeringRun
        {
            RunId = "r1", BaseCommit = "c0",
            Tasks = [new EngineeringTask { Id = "t1", Title = "Check the result", Kind = TaskKind.Verification, Exception = "The slow suite is known to fail on this machine.", ExceptionAt = t0.AddHours(3) }],
            SupersededDecisions =
            [
                new SupersededDecision { TaskId = "t1", What = "Check the result", Reason = "Second, for the mended one.", At = t0.AddHours(2), SupersededAt = t0.AddHours(2.5), Why = "The plan changed." },
                new SupersededDecision { TaskId = "t1", What = "Check the result", Reason = "First.", At = t0.AddHours(1), SupersededAt = t0.AddHours(1.5), Why = "The result was sent back to be mended." },
            ],
        };
        var approvals = RecordParts.Approvals(run);
        Assert.Equal(["1 superseded First.", "2 superseded Second, for the mended one.", "3 stands The slow suite is known to fail on this machine."],
            approvals.Select(a => $"{a!["version"]} {a["state"]!.GetValue<string>()} {a["reason"]!.GetValue<string>()}"));
        var text = new System.Text.StringBuilder();
        RecordParts.Text(text, new JsonObject { ["approvals"] = approvals });
        Assert.Contains("- Approval 1 (no longer stands, since 2026-01-01T01:30:00.0000000Z): Check the result: First.", text.ToString());
        Assert.Contains("- Approval 3 (stands): Check the result: The slow suite is known to fail on this machine.", text.ToString());
    }

    [Fact]
    public void A_record_of_an_earlier_format_is_still_read_and_nothing_is_said_for_what_it_never_held()
    {
        // As format 3 wrote it: no cases, rules, missing evidence, approvals, goes at tasks or target, and commands as lines only.
        var tree = new string('b', 40);
        var old = new JsonObject
        {
            ["format"] = 3, ["run"] = "r1", ["goal"] = "Do it.", ["status"] = RunStatus.Verified, ["verified"] = true, ["startedFrom"] = "c0",
            ["decision"] = new JsonObject { ["text"] = "Verified", ["checks"] = CheckFact.Passed, ["checksText"] = "passed", ["reviewsText"] = "clean" },
            ["result"] = new JsonObject { ["commit"] = "c1", ["tree"] = tree, ["take"] = "git merge --ff-only c1" },
            ["accepted"] = new JsonArray(), ["checks"] = new JsonArray(new JsonObject { ["commands"] = new JsonArray(new JsonObject { ["command"] = "dotnet test", ["mustRunTests"] = true }) }),
            ["goes"] = new JsonArray(), ["beforeTheWork"] = new JsonArray(), ["reviews"] = new JsonArray(), ["landings"] = new JsonArray(),
        };
        Assert.Null(EngineeringRecord.Holds(old, tree));
        var text = EngineeringRecord.Text(old);
        Assert.Contains("- **Came to:** Verified\n", text);
        Assert.Contains("- `dotnet test` (must show that tests ran)", text);
        foreach (var heading in new[] { "## Before and after", "## The rules this run was held to", "## What this record can't say", "## Every go at every task", "## The branch, and what the reviews read", "copy made to share" })
            Assert.DoesNotContain(heading, text);
        // A copy to share can be made of it all the same.
        Assert.True(RecordRedaction.Shared(old, Machine)["shared"]!.GetValue<bool>());
    }
}
