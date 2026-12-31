using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Git;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// A run's record tried again on this computer: the commands the record names, run on the commit it names, in a new
/// copy of that commit's files, and what they came to held beside what the record says they came to then.
/// </summary>
/// <remarks>
/// It is a look, and nothing else. It reads a record file and a repository; it writes to neither, and to no run: what
/// it runs is kept in a folder of its own under the temporary folder, which is deleted when it is done, so nothing of
/// it is ever a run's evidence, and nothing is carried from one replay to the next. It lands nothing, and no result
/// becomes verified (or stops being) by it. Taking the result stays the separate step the record describes, which is
/// said again with its fast-forward command and what must be true afterwards.
/// <para>
/// Without <c>run</c> it only says what it would do: whether each thing it needs is there, and each command in its
/// parts. What is compared is what a second go can show: for each command whether it ran, how it ended, how many tests
/// ran, passed, failed and were skipped, which tests by name, and the tree. What the checks printed isn't compared
/// (it holds times and folders). What a second go can't show is said as such: the reviews, the examples, the copies
/// with a file broken on purpose and the comparison with the starting commit.
/// </para>
/// </remarks>
internal static class EngineeringReplay
{
    public const string Preview = "preview", Blocked = "blocked", Matched = "matched", Differed = "differed", Partly = "partly";

    /// <summary>What is always said: a replay is no part of taking the result, and no evidence for any run.</summary>
    public const string Separate = "A replay is a look and nothing more: it lands nothing, changes no branch and no run, and no result becomes verified by it. What it ran is deleted when it is done, and is never a run's evidence.";

    /// <summary>Said with what the record said of taking the result: it is what was written then, and no command of the replay's.</summary>
    public const string TakeIsHistory = "That is what the record said then, not a command to run now: a replay reads no branch and doesn't know where yours is today. To take the result, open the run in LlamaTree and check it against your branch, which gives the command for the branch as it is.";

