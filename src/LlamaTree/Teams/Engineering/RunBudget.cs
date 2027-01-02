using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering;

/// <summary>What was in hand when a run's budget was reached, and where it is kept.</summary>
internal sealed class BudgetKept
{
    public string AttemptId { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Role { get; set; }
    /// <summary>What its folder held when it was stopped, as a commit kept under the run's own references; null when there was nothing to keep, or it couldn't be read.</summary>
    public string? Commit { get; set; }
    /// <summary>The reference that commit is kept under (<see cref="CandidateBuilder.RefOf"/>).</summary>
    public string? Ref { get; set; }
    public string? Folder { get; set; }
    /// <summary>What became of it, in words.</summary>
    public string Note { get; set; } = "";
}

/// <summary>
/// One time a run reached its budget: when, which budget, what was counted, and what was in hand then. Neither a
/// failure nor a pass: no new work is given out, and it is the person's to raise the budget and carry on, to accept
/// what there is or to stop. (Format 4.)
/// </summary>
internal sealed class BudgetStop
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    /// <summary><see cref="RunBudget.Tokens"/> or <see cref="RunBudget.Minutes"/>.</summary>
    public string Kind { get; set; } = "";
    public string Why { get; set; } = "";
    public List<BudgetKept> Recoverable { get; set; } = [];
    /// <summary>When the person raised the budget and the run went on; null while it is stopped.</summary>
    public DateTime? RaisedAt { get; set; }
    /// <summary>What it was raised to, in words.</summary>
    public string? RaisedTo { get; set; }
}

/// <summary>What a decision to raise the budget was made on: the stop as it was shown. A stop since raised, or another, isn't it.</summary>
internal sealed record BudgetBinding(string RunId, string StopId)
{
    public static BudgetBinding? Read(JsonElement msg) =>
        msg.ValueKind == JsonValueKind.Object && msg.TryGetProperty("seenBudget", out var seen) && seen.ValueKind == JsonValueKind.Object
        && seen.TryGetProperty("run", out var run) && run.ValueKind == JsonValueKind.String && seen.TryGetProperty("stop", out var stop) && stop.ValueKind == JsonValueKind.String
            ? new BudgetBinding(run.GetString()!, stop.GetString()!) : null;
}

/// <summary>
/// A run's budget, chosen when it starts and optional: tokens, as the usage ledger counts them from the agents' own
/// transcripts, and minutes by the clock since the run began. What can't be counted is said beside it and is never
/// taken for nothing: a session whose agent doesn't say what it used is outside the token budget, and a run none of
/// whose sessions is counted can't reach one. The rule is here, in one place; <see cref="EngineeringScheduler"/> asks
/// it after every change and stops giving work out when it says the budget is reached.
/// </summary>
internal static class RunBudget
{
    public const string Tokens = "tokens", Minutes = "minutes";
    public const long MinTokens = 1000, MaxTokens = 100_000_000_000;
    public const int MinMinutes = 1, MaxMinutes = 7 * 24 * 60;

