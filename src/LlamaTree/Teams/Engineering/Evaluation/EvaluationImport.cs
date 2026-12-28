using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering.Evaluation;

/// <summary>What was read from files of rows: the rows, and everything that couldn't be read, said and not dropped.</summary>
internal sealed record ImportedRows(IReadOnlyList<EvaluationRow> Rows, IReadOnlyList<string> Problems);

/// <summary>What a run's record says of the things a row holds. Each is null where the record doesn't say.</summary>
internal sealed record RecordFacts(string Ready, double? ElapsedSeconds, int? HumanInterventions, decimal? Spend, string? SpendUnit, IReadOnlyList<string> Notes);

/// <summary>
/// Reads results for the comparison from files: rows from any tool, as JSON or CSV (the fields of
/// <see cref="EvaluationRow.Fields"/>; docs/evaluation.md describes them), and LlamaTree's own record of a run
/// (<see cref="EngineeringRecord"/>), which a row names in its "record" field. A record can't know the scenario, the
/// arm or what a grader said, so the row gives those and the record fills in what the row leaves out. Nothing is
/// guessed: a field that is absent or empty is unknown, and a nought that is written is a nought.
/// </summary>
internal static class EvaluationImport
{
    public const int Format = 1;

    /// <summary>Reads a file of rows by its ending (.csv, else JSON), with the records its rows name beside it.</summary>
    public static ImportedRows ReadFile(string path)
    {
        string? Record(string name)
        {
            try { return File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
        }
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new([], [$"{path}: it couldn't be read ({ex.Message})."]); }
        return path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? ReadCsv(text, path, Record) : ReadJson(text, path, Record);
    }

