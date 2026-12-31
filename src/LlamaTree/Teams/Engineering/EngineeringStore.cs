using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LlamaTree.Platform;
using LlamaTree.Sessions;

namespace LlamaTree.Teams.Engineering;

/// <summary>
/// Engineering runs on disk: one folder for each under the profile's data folder (engineering/&lt;run&gt;/), holding the
/// run whole (run.json: its tasks, attempts, what's still to be done and the answers already given) and what's too long
/// to keep in it (artifacts/). Nothing of the fixed workflows is kept here, and teams.json is never touched.
/// </summary>
/// <remarks>
/// Stricter than the app's other stores, which carry on when a file can't be written: here a save that fails is an
/// error, since a run acts on what it has saved (a session is started only once the intent to start it is on disk).
/// The file is replaced in one step and the one before it kept beside it (run.json.bak). A run saved by a newer
/// LlamaTree is left exactly as it is: not opened, and not saved over.
/// </remarks>
internal sealed partial class EngineeringStore(string dataFolder)
{
    public const string FolderName = "engineering", RunFile = "run.json", ArtifactFolder = "artifacts";

    /// <summary>The most one artifact holds; more is cut, and says so.</summary>
    public const int MaxArtifact = 1 << 20;

    /// <summary>The most a list of tests by name holds: far more than a log, since one cut short is no list at all, and a large suite must still be known by name.</summary>
    public const int MaxNames = 32 << 20;

    internal string DataFolder => dataFolder;
    private readonly string root = Path.Combine(dataFolder, FolderName);

    // The app's own ids only: a name from anywhere else could lead out of the folder.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex IdPattern();

    private string Folder(string runId) =>
        IdPattern().IsMatch(runId) ? Path.Combine(root, runId) : throw new ArgumentException($"\"{runId}\" isn't a run's id.", nameof(runId));

    public string PathOf(string runId) => Path.Combine(Folder(runId), RunFile);

    /// <summary>
    /// Keeps <paramref name="run"/>, replacing what was kept for it. Throws when it can't (<see cref="IOException"/>,
    /// <see cref="UnauthorizedAccessException"/>, or <see cref="InvalidOperationException"/> for a run a newer LlamaTree
    /// saved): whoever asked must not go on as though it were kept.
    /// </summary>
    public void Save(EngineeringRun run)
    {
        var path = PathOf(run.RunId);
        if (Newer(path) is { } theirs)
            throw new InvalidOperationException($"This run was saved by a newer LlamaTree (format {theirs}; this one writes {EngineeringRun.CurrentSchema}), so it's left as it is.");
        if ((Beyond(path) ?? (Whole(path) ? null : Beyond(JsonFile.BackupPath(path)))) is { } beyond)
            throw new InvalidOperationException($"This run was saved by a newer LlamaTree ({beyond}), so it's left as it is.");
        MakeFolder(Path.GetDirectoryName(path)!);
        // The first time a run kept in an earlier format is written in this one, the file as that LlamaTree left it is
        // put beside it (run.v2.json), once and never written again: going back to that LlamaTree means putting it back.
        if (Format(path) is { } was && was < EngineeringRun.CurrentSchema && Path.Combine(Path.GetDirectoryName(path)!, $"run.v{was}.json") is var aside && !File.Exists(aside))
            File.Copy(path, aside);
        run.SchemaVersion = EngineeringRun.CurrentSchema;
        JsonFile.Write(path, JsonSerializer.Serialize(run, EngineeringRun.Json));
    }

    // A saved approval can be reused only by the journal entry with that exact fingerprint.
    // Saving it first leaves at worst an inert file if reservation fails or the host is lost.
    private string OrderPath(string parent, string intent) => Guid.TryParseExact(intent, "N", out _)
        ? Path.Combine(Folder(parent), "repairs", intent + ".json") : throw new ArgumentException("Unknown repair id.");

    internal void KeepOrder(PullRequests.RepairOrder order)
    {
        var path = OrderPath(order.Intent.ParentRunId, order.Intent.IntentId);
        MakeFolder(Path.GetDirectoryName(path)!);
        JsonFile.Write(path, JsonSerializer.Serialize(order, EngineeringRun.Json));
    }

    internal PullRequests.RepairOrder OrderOf(PullRequests.RepairIntent intent)
    {
        var order = JsonFile.Read<PullRequests.RepairOrder>(OrderPath(intent.ParentRunId, intent.IntentId), EngineeringRun.Json);
        if (order == null || order.Intent.Fingerprint != (intent with { Outcome = PullRequests.RepairOutcome.Reserved, Superseded = null }).Fingerprint ||
            !order.Matches(intent)) throw new ArgumentException("The saved repair approval is missing or different. Nothing was started.");
        return order;
    }