    private static string N(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The stop in force: the run reached its budget and the person hasn't raised it. Null otherwise.</summary>
    public static BudgetStop? Stopped(EngineeringRun run) => run.BudgetStops.LastOrDefault() is { RaisedAt: null } stop ? stop : null;

    /// <summary>What the ledger counts for the run: the tokens of the sessions it knows, how many those are, and how many took part that it can't count.</summary>
    public static (long? Total, int Counted, int NotCounted) Counted(EngineeringRun run)
    {
        var report = UsageLedger.Report(run.Ledger, run.Attempts.Where(a => a.WorkerId != EngineeringScheduler.Host && a.SessionId != null).Select(a => a.SessionId!).Distinct());
        return (report.Actual?.Total, report.Counted, report.Missing.Count);
    }

    /// <summary>What is outside the token budget, in a sentence; null when every session that took part is counted.</summary>
    public static string? Outside(EngineeringRun run)
    {
        var (total, _, missing) = Counted(run);
        if (total == null) return missing == 0 ? "No session has been counted yet: what was used so far is unknown, not nothing."
            : $"None of the sessions is counted ({missing} took part, whose agents don't say what they use): what they used is unknown, not nothing, and this budget can't be reached by what can't be counted.";
        return missing == 0 ? null : $"{missing} session{(missing == 1 ? " is" : "s are")} outside what can be counted (the agent doesn't say what it uses): what {(missing == 1 ? "it" : "they")} used is unknown, not nothing, and isn't in the count this budget is held against.";
    }

    /// <summary>Which budget <paramref name="run"/> has reached at <paramref name="now"/>, and why in words; null while it is within both, or has none.</summary>
    public static (string Kind, string Why)? Reached(EngineeringRun run, DateTime now)
    {
        if (run.Limits.TokenBudget is { } tokens && Counted(run) is { Total: { } used } && used >= tokens)
            return (Tokens, $"The run's token budget is {N(tokens)}, and {N(used)} are counted.{(Outside(run) is { } outside ? " " + outside : "")}");
        if (run.Limits.BudgetMinutes is { } minutes && run.StartedAt is { } began && now - began >= TimeSpan.FromMinutes(minutes))
            return (Minutes, $"The run's time budget is {minutes} minute{(minutes == 1 ? "" : "s")} by the clock from when it began, and {Math.Floor((now - began).TotalMinutes).ToString("0", CultureInfo.InvariantCulture)} have gone by.");
        return null;
    }

    /// <summary>What a time budget counts, said wherever one is shown: all the time since the run began, the time it waits for the person included.</summary>
    public const string ClockCounts = "The time budget is by the clock from when the run began: the time the run waits for you (a question, a decision, a pause) counts as much as the time it works.";

    /// <summary>What a token budget is held against and how often that is looked at, said wherever one is shown: it is read, not metered, so it can be passed between two readings.</summary>
    public const string TokensRead = "The token budget is held against what LlamaTree last read of what each agent writes down of its own conversation: read again about once a minute while the run has work under way, when work is handed in and when the run ends. A session can go past it by what it uses between two readings.";

    /// <summary>The budget as the limits have it, in words; null when the run has none.</summary>
    public static string? Words(EngineeringLimits limits) => (limits.TokenBudget, limits.BudgetMinutes) switch
    {
        (null, null) => null,
        ({ } t, null) => $"{N(t)} tokens",
        (null, { } m) => $"{m} minute{(m == 1 ? "" : "s")}",
        ({ } t, { } m) => $"{N(t)} tokens and {m} minute{(m == 1 ? "" : "s")}",
    };

    /// <summary>
    /// The budget for the window, the lead's tool and the record, from the run alone: what was chosen, what is
    /// counted and what is outside the count, whether it is reached, what was in hand then and where it is kept, and
    /// each time it was reached before. Null for a run with no budget that never had one.
    /// </summary>
    public static JsonObject? Json(EngineeringRun run)
    {
        if (run.Limits.TokenBudget == null && run.Limits.BudgetMinutes == null && run.BudgetStops.Count == 0) return null;
        var (total, counted, missing) = Counted(run);
        var stop = Stopped(run);
        return new JsonObject
        {
            ["state"] = stop != null ? "reached" : "within", ["text"] = Text(run),
            ["tokens"] = run.Limits.TokenBudget, ["minutes"] = run.Limits.BudgetMinutes,
            ["tokensCounted"] = total, ["sessionsCounted"] = counted, ["sessionsNotCounted"] = missing, ["outsideTheCount"] = run.Limits.TokenBudget != null ? Outside(run) : null,
            ["stop"] = stop == null ? null : Of(run, stop),
            ["stops"] = new JsonArray([.. run.BudgetStops.Select(s => (JsonNode)Of(run, s))]),
        };

        static JsonObject Of(EngineeringRun run, BudgetStop s) => new()
        {
            ["id"] = s.Id, ["at"] = s.At.ToString("o"), ["kind"] = s.Kind, ["why"] = s.Why, ["raisedAt"] = s.RaisedAt?.ToString("o"), ["raisedTo"] = s.RaisedTo,
            // What the window sends back with a decision to raise it: taken only while this is still the stop in force.
            ["seen"] = new JsonObject { ["run"] = run.RunId, ["stop"] = s.Id },
            ["recoverable"] = new JsonArray([.. s.Recoverable.Select(k => (JsonNode)new JsonObject
            {
                ["attempt"] = k.AttemptId, ["task"] = k.TaskId, ["title"] = k.Title, ["role"] = k.Role, ["commit"] = k.Commit, ["ref"] = k.Ref, ["folder"] = k.Folder, ["note"] = k.Note,
            })]),
        };
    }

    /// <summary>The same in words, for the Run panel, the lead and the record's text. Null as <see cref="Json"/> is.</summary>
    public static string? Text(EngineeringRun run)
    {
        if (run.Limits.TokenBudget == null && run.Limits.BudgetMinutes == null && run.BudgetStops.Count == 0) return null;
        var (total, counted, _) = Counted(run);
        var said = Words(run.Limits) is { } budget ? $"Budget: {budget}." : "Budget: none now.";
        // Said wherever the budget is: the clock doesn't stop while the run waits for the person.
        if (run.Limits.BudgetMinutes != null) said += " " + ClockCounts;
        if (run.Limits.TokenBudget != null)
            said += " " + TokensRead + (total is { } used ? $" {N(used)} tokens counted in {counted} session{(counted == 1 ? "" : "s")}." : "") + (Outside(run) is { } outside ? " " + outside : "");
        // Reached as the run came to its end: the run has its result, which stands, and there is nothing to raise it for.
        if (Stopped(run) is { } atEnd && RunStatus.Over(EngineeringScheduler.Status(run)) && run.Phase != RunPhase.Cancelled)
            said += $" Budget reached as the run was coming to its end: {atEnd.Why} What was being handed in then was recorded, and the run's result stands as it is: nothing of it was thrown away for the budget. No new work is given out for this run (a review of what would land is new work) unless you raise the budget."
                // What was in hand then, a review of what would land that was being made after the run had its result included: stopped, and said with what became of it.
                + (atEnd.Recoverable.Count > 0 ? " In hand then: " + string.Join("; ", atEnd.Recoverable.Select(k => $"\"{k.Title}\"{(k.Commit != null ? $" as commit {k.Commit} ({k.Ref})" : "")}: {k.Note}")) : "");
        else if (Stopped(run) is { } stop)
            said += $" BUDGET REACHED: {stop.Why} That is not a failure and not a pass: no new work is given out, and it is yours to raise the budget and carry on, to accept what there is, or to stop the run."
                + (stop.Recoverable.Count == 0 ? " Nothing was in hand."
                    : " In hand then, and kept: " + string.Join("; ", stop.Recoverable.Select(k => $"\"{k.Title}\"{(k.Commit != null ? $" as commit {k.Commit} ({k.Ref})" : "")}: {k.Note}")));
        foreach (var raised in run.BudgetStops.Where(s => s.RaisedAt != null))
            said += $" Reached before ({raised.Kind}), and raised by you to {raised.RaisedTo}.";
        return said;
    }
}