    /// <summary>Rows from JSON: an array of rows, or an object with "rows".</summary>
    /// <param name="record">The text of a record a row names, or null when it isn't there.</param>
    public static ImportedRows ReadJson(string text, string source, Func<string, string?>? record = null)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(text); }
        catch (JsonException ex) { return new([], [$"{source}: it isn't JSON ({ex.Message})."]); }
        if (root is JsonObject run && run["madeBy"] != null && run["rows"] == null)
            return new([], [$"{source}: this is a run's record, not rows. A record doesn't know the scenario, the arm or what the grader said: name it in a row's \"record\" field, with those."]);
        if (root is JsonObject file && file["format"] is { } format && EvaluationRow.Num(format) != Format)
            return new([], [$"{source}: its format is {format.ToJsonString()}, and this reads format {Format}."]);
        if ((root is JsonObject o ? o["rows"] : root) is not JsonArray rows) return new([], [$"{source}: it holds no rows (an array, or an object with \"rows\")."]);
        var (read, problems) = (new List<EvaluationRow>(), new List<string>());
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i] is not JsonObject row) { problems.Add($"{source}, row {i + 1}: it isn't an object, and isn't counted."); continue; }
            var fields = new Dictionary<string, string?>();
            foreach (var (name, value) in row)
                fields[name] = value == null ? null : value.GetValueKind() is JsonValueKind.String ? value.GetValue<string>() : value.GetValueKind() is JsonValueKind.Number ? value.ToJsonString() : "\u0000" + value.ToJsonString();
            Row(fields, $"{source}, row {i + 1}", source, record, read, problems);
        }
        return new(read, problems);
    }

    /// <summary>Rows from CSV: a first line of field names, then a line for each row. An empty cell is a value that isn't known.</summary>
    public static ImportedRows ReadCsv(string text, string source, Func<string, string?>? record = null)
    {
        var lines = Csv(text);
        if (lines.Count == 0) return new([], [$"{source}: it is empty."]);
        var names = lines[0].Select(n => n.Trim()).ToList();
        var (read, problems) = (new List<EvaluationRow>(), new List<string>());
        for (var i = 1; i < lines.Count; i++)
        {
            if (lines[i].Count > names.Count) { problems.Add($"{source}, line {i + 1}: it has {lines[i].Count} cells under {names.Count} names, and isn't counted."); continue; }
            var fields = new Dictionary<string, string?>();
            for (var c = 0; c < names.Count; c++) fields[names[c]] = c < lines[i].Count && lines[i][c].Length > 0 ? lines[i][c] : null;
            Row(fields, $"{source}, line {i + 1}", source, record, read, problems);
        }
        return new(read, problems);
    }

    /// <summary>One row from its fields as text. It is added to the rows, or what is wrong with it to the problems: never neither.</summary>
    private static void Row(Dictionary<string, string?> fields, string where, string source, Func<string, string?>? record, List<EvaluationRow> rows, List<string> problems)
    {
        // A field this doesn't know is said: a cost under another name would otherwise be read as a cost nobody measured, without a word.
        foreach (var name in fields.Keys.Where(n => !EvaluationRow.Fields.Contains(n) && n != "source"))
            problems.Add($"{where}: \"{name}\" isn't a field of a row and wasn't read (the fields are {string.Join(", ", EvaluationRow.Fields)}).");
        string? wrong = null;
        string? Text(string name) => fields.GetValueOrDefault(name) is { } v ? v.StartsWith('\u0000') ? Wrong(name, v[1..]) : v.Trim() is { Length: > 0 } t ? t : null : null;
        string? Wrong(string name, string value) { wrong ??= $"its {name} is {value}, which isn't a value this reads"; return null; }
        decimal? Number(string name)
        {
            if (Text(name) is not { } v) return null;
            if (decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return n;
            Wrong(name, $"\"{v}\"");
            return null;
        }
        int? Whole(string name)
        {
            if (Number(name) is not { } n) return null;
            if (n == decimal.Truncate(n) && Math.Abs(n) < int.MaxValue) return (int)n;
            Wrong(name, EvaluationRow.Number(n) + ", not a whole number");
            return null;
        }

        var row = new EvaluationRow(Text("scenario") ?? "", Text("arm") ?? "", Text("kind") ?? "", Text("ready"), Text("graded"), Text("tool"), Text("attempt"),
            (double?)Number("elapsedSeconds"), Whole("humanInterventions"), Number("spend"), Text("spendUnit"), Text("excluded"), Text("note"), source);
        if (wrong != null) { problems.Add($"{where}: the row {row.Name} isn't counted: {wrong}."); return; }
        if (Text("record") is { } path)
        {
            JsonNode? kept = null;
            try { kept = record?.Invoke(path) is { } text ? JsonNode.Parse(text) : null; }
            catch (JsonException) { }
            if (kept is not JsonObject) { problems.Add($"{where}: the row {row.Name} isn't counted: its record \"{path}\" couldn't be read."); return; }
            var facts = FromRecord(kept);
            if (row.Ready != null && row.Ready != facts.Ready) problems.Add($"{where}: the row {row.Name} says \"{row.Ready}\" and its record says \"{facts.Ready}\"; the row's was kept.");
            // The row's own values stand; the record gives what the row leaves out, and what the record doesn't say stays unknown.
            var spend = row.Spend != null ? (row.Spend, row.SpendUnit) : (facts.Spend, facts.SpendUnit);
            row = row with
            {
                Ready = row.Ready ?? facts.Ready, ElapsedSeconds = row.ElapsedSeconds ?? facts.ElapsedSeconds, HumanInterventions = row.HumanInterventions ?? facts.HumanInterventions,
                Spend = spend.Item1, SpendUnit = spend.Item2, Note = string.Join(" ", new[] { row.Note }.Concat(facts.Notes).Where(n => n is { Length: > 0 })) is { Length: > 0 } note ? note : null,
            };
        }
        if (row.Problem() is { } problem) problems.Add($"{where}: the row {row.Name} isn't counted: {problem}.");
        else rows.Add(row);
    }

    /// <summary>
    /// What a run's record (record.json, <see cref="EngineeringRecord.Build"/>) says for a row. Ready is what
    /// LlamaTree itself said of the result: "verified" is ready, and "checks passed" where the record says its
    /// checks did pass by the rules as they are and the examples the person gave aren't contradicted on it. The same
    /// label over a pass by earlier rules, over no checks at all, or over contradicted examples is not ready, and the
    /// row says which. A result the person accepted as it is, and a run with no result, are not. The time is the run's minutes, the person's part is the
    /// decisions they made, and the spend is the tokens its sessions used, only when every session is counted.
    /// </summary>
    public static RecordFacts FromRecord(JsonNode record)
    {
        var notes = new List<string>();
        static double? Num(JsonNode? n) => EvaluationRow.Num(n);
        static string? Str(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
        if (Num(record["format"]) is { } format && format > EngineeringRecord.Format) notes.Add($"Its record is of format {EvaluationRow.Number(format)}, later than the format {EngineeringRecord.Format} this reads.");

        string ready;
        if (record["decision"] is JsonObject decision)
        {
            var label = Str(decision["label"]);
            // "Checks passed" is the label of several things. Only a pass by the rules as they are, with nothing the
            // person gave as an example contradicted, counts as ready; what the record doesn't say isn't taken for it.
            var (checks, behaviour) = (Str(decision["checks"]), Str(decision["behaviour"]));
            var notPassed = label != ResultLabel.ChecksPassed ? null
                : behaviour == OriginState.Contradicted ? "the examples given for the run are contradicted on the result"
                : checks == CheckFact.Passed ? null
                : checks == CheckFact.EarlierRules ? "its checks passed by the rules of an earlier LlamaTree, and what that pass rests on isn't known"
                : checks == CheckFact.None ? "no checks were agreed, so nothing passed"
                : $"its record doesn't say its checks passed ({checks ?? "nothing said"})";
            ready = label == ResultLabel.Verified || (label == ResultLabel.ChecksPassed && notPassed == null) ? ReadyDecision.Ready : ReadyDecision.NotReady;
            notes.Add(label switch
            {
                ResultLabel.Verified => "LlamaTree said: verified.",
                ResultLabel.ChecksPassed when notPassed != null => $"Not counted as ready: {notPassed}. LlamaTree called it: {Str(decision["text"])}",
                ResultLabel.ChecksPassed => $"LlamaTree said the checks passed, short of verified: {Str(decision["text"])}",
                ResultLabel.Accepted => "The person accepted the result as it is; LlamaTree didn't say it was ready.",
                _ => $"The run had no result to speak of when its record was written ({Str(record["status"]) ?? "status unknown"}).",
            });
        }
        else
        {
            // A record from before the decision was carried says only whether the run was verified.
            ready = record["verified"] is JsonValue v && v.GetValueKind() == JsonValueKind.True ? ReadyDecision.Ready : ReadyDecision.NotReady;
            notes.Add("Its record carries no decision, only whether the run was verified.");
        }

        var numbers = record["numbers"] as JsonObject;
        if (numbers == null) notes.Add("Its record has no numbers: time, the person's part and spend are unknown.");
        var minutes = Num(numbers?["minutes"]);
        var decisions = Num(numbers?["yourDecisions"]);
        decimal? spend = null;
        if (numbers != null)
        {
            if (numbers["tokens"] is not JsonObject tokens) notes.Add("No session's use was counted: spend unknown.");
            else if (Num(tokens["total"]) is not { } total) notes.Add("Its record gives no total of tokens: spend unknown.");
            else if (Num(tokens["notCounted"]) != 0)
                notes.Add($"{(Num(tokens["notCounted"]) is { } n ? EvaluationRow.Number(n) : "An unknown number of")} of its sessions aren't counted, so the {EvaluationRow.Number(total)} tokens that are counted are less than the run used: spend unknown.");
            else
            {
                spend = (decimal)total;
                if (Num(tokens["estimatedMore"]) is > 0 and var more) notes.Add($"An estimated {EvaluationRow.Number(more)} tokens more aren't in its spend.");
            }
            foreach (var cannot in numbers["cannotTell"] as JsonArray ?? []) if (Str(cannot) is { } c) notes.Add(c);
        }
        return new RecordFacts(ready, minutes * 60, decisions is { } d ? (int)d : null, spend, spend != null ? "tokens" : null, notes);
    }

    /// <summary>The lines of a CSV text, each as its cells: commas between cells, and quotes around a cell that holds a comma, a quote (doubled) or a line break.</summary>
    internal static List<List<string>> Csv(string text)
    {
        var (lines, line, cell, quoted, any) = (new List<List<string>>(), new List<string>(), new StringBuilder(), false, false);
        void EndCell() { line.Add(cell.ToString()); cell.Clear(); }
        void EndLine() { EndCell(); if (any) lines.Add(line); (line, any) = ([], false); }
        text = text.TrimStart('\uFEFF');
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"') (quoted, any) = (true, true);
            else if (c == ',') { EndCell(); any = true; }
            else if (c == '\n') EndLine();
            else if (c != '\r') { cell.Append(c); any |= !char.IsWhiteSpace(c); }
        }
        EndLine();
        return lines;
    }
}