    // A lease can expire during a disk write. Install a new child only if no run already owns the name.
    internal void CreateRepair(EngineeringRun run)
    {
        var path = PathOf(run.RunId);
        if (File.Exists(JsonFile.BackupPath(path))) throw new ArgumentException("The reserved child already has a saved copy.");
        MakeFolder(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, run, EngineeringRun.Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    /// <summary>As <see cref="Save"/>, for a coordinator.</summary>
    public Task SaveAsync(EngineeringRun run)
    {
        Save(run);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Every run that can be opened, and for each that can't, why (in words for the person). One a newer LlamaTree saved
    /// is left untouched; one that can't be parsed is set aside and the copy before it used, as for the app's other files.
    /// What was under way when LlamaTree closed is as it was saved: send each run <see cref="Restarted"/> before anything else.
    /// </summary>
    public (List<EngineeringRun> Runs, List<string> Problems) Load()
    {
        var (runs, problems) = (new List<EngineeringRun>(), new List<string>());
        if (!Directory.Exists(root)) return (runs, problems);
        foreach (var folder in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
        {
            var id = Path.GetFileName(folder);
            var path = Path.Combine(folder, RunFile);
            try
            {
                if (!IdPattern().IsMatch(id) || !(File.Exists(path) || File.Exists(JsonFile.BackupPath(path)))) continue;
                if (Newer(path) is { } theirs)
                {
                    problems.Add($"The engineering run {id} was saved by a newer LlamaTree (format {theirs}), so it isn't shown here. It's kept as it is.");
                    continue;
                }
                if ((Beyond(path) ?? (Whole(path) ? null : Beyond(JsonFile.BackupPath(path)))) is { } beyond)
                {
                    problems.Add($"The engineering run {id} was saved by a newer LlamaTree ({beyond}), so it isn't shown here. It's kept as it is.");
                    continue;
                }
                var run = JsonFile.Read<EngineeringRun>(path, EngineeringRun.Json);
                if (run == null) continue;
                if (run.SchemaVersion > EngineeringRun.CurrentSchema || run.RunId != id)
                {
                    // Came from the backup, after the file itself was set aside: not this version's to use either.
                    problems.Add($"The engineering run {id} couldn't be read, and its earlier copy isn't one this LlamaTree can use.");
                    continue;
                }
                foreach (var e in run.Evidence) CheckPolicy.Blank(e);
                Upgrade(run);
                Unnoted(run, path);
                // What the latest go at landing is called is said by the rules as they are now, not as it was kept (in memory, as
                // the rest). The goes before it are history, and stay as they were kept; nothing is made up for any of them.
                // And nothing in it is still said to be shown by the examples that isn't, by what is kept of applying them, as that is read now.
                if (run.Applications != null) run.ApplicationChecks = new ApplicationTests.ApplicationChecks(this, run);
                EngineeringBehaviour.Opened(run);
                EngineeringCombined.Sync(run, opened: true);
                runs.Add(run);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                problems.Add($"The engineering run {id} couldn't be read: {ex.Message}");
            }
        }
        return (runs, problems);
    }

    /// <summary>
    /// Marks a run kept in an earlier format as one, in memory only (it is written in this format the next time it
    /// changes): what it never noted stays unknown. Its passes, and the checks as it tried them on the starting
    /// commit, say they were given by the rules of before, since nothing in it says which; nothing that was settled is settled again, and nothing is promoted. Doing it twice
    /// changes nothing more.
    /// </summary>
    internal static void Upgrade(EngineeringRun run)
    {
        if (run.SchemaVersion >= EngineeringRun.CurrentSchema) return;
        run.UpgradedFrom ??= run.SchemaVersion;
        // Format 3 is the first to say which rules judged a result: read from an older file, the number is this
        // LlamaTree's own default, which would be a claim nobody made.
        if (run.SchemaVersion < 3) foreach (var e in run.Evidence) e.PolicyVersion = 1;
        // The same for the checks as tried on the starting commit: what they read of the tests there was read by the
        // rules of before. It is kept as it is, and marked; a run that isn't over tries them again (EngineeringDispatch).
        if (run.SchemaVersion < 3) foreach (var p in run.Preflight?.Checks ?? []) p.PolicyVersion = 1;
        // Format 4 adds the requests between tasks and the choice to keep reviews independent. A run kept before has
        // none of the first and never made the second: an empty list and "no", which is how it was run.
        if (run.SchemaVersion < 4) (run.Decisions, run.Limits.IndependentReview) = ([], false);
        // And what each session used is kept reading by reading. What an older run counted stands as it was counted,
        // with the totals it was last read at to measure the next reading from; which conversation that was, and
        // which reading, it never noted. What it never noted at all (each go at the checks, the waits) stays empty:
        // unknown, and shown as unknown.
        if (run.SchemaVersion < 4 && run.Usage is { } used)
        {
            run.Ledger =
            [
                .. used.Select(u => new SessionUsage
                {
                    Session = u.Session, Role = u.Role, Agent = u.Agent, Lead = u.Lead, Used = new(u.Sent, u.Cached, u.Written), Seen = new(u.SeenSent, u.SeenCached, u.SeenWritten),
                    // The lead's conversation was there before the run: what it stood at then, as near as what was kept tells it.
                    Offset = u.Lead ? new TokenUse(u.SeenSent, u.SeenCached, u.SeenWritten) - new TokenUse(u.Sent, u.Cached, u.Written) : null,
                    Conversations = 1, At = u.At,
                }),
            ];
            run.Usage = null;
        }
    }

    /// <summary>
    /// Which rules read a result, or the checks as tried on the starting commit, is known only where the file says:
    /// one that doesn't (whatever format the file says it is: a build of format 3 kept the checks on the starting
    /// commit without it) would otherwise be given this LlamaTree's own number by default, a claim nobody made. It
    /// is marked as read by the rules of before (1), as an older format's are: kept as it is, never promoted, and a
    /// run that isn't over tries the starting commit again. Where the file can't be read a second time to see, or
    /// doesn't hold what the run does, all of them are marked so: unknown is not current.
    /// </summary>
    internal static void Unnoted(EngineeringRun run, string path)
    {
        var checks = run.Preflight?.Checks ?? [];
        if (run.Evidence.Count == 0 && checks.Count == 0) return;
        (bool[]? Evidence, bool[]? Checks) Said(string file)
        {
            try
            {
                if (!File.Exists(file)) return (null, null);
                using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
                static bool Has(JsonElement e) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("policyVersion", out var v) && v.ValueKind == JsonValueKind.Number;
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("runId", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != run.RunId) return (null, null);
                var evidence = root.TryGetProperty("evidence", out var e) && e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Select(Has).ToArray() : [];
                var tried = root.TryGetProperty("preflight", out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("checks", out var c) && c.ValueKind == JsonValueKind.Array ? c.EnumerateArray().Select(Has).ToArray() : [];
                return evidence.Length == run.Evidence.Count && tried.Length == checks.Count ? (evidence, tried) : (null, null);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return (null, null); }
        }
        var said = Said(path);
        if (said.Evidence == null) said = Said(JsonFile.BackupPath(path));
        for (var i = 0; i < run.Evidence.Count; i++) if (said.Evidence?[i] != true) run.Evidence[i].PolicyVersion = 1;
        for (var i = 0; i < checks.Count; i++) if (said.Checks?[i] != true) checks[i].PolicyVersion = 1;
    }

    /// <summary>The format of the run kept at <paramref name="path"/>, when it's newer than this LlamaTree writes; else null (also when there's no file, or it can't be parsed).</summary>
    private static int? Newer(string path) => Format(path) is { } n && n > EngineeringRun.CurrentSchema ? n : null;

    /// <summary>
    /// What in the run kept at <paramref name="path"/> is of a version this LlamaTree doesn't have, though the file's
    /// format is one it reads: its references (<see cref="RunReferences.CurrentVersion"/>), or the rules a result in it
    /// was judged by (<see cref="CheckPolicy.Version"/>). Such a run is neither opened nor written over: read as this
    /// version's, what it says would be taken for something else, and saved again, what this one doesn't know would be lost.
    /// Null when there is nothing of the kind (also when there's no file, or it can't be parsed). Asked of the run's
    /// file, and of the copy before it only where the copy is what would be read (<see cref="Whole"/>: the file is
    /// gone or is not JSON): a copy that is beyond keeps nobody from a file that can be read.
    /// </summary>
    private static string? Beyond(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            static int? Number(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
            static int Rules(JsonElement of, string list) =>
                of.ValueKind == JsonValueKind.Object && of.TryGetProperty(list, out var items) && items.ValueKind == JsonValueKind.Array ? items.EnumerateArray().Select(i => Number(i, "policyVersion") ?? 0).DefaultIfEmpty(0).Max() : 0;
            // The same for the rules a result was judged by: "99" would read as the rules of before, and 99.0 as a file that can't be parsed.
            static bool Unread(JsonElement of, string list) =>
                of.ValueKind == JsonValueKind.Object && of.TryGetProperty(list, out var items) && items.ValueKind == JsonValueKind.Array
                && items.EnumerateArray().Any(i => i.ValueKind == JsonValueKind.Object && i.TryGetProperty("policyVersion", out var v) && v.ValueKind != JsonValueKind.Null && (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out _)));
            if (Unread(root, "evidence") || root.TryGetProperty("preflight", out var tried) && Unread(tried, "checks"))
                return "a result in it says which rules it was judged by in a way this one doesn't read";
            // A version said any other way than as a whole number ("3", 3.0) is not one this LlamaTree reads: never read past as though unsaid.
            if (root.TryGetProperty("references", out var references) && references.ValueKind == JsonValueKind.Object && references.TryGetProperty("version", out var said) && said.ValueKind != JsonValueKind.Null
                && (said.ValueKind != JsonValueKind.Number || !said.TryGetInt32(out _)))
                return "its references to a pull request and to tests of the running application say their version in a way this one doesn't read";
            if (root.TryGetProperty("references", out references) && Number(references, "version") is { } version && version > RunReferences.CurrentVersion)
                return $"its references to a pull request and to tests of the running application are version {version}; this one reads up to {RunReferences.CurrentVersion}";
            var rules = Math.Max(Rules(root, "evidence"), root.TryGetProperty("preflight", out var preflight) ? Rules(preflight, "checks") : 0);
            return rules > CheckPolicy.Version ? $"a result in it was judged by the rules numbered {rules}; this one has up to {CheckPolicy.Version}" : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether the file at <paramref name="path"/> is there and is one JSON object: what is read as the run, and not passed over for the copy before it.</summary>
    private static bool Whole(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The format the file at <paramref name="path"/> says it is in; null when there's no file, it can't be parsed, or it doesn't say.</summary>
    private static int? Format(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("schemaVersion", out var v) && v.TryGetInt32(out var n) ? n : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the run's record beside the run (record.json and record.md), replacing an earlier one, and gives the readable one's path.</summary>
    /// <param name="shared">The copy made to give to someone else (<see cref="RecordRedaction.Shared"/>): written beside the full one under a name of its own (record.shared.json and record.shared.md), which it never replaces.</param>
    public string WriteRecord(string runId, string json, string text, bool shared = false)
    {
        MakeFolder(Folder(runId));
        var name = shared ? "record.shared" : "record";
        File.WriteAllText(Path.Combine(Folder(runId), name + ".json"), json, new UTF8Encoding(false));
        var readable = Path.Combine(Folder(runId), name + ".md");
        File.WriteAllText(readable, text, new UTF8Encoding(false));
        return readable;
    }

    // ---------------------------------------------------------------- artifacts

    /// <summary>
    /// Keeps <paramref name="text"/> (a check's output, a diff) for a run and gives the id to read it by. It's written
    /// whole before it has a name anyone could know: put the id in the run only after this returns.
    /// </summary>
    public string WriteArtifact(string runId, string text, int max = MaxArtifact)
    {
        var folder = Path.Combine(Folder(runId), ArtifactFolder);
        MakeFolder(folder);
        var id = Guid.NewGuid().ToString("N");
        // The same text on every machine, whatever its culture groups thousands with: EngineeringLogs.CutNote knows a log as cut by this line.
        if (text.Length > max) text = text[..max] + string.Create(System.Globalization.CultureInfo.InvariantCulture, $"\n[cut here: the first {max:N0} characters of {text.Length:N0}]\n");
        var temp = Path.Combine(folder, id + ".tmp");
        using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            file.Write(Encoding.UTF8.GetBytes(text));
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, Path.Combine(folder, id + ".txt"));
        return id;
    }

    /// <summary>An artifact's text, or null when this run has none by that id.</summary>
    public string? ReadArtifact(string runId, string artifactId)
    {
        if (!IdPattern().IsMatch(artifactId)) return null;
        var path = Path.Combine(Folder(runId), ArtifactFolder, artifactId + ".txt");
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
    }

    /// <summary>The folder, made if it isn't there: on macOS and Linux for this account only, as it may hold what a repository's checks print.</summary>
    private static void MakeFolder(string folder)
    {
        if (Directory.Exists(folder)) return;
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
        else Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
