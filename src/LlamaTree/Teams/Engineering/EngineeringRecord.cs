using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// A run written down so that it can be checked again without LlamaTree: what it was asked, the commit it started
/// from, the result and the exact tree the checks ran on, each command of each check, each go at them with a digest of
/// what it printed, who reviewed and how they were held to reading, and everything the person accepted with their
/// reason. Someone with the repository and this record can compare a branch's tree with it and run the same commands.
/// It says what LlamaTree saw; it is not signed, and proves nothing to someone who doesn't trust its author.
/// </summary>
internal static class EngineeringRecord
{
    public const int Format = 1;

    /// <param name="output">What a go at the checks printed, by its reference; null when it's no longer kept.</param>
    public static JsonObject Build(EngineeringRun run, Func<string, string?> output, DateTime now)
    {
        var status = EngineeringScheduler.Status(run);
        var result = EngineeringBoard.Result(run);
        string? Digest(string? reference) => reference != null && output(reference) is { } text ? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))) : null;
        return new JsonObject
        {
            ["format"] = Format, ["madeBy"] = "LlamaTree engineering run", ["madeAt"] = now.ToString("o"),
            ["run"] = run.RunId, ["goal"] = run.Goal, ["status"] = status,
            ["verified"] = status == RunStatus.Verified,
            ["startedFrom"] = run.BaseCommit,
            ["result"] = result is { } r ? new JsonObject { ["commit"] = r.Commit, ["tree"] = r.Tree, ["take"] = EngineeringBoard.Take(r.Commit) } : null,
            ["accepted"] = new JsonArray([.. run.Tasks.Where(t => t.Exception != null).Select(t => (JsonNode)new JsonObject { ["what"] = t.Title, ["reason"] = t.Exception })]),
            ["checks"] = new JsonArray([.. run.Checks.Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Id, ["name"] = c.Name, ["version"] = c.Version,
                ["commands"] = new JsonArray([.. c.Steps.Select(s => (JsonNode)new JsonObject { ["command"] = EngineeringBoard.Line(s), ["mustRunTests"] = s.Tests, ["minutes"] = Math.Round(s.TimeoutSeconds / 60.0, 1) })]),
            })]),
            ["goes"] = new JsonArray([.. run.Evidence.Select(e => (JsonNode)new JsonObject
            {
                ["checks"] = e.ProfileId, ["checksVersion"] = e.ProfileVersion, ["commit"] = e.CandidateCommit, ["tree"] = e.TreeId, ["outcome"] = e.Outcome,
                ["exitCode"] = e.ExitCode, ["tests"] = e.Tests, ["note"] = e.Note, ["machine"] = e.EnvironmentId, ["at"] = e.At.ToString("o"),
                ["for"] = e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) == true ? "what would land on a branch that had moved" : "the result",
                ["output"] = Digest(e.LogRef),
            })]),
            ["beforeTheWork"] = new JsonArray([.. EngineeringBoard.Preflight(run).Select(p => (JsonNode)new JsonObject { ["checks"] = p.Checks, ["found"] = p.Text, ["asItShouldBe"] = p.Tone != "danger" })]),
            ["reviews"] = new JsonArray([.. run.Tasks.Where(t => t.Kind == TaskKind.Review).Select(t =>
            {
                var a = run.Attempt(t.CurrentAttemptId);
                var role = run.Workers.FirstOrDefault(w => w.Id == a?.WorkerId) is { } w ? run.Role(w.RoleId) : null;
                return (JsonNode)new JsonObject
                {
                    ["reviewer"] = role?.Title, ["agent"] = role?.Command, ["of"] = a?.StartCommit, ["verdict"] = a?.Verdict, ["status"] = t.Status,
                    ["startedSoItCouldntWrite"] = a?.Guard, ["folderComparedAfterwards"] = t.Status == WorkStatus.Accepted && a?.FolderUnchanged == true,
                };
            })]),
            ["landings"] = new JsonArray([.. run.Landings.Select(l => (JsonNode)new JsonObject
            {
                ["branchWasAt"] = l.Tip, ["branch"] = l.Branch, ["commit"] = l.Commit, ["tree"] = l.Tree, ["outcome"] = l.Outcome, ["note"] = l.Note, ["at"] = l.At.ToString("o"),
            })]),
            ["numbers"] = EngineeringBoard.Summary(run, now),
        };
    }

    /// <summary>
    /// Whether a branch whose tree is <paramref name="tree"/> holds files this record says were checked and passed: the
    /// result's own tree when the run was verified, or a landing's that passed. Null when it does; else why not.
    /// </summary>
    public static string? Holds(JsonNode record, string tree)
    {
        if (record["verified"]?.GetValue<bool>() == true && record["result"]?["tree"]?.GetValue<string>() == tree) return null;
        if ((record["landings"]?.AsArray() ?? []).Any(l => l?["outcome"]?.GetValue<string>() == LandingOutcome.Passed && l["tree"]?.GetValue<string>() == tree)) return null;
        return record["verified"]?.GetValue<bool>() != true && record["result"]?["tree"]?.GetValue<string>() == tree
            ? "That is the run's result, which was accepted as it is and not verified."
            : "That tree isn't one this record says was checked and passed.";
    }

    /// <summary>The record for a person to read, with how to check a branch against it by hand.</summary>
    public static string Text(JsonObject record)
    {
        string S(JsonNode? n) => n?.ToString() ?? "";
        var text = new StringBuilder($"# Engineering run {S(record["run"])}\n\n{S(record["goal"])}\n\n");
        text.Append($"- **Came to:** {S(record["status"])}{(record["verified"]?.GetValue<bool>() == true ? "" : " (not verified)")}\n- **Started from:** `{S(record["startedFrom"])}`\n");
        if (record["result"] is { } result)
            text.Append($"- **Result:** commit `{S(result["commit"])}`\n- **Files the checks ran on (tree):** `{S(result["tree"])}`\n- **To take it:** `{S(result["take"])}`\n");
        foreach (var a in record["accepted"]!.AsArray()) text.Append($"- **Accepted as it is:** {S(a!["what"])}: {S(a["reason"])}\n");
        text.Append("\n## To check a branch against this record\n\n1. `git rev-parse <branch>^{tree}` prints the branch's tree. It holds what was checked only if that is the tree above, or the tree of a landing below that passed.\n2. Run the commands below in a clean copy of that commit. They are what LlamaTree ran.\n\n## The checks\n\n");
        foreach (var c in record["checks"]!.AsArray())
            foreach (var s in c!["commands"]!.AsArray()) text.Append($"- `{S(s!["command"])}`{(s["mustRunTests"]?.GetValue<bool>() == true ? " (must show that tests ran)" : "")}\n");
        text.Append("\n## Each go at them\n\n");
        foreach (var g in record["goes"]!.AsArray())
            text.Append($"- {S(g!["at"])}: **{S(g["outcome"])}** on `{S(g["commit"])}` (tree `{S(g["tree"])}`), for {S(g["for"])}{(g["tests"] != null ? $", {S(g["tests"])} tests" : "")}. {S(g["note"])}{(g["output"] != null ? $" Output {S(g["output"])}." : "")}\n");
        if (record["beforeTheWork"]!.AsArray().Count > 0) text.Append("\n## The checks, tried before the work came in\n\n");
        foreach (var p in record["beforeTheWork"]!.AsArray()) text.Append($"- {(p!["asItShouldBe"]!.GetValue<bool>() ? "" : "**Look at this.** ")}{S(p["found"])}\n");
        text.Append("\n## Reviews\n\n");
        foreach (var r in record["reviews"]!.AsArray())
            text.Append($"- {S(r!["reviewer"])} ({S(r["agent"])}): {(r["verdict"] != null ? S(r["verdict"]) : S(r["status"]))}. {(r["startedSoItCouldntWrite"] != null ? "Started so that it couldn't change files. " : "")}{(r["folderComparedAfterwards"]!.GetValue<bool>() ? "Its folder was compared with what it was given afterwards, and was unchanged." : "")}\n");
        if (record["landings"]!.AsArray().Count > 0) text.Append("\n## Against the branch as it had become\n\n");
        foreach (var l in record["landings"]!.AsArray())
            text.Append($"- {S(l!["at"])}: branch at `{S(l["branchWasAt"])}`: **{S(l["outcome"])}**{(l["commit"] != null ? $", commit `{S(l["commit"])}` (tree `{S(l["tree"])}`)" : "")}. {S(l["note"])}\n");
        text.Append($"\n## In numbers\n\n```json\n{record["numbers"]?.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })}\n```\n\nWritten by LlamaTree from what it saw. It isn't signed.\n");
        return text.ToString();
    }
}