    private static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static int? I(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    private static bool? B(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    /// <summary>A digest of a kept list of tests (<see cref="TestCount.NamesText"/>) that is the same whatever order its lines are in: each test with what it came to, sorted.</summary>
    public static string Unordered(string names) =>
        "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", names.Split('\n').Select(l => l.TrimEnd('\r')).Order(StringComparer.Ordinal)))));

    private static async Task<string?> GitAsync(string repo, CancellationToken ct, params string[] args) =>
        await GitService.RunAsync(repo, args, ct: ct) is { Ok: true } done ? done.Text.Trim() : null;

    /// <summary>The checks a record names, as they would be started; for each command that can't be, why not.</summary>
    private static List<(CheckProfile Profile, List<string?> Cannot)> Checks(JsonObject record)
    {
        var checks = new List<(CheckProfile, List<string?>)>();
        foreach (var c in record["checks"] as JsonArray ?? [])
        {
            var profile = new CheckProfile { Id = S(c!["id"]) ?? "", Name = S(c["name"]) ?? "", Version = I(c["version"]) ?? 1, Resources = [.. (c["cannotShare"] as JsonArray ?? []).Select(r => S(r) ?? "")] };
            var cannot = new List<string?>();
            foreach (var s in c["commands"] as JsonArray ?? [])
            {
                var seconds = I(s!["seconds"]) ?? (int)Math.Round((s["minutes"] is JsonValue m && m.TryGetValue<double>(out var minutes) ? minutes : 10) * 60);
                CheckStep? step = null;
                string? why = null;
                // Since format 4 a command is kept in its parts. Before that there is only its line, read as a check's line is.
                if (s["executable"] is not null && s["arguments"] is JsonArray arguments)
                    step = new CheckStep { Executable = S(s["executable"]) ?? "", Arguments = [.. arguments.Select(a => S(a) ?? "")], TimeoutSeconds = seconds };
                else
                    try { step = EngineeringBoard.Step(S(s["command"]) ?? "", seconds); step.CountPattern = null; step.Tests = false; }
                    catch (ArgumentException ex) { why = "its command can't be read back from the line the record gives: " + ex.Message; }
                step ??= new CheckStep { Executable = "", TimeoutSeconds = seconds };
                // How many report files the step is to write each go is part of what it is held to: a replay holds it to the same.
                (step.Id, step.Tests, step.MinTests, step.Report, step.ReportPath, step.ReportFiles, step.CountPattern, step.NamePattern, step.OriginModule) =
                    (S(s["id"]), B(s["mustRunTests"]) ?? false, I(s["atLeast"]) ?? 1, S(s["report"]), S(s["reportAt"]), I(s["reportFiles"]), S(s["countPattern"]), S(s["namePattern"]), S(s["originModule"]));
                // A copy made to share has what looked like a secret, and this computer's details, taken out of its commands: what is left isn't what ran.
                string[] marks = [RecordRedaction.Mark, "<temp>", "<user>", "<host>"];
                if (why == null && new[] { step.Executable }.Concat(step.Arguments).Any(p => marks.Any(p.Contains)))
                    why = "part of its command was taken out when the record was made to share, so what ran then can't be run again from this copy: replay from the full record, on the computer it was written on";
                else if (why == null && step.Executable.Length == 0) why = "the record names no program for it";
                profile.Steps.Add(step);
                cannot.Add(why);
            }
            checks.Add((profile, cannot));
        }
        return checks;
    }

    /// <summary>
    /// Reads the record at <paramref name="recordPath"/> and says what replaying it in <paramref name="repo"/> needs
    /// and would run; with <paramref name="run"/>, runs it and compares. Never throws for what it finds: a record that
    /// can't be read, or a repository that isn't one, is a report saying so.
    /// </summary>
    /// <param name="scratch">Where the replay makes the folder its copy's output is kept in while it runs; the temporary folder when null. The replay makes a new folder of its own there and deletes that one afterwards, and nothing else: a folder it was given is left with whatever it held (and is removed only if the replay made it and it is empty again).</param>
    public static async Task<JsonObject> ReplayAsync(string recordPath, string repo, bool run, CancellationToken ct = default, string? scratch = null)
    {
        var (needs, commands, results, notReplayed) = (new JsonArray(), new JsonArray(), new JsonArray(), new JsonArray());
        var report = new JsonObject { ["recordFile"] = Path.GetFullPath(recordPath), ["repository"] = Path.GetFullPath(repo), ["state"] = Preview, ["ran"] = false, ["separate"] = Separate, ["prerequisites"] = needs, ["commands"] = commands, ["results"] = results, ["notReplayed"] = notReplayed };
        bool Need(string what, bool ok, string text) { needs.Add(new JsonObject { ["what"] = what, ["ok"] = ok, ["text"] = text }); if (!ok) report["state"] = Blocked; return ok; }

        // ---- The record itself.
        JsonObject? record = null;
        try { record = JsonNode.Parse(await File.ReadAllTextAsync(recordPath, ct)) as JsonObject; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { Need("record", false, "The record couldn't be read: " + ex.Message); return report; }
        if (record == null || I(record["format"]) is not { } format || S(record["run"]) == null) { Need("record", false, "That file isn't a run's record (record.json)."); return report; }
        if (format > EngineeringRecord.Format) { Need("record", false, $"The record is of format {format}, later than the format {EngineeringRecord.Format} this LlamaTree reads: replay it with the LlamaTree that wrote it, or a later one."); return report; }
        Need("record", true, $"The record of run {S(record["run"])}, format {format}{(B(record["shared"]) == true ? ", a copy made to share" : "")}.");
        (report["run"], report["format"], report["shared"]) = (S(record["run"]), format, B(record["shared"]) == true);
        // What the record says the result was: said back as the record has it, and never made more of by anything below.
        report["recordSays"] = new JsonObject { ["label"] = S(record["decision"]?["label"]), ["text"] = S(record["decision"]?["text"]) ?? (B(record["verified"]) == true ? "Verified" : "Not verified"), ["verified"] = B(record["verified"]) == true, ["status"] = S(record["status"]) };
        // A demonstration's record is one: whatever is replayed of it says so too.
        if (record["workflows"] != null || record[ApplicationTests.AppEvidenceRecord.Member] != null)
        {
            report["workflowHistory"] = WorkflowDisplay.History(record);
            notReplayed.Add("GitHub, approvals and running application checks remain historical. Only local checks can be compared here.");
        }
        if (S(record["demo"]) is { } demo) report["demo"] = demo;

        // ---- What would be replayed: the result, and what would land where that is another commit.
        var targets = new List<(string What, string Commit, string? Tree)>();
        if (record["result"] is JsonObject result && S(result["commit"]) is { Length: > 0 } commit)
        {
            targets.Add(("the result", commit, S(result["tree"])));
            if (S(result["takes"]) is { Length: > 0 } takes && takes != commit)
                targets.Add(("what would land on the branch as it had become", takes, (record["landings"] as JsonArray ?? []).Select(l => l!).LastOrDefault(l => S(l["commit"]) == takes) is { } landing ? S(landing["tree"]) : null));
            // What the record said of taking the result when it was written: history, kept apart from everything a
            // replay does, and never a command of the replay's own. It reads no branch, so it can't say what there
            // is to take now; and it is text out of a file, which a replay that differed or couldn't be made has no
            // reason to pass on (it is taken out again below then).
            if (S(result["take"]) is { } take && S(result["takes"]) is { } taken)
                report["take"] = new JsonObject { ["recordSaid"] = take, ["commit"] = taken, ["then"] = EngineeringBoard.Taken(taken, targets[^1].Tree), ["history"] = TakeIsHistory };
            else if (S(result["takeWithheld"]) is { } withheld) report["take"] = new JsonObject { ["withheld"] = withheld };
        }
        if (report["workflowHistory"] != null) Untake(report, "only a current run can offer its reviewed commit");
        if (!Need("result", targets.Count > 0, targets.Count > 0 ? $"The record names {string.Join(" and ", targets.Select(t => $"{t.What}, commit {t.Commit}"))}." : "The record names no result: the run made no commit that its checks ran on, so there is nothing to replay.")) return report;
        report["targets"] = new JsonArray([.. targets.Select(t => (JsonNode)new JsonObject { ["what"] = t.What, ["commit"] = t.Commit, ["tree"] = t.Tree })]);

        // ---- The repository, the commits and their trees.
        var isRepo = Directory.Exists(repo) && await GitAsync(repo, ct, "rev-parse", "--git-dir") != null;
        Need("repository", isRepo, isRepo ? $"{Path.GetFullPath(repo)} is a Git repository." : $"{Path.GetFullPath(repo)} isn't a Git repository that Git can read here.");
        foreach (var t in isRepo ? targets : [])
        {
            var tree = await GitAsync(repo, ct, "rev-parse", "--verify", "--quiet", t.Commit + "^{tree}");
            if (!Need("commit", tree != null, tree != null ? $"Commit {t.Commit} ({t.What}) is in this repository." : $"Commit {t.Commit} ({t.What}) isn't in this repository: fetch it, or replay where the run's branches are. Nothing is fetched for you.")) continue;
            Need("tree", t.Tree is not { Length: > 0 } || t.Tree == tree, t.Tree is not { Length: > 0 } ? $"The record gives no tree for {t.What}; here it is {tree}."
                : t.Tree == tree ? $"Its files are the ones the record names (tree {tree})." : $"Its tree here is {tree}, and the record says {t.Tree}: the record doesn't describe this commit, and nothing is run on it.");
        }

        // ---- The commands, each in its parts, and whether its program is here.
        var checks = Checks(record);
        Need("checks", checks.Any(c => c.Profile.Steps.Count > 0), checks.Any(c => c.Profile.Steps.Count > 0) ? $"The record names {checks.Sum(c => c.Profile.Steps.Count)} command(s) in {checks.Count} set(s) of checks." : "The record names no checks: there is nothing to run.");
        foreach (var (profile, cannot) in checks)
            for (var i = 0; i < profile.Steps.Count; i++)
            {
                var step = profile.Steps[i];
                var at = cannot[i] == null ? CheckRunner.Where(step.Executable) : null;
                if (cannot[i] == null && at == null) cannot[i] = $"\"{step.Executable}\" isn't found on the path here: install it, as the record's computer had it";
                commands.Add(new JsonObject
                {
                    ["checks"] = profile.Id, ["name"] = profile.Name, ["step"] = i + 1, ["command"] = EngineeringBoard.Line(step), ["executable"] = step.Executable, ["arguments"] = new JsonArray([.. step.Arguments.Select(a => (JsonNode)a)]),
                    ["foundAt"] = at, ["seconds"] = step.TimeoutSeconds, ["mustRunTests"] = step.Tests, ["canRun"] = cannot[i] == null, ["whyNot"] = cannot[i],
                });
                if (cannot[i] != null) Need("command", false, $"{profile.Name}, command {i + 1} ({EngineeringBoard.Line(step)}) can't be replayed: {cannot[i]}.");
            }
        if (commands.All(c => B(c!["canRun"]) == true) && commands.Count > 0) Need("commands", true, "Every command's program is found here.");
        Need("copy", true, "Each set of checks runs in a new copy of the commit's files, made by Git from the commit in a temporary folder with no .git folder. Your folder, your branches and work you haven't committed are not used and not changed. " + CheckAccess.Text);

        // ---- What no second go can show, said whatever happens.
        notReplayed.Add("What the checks printed isn't compared: it holds times and folder names that differ from one go to the next. The record keeps a digest of it, and the run keeps the text.");
        if ((record["reviews"] as JsonArray)?.Count > 0) notReplayed.Add("The reviews aren't made again: who read the result, and what they found, is as the record says.");
        if (record["acceptance"] != null) notReplayed.Add("Your examples aren't applied again: their evaluator is kept with the run, not in the record.");
        notReplayed.Add("The copies with a file broken on purpose, and the comparison with the commit the run started from, aren't made again: whether the tests notice a break, and which tests ran before, is as the record says.");
        if ((record["accepted"] as JsonArray)?.Count > 0) notReplayed.Add("What you accepted with a reason stays accepted for the reason you gave: a replay neither confirms nor withdraws it.");

        if (S(report["state"]) == Blocked) Untake(report, "the replay couldn't be made");
        if (!run || S(report["state"]) == Blocked) return report;

        // ---- The go itself: in a store of its own that is deleted afterwards, for a run that is no run.
        // A folder of the replay's own, new each time, inside the one it was given: that one may hold somebody's files, and is never deleted with what is in it.
        var parentMade = scratch != null && !Directory.Exists(scratch) && !File.Exists(scratch);
        var folder = Path.Combine(scratch ?? Path.GetTempPath(), "llamatree-replay-" + Guid.NewGuid().ToString("N")[..12]);
        var (headBefore, statusBefore) = (await GitAsync(repo, ct, "rev-parse", "HEAD"), await GitAsync(repo, ct, "status", "--porcelain"));
        try
        {
            Directory.CreateDirectory(folder);
            var store = new EngineeringStore(folder);
            var runner = new CheckRunner(store);
            var stand = new EngineeringRun { RunId = "replay-" + Guid.NewGuid().ToString("N")[..12], Goal = "A replay: not a run." };
            string? Digest(string? reference) => reference != null && store.ReadArtifact(stand.RunId, reference) is { } text ? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))) : null;
            foreach (var t in targets)
                foreach (var (profile, _) in checks.Where(c => c.Profile.Steps.Count > 0))
                {
                    // Nothing is looked into about where the tests take their code from, and nothing is held against another commit: one plain go.
                    var now = await runner.RunAsync(repo, stand, profile, t.Commit, baseline: null, ct, everyStep: false, origin: false);
                    // The go the record holds for these checks on this commit: the latest one that kept what each command did.
                    var then = (record["goes"] as JsonArray ?? []).Select(g => g!).LastOrDefault(g => S(g["checks"]) == profile.Id && S(g["commit"]) == t.Commit && g["steps"] is JsonArray);
                    var (matched, differed, could, notes) = (new JsonArray(), new JsonArray(), new JsonArray(), new JsonArray());
                    if (then == null) could.Add($"The record holds no go at these checks on commit {t.Commit} with what each command did: there is nothing to compare with.");
                    else
                    {
                        void Same(string what, string? was, string? isNow) { if (was == isNow) matched.Add($"{what}: {isNow ?? "nothing"}, as then"); else differed.Add($"{what}: {isNow ?? "nothing"} now, {was ?? "nothing"} in the record"); }
                        Same("The tree the commands ran on", S(then["tree"]), now.TreeId);
                        var was = then["steps"]!.AsArray();
                        for (var i = 0; i < Math.Max(was.Count, now.Steps?.Count ?? 0); i++)
                        {
                            var (a, b) = (i < was.Count ? was[i] : null, i < (now.Steps?.Count ?? 0) ? now.Steps![i] : null);
                            var name = $"Command {i + 1} ({EngineeringBoard.Clip(b?.Command ?? S(a?["command"]) ?? "", 80)})";
                            if (a == null || b == null) { differed.Add($"{name}: {(b == null ? "not reached now, and in the record" : "reached now, and not in the record")}"); continue; }
                            Same(name + ", whether it ran", B(a["ran"]) == true ? "ran" : "didn't run", b.Ran ? "ran" : "didn't run");
                            if (!b.Ran || B(a["ran"]) != true) continue;
                            Same(name + ", exit code", I(a["exitCode"])?.ToString(), b.ExitCode?.ToString());
                            if (S(a["outcome"]) != null) Same(name + ", what it came to", S(a["outcome"]), b.Outcome);
                            if (b.Tests || B(a["mustRunTests"]) == true)
                            {
                                static string? Counts(int? ran, int? passed, int? failed, int? skipped) => ran == null ? null : $"{ran} ran" + (passed != null ? $", {passed} passed" : "") + (failed != null ? $", {failed} failed" : "") + (skipped != null ? $", {skipped} skipped" : "");
                                Same(name + ", tests", Counts(I(a["tests"]), I(a["passed"]), I(a["failed"]), I(a["skipped"])), Counts(b.Executed, b.Passed, b.Failed, b.Skipped));
                                // By the digest that doesn't depend on the order the runner listed them in, where the record has one.
                                var listedNow = b.NamesRef != null ? store.ReadArtifact(stand.RunId, b.NamesRef) : null;
                                var (namesThen, namesNow) = S(a["namesInAnyOrder"]) is { } unordered ? (unordered, listedNow != null ? Unordered(listedNow) : null) : (S(a["names"]), Digest(b.NamesRef));
                                if (namesThen != null && namesNow != null && namesThen != namesNow && a["namesInAnyOrder"] == null)
                                    could.Add($"{name}, which tests by name: the list as written differs from the record's, and this record holds a digest of the list in the order its runner wrote it, so it can't be told whether more than the order differs.");
                                else if (namesThen != null && namesNow != null) { if (namesThen == namesNow) matched.Add($"{name}, which tests by name and what each came to: the same list as then"); else differed.Add($"{name}, which tests by name and what each came to: a different list from the record's (the record holds a digest of the names, not the names: which ones differ is in the run's own log)"); }
                                else if (namesThen != null || namesNow != null) could.Add($"{name}, which tests by name: {(namesThen == null ? "the record holds no list of names for it" : "this go gave no list of names")}, so that isn't compared.");
                                // Neither has one: how many ran is compared above, and the same number is not the same tests.
                                else could.Add($"{name}, which tests by name: neither the record nor this go has a list of names, so only how many ran is compared, and a test swapped for another isn't noticed.");
                            }
                        }
                        // Another computer is not something that couldn't be compared: everything above was, and this says what a difference there may come from.
                        if (S(then["machine"]) is { } machine && machine != RecordRedaction.Mark)
                        {
                            if (machine == CheckRunner.EnvironmentOf(profile)) matched.Add("The operating system and where each program is found: the same as then, as far as LlamaTree notes it");
                            else notes.Add("The operating system or where a program is found differs from the record's computer: a difference above may come from that, and not from the code.");
                        }
                    }
                    results.Add(new JsonObject
                    {
                        ["what"] = t.What, ["commit"] = t.Commit, ["checks"] = profile.Id, ["name"] = profile.Name, ["outcomeNow"] = now.Outcome, ["noteNow"] = now.Note, ["outcomeThen"] = S(then?["outcome"]),
                        ["matched"] = matched, ["differed"] = differed, ["couldNot"] = could, ["notes"] = notes,
                    });
                }
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                // The folder it was given, where the replay made that too: taken away again only when it is empty, and never with anything in it.
                if (parentMade && Directory.Exists(scratch) && !Directory.EnumerateFileSystemEntries(scratch!).Any()) Directory.Delete(scratch!, recursive: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { report["leftBehind"] = Directory.Exists(folder) ? folder : scratch; }
        }
        report["ran"] = true;
        var (differs, nots, matches) = (results.Sum(r => r!["differed"]!.AsArray().Count), results.Sum(r => r!["couldNot"]!.AsArray().Count), results.Sum(r => r!["matched"]!.AsArray().Count));
        // A full match is everything compared and nothing left out: one thing that couldn't be compared (a go the
        // record doesn't hold, a list of tests known only as it was written) makes it partly compared, whatever matched.
        report["state"] = differs > 0 ? Differed : matches == 0 || nots > 0 || results.Any(r => r!["outcomeThen"] == null) ? Partly : Matched;
        (report["matched"], report["differed"], report["couldNot"]) = (matches, differs, nots);
        if (differs > 0) Untake(report, "the replay differed from the record");
        // The person's folder is as it was: looked at, not taken on trust.
        var (headAfter, statusAfter) = (await GitAsync(repo, ct, "rev-parse", "HEAD"), await GitAsync(repo, ct, "status", "--porcelain"));
        report["untouched"] = headBefore == headAfter && statusBefore == statusAfter;
        return report;
    }

    /// <summary>Takes what the record said of taking the result out of the report again, and says why: nothing of it is passed on by a replay that didn't bear the record out.</summary>
    private static void Untake(JsonObject report, string why)
    {
        if (report["take"] == null) return;
        report.Remove("take");
        report["takeNotRepeated"] = $"What the record said of taking the result isn't repeated here: {why}.";
    }

    /// <summary>The report as a person reads it, the same whoever prints it.</summary>
    public static string Text(JsonObject report)
    {
        var text = new StringBuilder();
        var ran = B(report["ran"]) == true;
        text.Append($"Replay of a run's record{(ran ? "" : " (preview: nothing was run)")}\n");
        if (S(report["demo"]) is { } demo) text.Append(demo + "\n");
        text.Append($"Record: {S(report["recordFile"])}\nRepository: {S(report["repository"])}\n");
        if (report["recordSays"] is JsonObject says) text.Append($"The record says the result was: {S(says["text"])}. A replay doesn't change that either way.\n");
        WorkflowDisplay.Text(text, report["workflowHistory"]);
        if (report["workflowHistory"] is JsonObject history)
            ApplicationTests.AppEvidenceRecord.Text(text, history[ApplicationTests.AppEvidenceRecord.Member]);
        text.Append("\nWhat it needs\n");
        foreach (var n in report["prerequisites"]!.AsArray()) text.Append($"  [{(B(n!["ok"]) == true ? "ok" : "MISSING")}] {S(n["text"])}\n");
        if (report["commands"]!.AsArray() is { Count: > 0 } commands)
        {
            text.Append($"\nWhat {(ran ? "was" : "would be")} run, on {string.Join(" and on ", (report["targets"] as JsonArray ?? []).Select(t => $"{S(t!["what"])} ({S(t["commit"])})"))}\n");
            foreach (var c in commands)
                text.Append($"  {S(c!["name"])}, command {I(c["step"])}: {S(c["executable"])} {string.Join(' ', c["arguments"]!.AsArray().Select(a => S(a) is { } p && (p.Length == 0 || p.Any(char.IsWhiteSpace)) ? $"\"{p}\"" : S(a)))}".TrimEnd()
                    + $"\n      {(B(c["canRun"]) == true ? $"program: {S(c["foundAt"])}; stopped after {I(c["seconds"])} seconds{(B(c["mustRunTests"]) == true ? "; there to run tests" : "")}" : "can't be replayed: " + S(c["whyNot"]))}\n");
        }
        if (ran)
        {
            text.Append("\nCompared with the record\n");
            foreach (var r in report["results"]!.AsArray())
            {
                text.Append($"  {S(r!["name"])} on {S(r["what"])}: {S(r["outcomeNow"])} now{(S(r["outcomeThen"]) is { } then ? $"; the record's go came to {then}, which also rests on what isn't replayed (below)" : "")}\n");
                foreach (var (title, key) in new[] { ("matched", "matched"), ("DIFFERED", "differed"), ("couldn't be compared", "couldNot"), ("note", "notes") })
                    foreach (var line in r[key] as JsonArray ?? []) text.Append($"    {title}: {S(line)}\n");
            }
            text.Append($"\n{I(report["matched"])} matched, {I(report["differed"])} differed, {I(report["couldNot"])} couldn't be compared.\n");
            // What that comes to, in a sentence: a full match is said only when nothing differed and nothing was left out.
            text.Append(S(report["state"]) switch
            {
                Matched => "Everything compared matched the record.\n",
                Differed => "The replay DIFFERED from the record.\n",
                _ => I(report["couldNot"]) is > 0 and var n ? $"Partly compared: {n} thing{(n == 1 ? "" : "s")} couldn't be compared with the record, so this is not a full match.\n" : "Partly compared: the record holds nothing to compare some of this with, so this is not a full match.\n",
            });
            if (report["untouched"] is not null) text.Append(B(report["untouched"]) == true ? "Your folder is as it was: the same commit checked out, the same uncommitted work.\n" : "Your folder's checked-out commit or uncommitted work changed while this ran. The replay doesn't write there: something else did.\n");
            if (S(report["leftBehind"]) is { } left) text.Append($"The replay's own folder couldn't be deleted: {left}\n");
        }
        else if (S(report["state"]) == Blocked) text.Append("\nNothing was run: what is marked MISSING above stands in the way.\n");
        else text.Append("\nNothing was run. Add --run to run these commands and compare what they come to with the record.\n");
        if (report["notReplayed"]!.AsArray() is { Count: > 0 } not)
        {
            text.Append("\nWhat a replay doesn't show\n");
            foreach (var n in not) text.Append($"  - {S(n)}\n");
        }
        text.Append($"\n{S(report["separate"])}\n");
        if (report["take"] is JsonObject take)
            text.Append(S(take["recordSaid"]) is { } said
                ? $"Taking the result is a separate step, which a replay neither does nor offers. When the record was written it said the result could be taken with \"{said}\" on the branch the run started from, and: {S(take["then"])} {S(take["history"])}\n"
                : $"The record offered nothing to take when it was written: {S(take["withheld"])}\n");
        else if (S(report["takeNotRepeated"]) is { } not1) text.Append(not1 + "\n");
        return text.ToString();
    }
}
