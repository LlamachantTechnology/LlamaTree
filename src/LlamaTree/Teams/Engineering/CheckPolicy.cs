namespace LlamaTree.Teams.Engineering;

/// <summary>What a go at the checks is held against: the same checks on another commit, whose tests must still be run.</summary>
/// <param name="Where">That commit in words ("the commit the run started from", "your branch as it was").</param>
/// <param name="Unavailable">Why there is nothing to hold it against; null when there is.</param>
/// <param name="Steps">What each step did there; null when not known.</param>
internal sealed record Expected(string Where, string? Unavailable, IReadOnlyList<StepEvidence>? Steps);

/// <summary>What one step of a go came to (<see cref="CheckPolicy.Step"/>).</summary>
internal static class StepOutcome
{
    /// <summary>It ended with exit code 0, nothing it showed failed, and a step that is there to run tests was seen to run enough of them.</summary>
    public const string Passed = "passed";
    /// <summary>It ended badly, or what it showed of its tests lists a failure, whatever it ended with.</summary>
    public const string Failed = "failed";
    /// <summary>Neither is shown: it didn't run to its end, or it ended well with no report, one that can't be relied on, or too few tests.</summary>
    public const string Inconclusive = "inconclusive";
}

/// <summary>What <see cref="CheckPolicy.Step"/> makes of one step.</summary>
/// <param name="Outcome">A <see cref="StepOutcome"/>.</param>
/// <param name="Why">The reason, as words to follow the command's line ("failed (exit code 1).").</param>
/// <param name="Conflict">Where the exit code and the report don't agree, as a sentence; else null.</param>
internal sealed record StepVerdict(string Outcome, string Why, string? Conflict);

/// <summary>
/// The one place that says whether a go at the checks that ended well is enough to call its tree checked. Running the
/// commands is <see cref="CheckRunner"/>'s; this decides what their ending well shows. The same rules hold for a run's
/// candidate, for a candidate mended and checked again, for checks run again by hand, and for what would land on a
/// branch that moved: nothing else turns a go into a pass.
/// </summary>
/// <remarks>
/// A go that ended well is still not a pass when: a step's report lists a failure; a step that is there to run tests
/// wasn't seen to run enough of them; there is nothing to compare it with, so tests that have gone missing couldn't be
/// told; tests that ran before don't run now (by name where names are known, by number where only a number is); or
/// nothing shows that a step that runs tests reads the copy it is given and not some other folder. Each is said in
/// words, with what can be done about it, and is the person's to accept with a reason: that makes the run accepted as
/// it is, never verified.
/// </remarks>
internal static class CheckPolicy
{
    /// <summary>
    /// Which rules these are, kept with every result they judge (<see cref="EngineeringEvidence.PolicyVersion"/>).
    /// 1: before results said which rules gave them. 2: the first that do. It goes up whenever what counts as a pass
    /// becomes stricter, so a pass given under fewer rules can be told from one given under these.
    /// </summary>
    public const int Version = 2;

    private static string Tests(int n) => n == 1 ? "1 test" : n + " tests";
    private static string List(IReadOnlyList<string> names) => string.Join(", ", names.Take(5)) + (names.Count > 5 ? $", and {names.Count - 5} more" : "");

    /// <summary>
    /// What one step came to, from the exit code its command ended with and what it showed of its tests, together.
    /// The same for every go: on the commit a run started from, on a candidate, on the commit a failure is compared
    /// with, on a copy with a file broken on purpose, and on what would land. A failure the report lists is a failure
    /// though the command ended with 0 (a wrapper may hide how the tests ended); a command that ended badly failed
    /// though its report lists none; and a step that is there to run tests passes only when a report or count that
    /// can be relied on shows it ran enough of them. The exit code itself is never changed by this.
    /// </summary>
    public static StepVerdict Step(CheckStep step, StepEvidence did)
    {
        if (!did.Ran || did.ExitCode is not { } exit) return new StepVerdict(StepOutcome.Inconclusive, "didn't run to its end.", null);
        if (did.Failed is > 0 and var bad)
        {
            var lists = $"{(did.Counted is null or Counting.Report ? "its report lists" : "it showed")} {(bad == 1 ? "a test that failed" : bad + " tests that failed")}";
            return exit != 0 ? new StepVerdict(StepOutcome.Failed, $"failed (exit code {exit}).", null)
                : new StepVerdict(StepOutcome.Failed, $"ended with exit code 0, and {lists}. That is a failure, whatever the command ended with.", $"The command ended with exit code 0, and {lists}.");
        }
        if (exit != 0)
            return new StepVerdict(StepOutcome.Failed, $"failed (exit code {exit}).",
                did is { Problem: null, Failed: 0, Executed: > 0 } ? $"The command ended with exit code {exit}, and what it showed of its tests lists {Tests(did.Executed.Value)} and none that failed." : null);
        if (step.Tests && (did.Problem != null || did.Executed is null || did.Executed < Math.Max(1, step.MinTests)))
            return new StepVerdict(StepOutcome.Inconclusive, "ended well, and "
                + (did.Problem != null ? char.ToLowerInvariant(did.Problem[0]) + did.Problem[1..]
                    : did.Executed is null ? "nothing it printed says any test ran."
                    : did.Executed == 0 ? "no test ran in it."
                    : $"{Tests(did.Executed.Value)} ran in it where at least {Math.Max(1, step.MinTests)} must run.") + " That isn't a pass.", null);
        return new StepVerdict(StepOutcome.Passed, "ended well.", null);
    }

    /// <summary>
    /// Judges <paramref name="e"/>, a go at <paramref name="profile"/> as <see cref="CheckRunner"/> left it, and changes
    /// its outcome, note and reasons to what it comes to. Only a go that ended well is looked at: one that failed or
    /// couldn't be finished already says so.
    /// </summary>
    /// <param name="expected">What it must still run the tests of: one commit for a candidate, two for what would land on a moved branch.</param>
    /// <param name="noticed">For each step, whether it stopped ending well with a source file broken on purpose (or is known to have run fewer tests); null where that wasn't seen, or isn't known.</param>
    /// <param name="names">The tests kept under a <see cref="StepEvidence.NamesRef"/>: those that ran, and those skipped, with how many times each.</param>
    /// <param name="common">Where two commits are expected: what both started from, so tests each added aren't taken for the same ones.</param>
    public static EngineeringEvidence Assess(CheckProfile profile, EngineeringEvidence e, IReadOnlyList<Expected> expected, IReadOnlyList<bool?>? noticed,
        Func<string, TestNames?> names, IReadOnlyList<StepEvidence>? common = null)
    {
        if (e.Outcome != CheckOutcome.Passed) return e;
        var reasons = e.Reasons ??= [];
        EngineeringEvidence Not(string outcome, string note)
        {
            (e.Outcome, e.Note) = (outcome, note);
            reasons.Add(note);
            return e;
        }

        if (e.Steps is not { } steps || steps.Count != profile.Steps.Count)
            return Not(CheckOutcome.Incomplete, "What each step of the checks did wasn't recorded, so nothing can be said of them. Run them again.");

        for (var i = 0; i < profile.Steps.Count; i++)
        {
            var (step, did) = (profile.Steps[i], steps[i]);
            var line = EngineeringBoard.Line(step);
            // 1. The step itself passed: it ended well, nothing it showed failed, and one that is there to run tests ran some, by its own account.
            var verdict = Step(step, did);
            if (verdict.Outcome == StepOutcome.Failed) return Not(CheckOutcome.Failed, $"\"{line}\" {verdict.Why}");
            if (!did.Ran) return Not(CheckOutcome.Incomplete, $"\"{line}\" didn't run to a good end, so the checks as a whole didn't pass.");
            if (verdict.Outcome != StepOutcome.Passed) return Not(CheckOutcome.Incomplete, $"\"{line}\" {verdict.Why}");
            if (!step.Tests) continue;
            if (did.Executed is not { } ran || did.Counted == null)
                return Not(CheckOutcome.Incomplete, $"\"{line}\" is there to run tests, and nothing it printed or wrote says any ran. That isn't a pass.");

            // 2. What ran before still runs: said first, since it names what is gone.
            var kept = new List<string>();   // one line for each commit it was held against
            var numbersOnly = false;         // this step's tests are known by how many, not which
            foreach (var x in expected)
            {
                if (x.Unavailable != null)
                    return Not(CheckOutcome.Incomplete, $"There is nothing to compare with on {x.Where}: {x.Unavailable.TrimEnd('.')}. So tests that have gone missing couldn't be told. Run the checks again, or accept it as it is with the reason.");
                var was = x.Steps != null && i < x.Steps.Count ? x.Steps[i] : null;
                // Only a count of none that can be relied on, from a step that ended well, shows there was none to go
                // missing. One that ended well and showed nothing may have run tests nobody could read.
                if (was is { Ran: true, ExitCode: 0, Executed: 0, Counted: not null, Problem: null })
                {
                    kept.Add($"on {x.Where} it ended well and {(was.Counted == Counting.Report ? "its report lists" : "what it printed counts")} no test, so there was none there to go missing");
                    continue;
                }
                if (was is { Ran: true, ExitCode: 0, Executed: null, Problem: null })
                    return Not(CheckOutcome.Incomplete, $"On {x.Where}, \"{line}\" ended well and nothing says which tests it ran, or that it ran none, so tests that have gone missing couldn't be told. "
                        + "Accept it as it is with the reason, if you know none have.");
                if (was is not { Ran: true } || was.Executed == null || was.Problem != null)
                    return Not(CheckOutcome.Incomplete, $"On {x.Where}, \"{line}\" didn't get as far as showing which tests it runs{(was?.Problem != null ? $" ({was.Problem.TrimEnd('.')})" : "")}, so tests that have gone missing couldn't be told. "
                        + "Accept it as it is with the reason, if you know none have.");
                var (nowNames, wasNames) = (did.NamesRef != null ? names(did.NamesRef) : null, was.NamesRef != null ? names(was.NamesRef) : null);
                // A list that isn't as long as its own step's totals was cut short or changed since it was kept: a test
                // missing from it would pass for one that never ran, so nothing is held against it, by name or by number.
                if (wasNames?.Differs(was.Executed, was.Skipped) is { } cut)
                    return Not(CheckOutcome.Incomplete, $"The list of tests kept for \"{line}\" on {x.Where} isn't whole ({cut}), so tests that have gone missing couldn't be told. Run the checks again, or accept it as it is with the reason.");
                if (nowNames?.Differs(ran, did.Skipped) is { } wrong)
                    return Not(CheckOutcome.Incomplete, $"The list of tests kept for \"{line}\" in this go isn't whole ({wrong}), so it can't be held against what ran on {x.Where}. Run the checks again.");
                if (nowNames is { } n && wasNames is { } w)
                {
                    // Every test that ran there, the ones that failed there too, as many times as it ran there.
                    var gone = TestNames.Gone(w, n);
                    if (gone.Count > 0)
                    {
                        var (lost, skipped) = (gone.Sum(t => t.Was - t.Now), gone.Count(t => t.Skipped));
                        var shown = gone.Select(t => t.Was == 1 ? t.Name : $"{t.Name} ({(t.Now == 0 ? $"listed {t.Was} times there" : $"listed {t.Was} times there and {t.Now} here")})").ToList();
                        e.Missing = [.. (e.Missing ?? []).Concat(gone.Select(t => t.Name)).Distinct().Take(50)];
                        return Not(CheckOutcome.FewerTests, $"The checks ended well without {(lost == 1 ? "a test" : lost + " tests")} that ran on {x.Where}: {List(shown)}"
                            + (skipped > 0 ? $" ({(skipped == gone.Count ? "now skipped" : skipped + " of them now skipped")})" : "")
                            + $". {(TestNames.Added(w, n) is > 0 and var added ? $"{Tests(added)} ran that didn't run there, which doesn't make up for {(lost == 1 ? "it" : "them")}. " : "")}"
                            + "If tests were meant to go, accept it as it is with the reason; else have it mended.");
                    }
                    kept.Add($"every test that ran on {x.Where} ({w.Ran}) ran here, by name");
                }
                else
                {
                    (e.CountOnly, numbersOnly) = (true, true);
                    if (ran < was.Executed)
                        return Not(CheckOutcome.FewerTests, $"The checks ended well, having run {Tests(ran)} where {was.Executed} ran on {x.Where}. If tests were meant to go, accept it as it is with the reason; else have it mended.");
                    kept.Add($"{Tests(ran)} ran, no fewer than on {x.Where} ({was.Executed})"
                        + (was.ExitCode != 0 || was.Failed > 0 ? "; the step failed there, and that number may leave out tests that failed or were never reached, so one of those gone now wouldn't show" : ""));
                }
            }
            // Two commits, numbers only: as many as either isn't yet as many as both. What each added to what they share must all be here.
            if (expected.Count == 2 && numbersOnly && expected[0].Steps![i].Executed is { } one && expected[1].Steps![i].Executed is { } other
                && (common == null || i >= common.Count || common[i] is not { Ran: true, Executed: not null }))
                return Not(CheckOutcome.Incomplete, $"\"{line}\" ran {Tests(ran)}; {expected[0].Where} ran {one} and {expected[1].Where} ran {other}. Only how many ran is known, not which, and how many the two share isn't known either, "
                    + "so nothing shows that the tests of both still run. Have the step name its tests (a report file), or accept it as it is with the reason.");
            if (expected.Count == 2 && numbersOnly && common != null && i < common.Count && common[i] is { Ran: true, Executed: { } shared }
                && expected[0].Steps![i].Executed is { } first && expected[1].Steps![i].Executed is { } second && ran < first + second - shared)
                return Not(CheckOutcome.FewerTests, $"\"{line}\" ran {Tests(ran)}. {expected[0].Where} ran {first} and {expected[1].Where} ran {second}, where what both started from ran {shared}: with each one's own tests there would be {first + second - shared}. "
                    + "Only how many ran is known, not which, so this can't be taken as both sets still running. Have the step name its tests (a report file), or accept it as it is with the reason.");
            // 3. It tested the copy it was given. What a runner says it loaded settles it; else a file broken on purpose must have stopped it.
            if (did.Elsewhere != null)
                return Not(CheckOutcome.Incomplete, $"\"{line}\" tested {did.Elsewhere}, which isn't in the copy LlamaTree gave it: what passed isn't this candidate. Change the command so that it tests the folder it runs in.");
            var saw = noticed != null && i < noticed.Count ? noticed[i] : null;
            // Not seen either way is one of two things: no file was broken, or one was and the step ended well without
            // showing, in a way that can be relied on, how many tests it ran. Neither is taken as having noticed.
            var unseen = e.Broke == null ? "No file could be broken to see whether it notices."
                : $"With {e.Broke} broken on purpose in a copy it ended well and showed nothing that can be relied on of the tests it ran, so whether it notices isn't known.";
            if (saw != true && did.Mentioned != null && !did.InCopy)
                return Not(CheckOutcome.Incomplete, $"\"{line}\" {(saw == false ? $"went on passing with {(e.Broke ?? "a file")} broken on purpose in a copy" : "couldn't be seen to notice a file broken in a copy")}, and what it printed names {did.Mentioned}, the folder the run was started in. "
                    + "It looks to be testing that folder and not the copy it's given. Change the command so that it tests the folder it runs in, or accept it as it is with the reason.");
            if (saw == true) reasons.Add($"\"{line}\" stopped passing when {(e.Broke ?? "a file")} was broken in a copy: it reads what it's given."
                + (e.NoticedBeforeTests == true ? " It stopped before any test ran, as a command that builds first does: that shows the command reads the copy, and doesn't show separately where its tests take their code from." : ""));
            else if (saw == false && did.InCopy)
                reasons.Add($"\"{line}\" went on passing with {(e.Broke ?? "a file")} broken on purpose in a copy, so it doesn't cover that file; what it says it tested is inside the copy LlamaTree gave it.");
            else if (saw == false)
                return Not(CheckOutcome.Incomplete, $"\"{line}\" went on passing with {(e.Broke ?? "a source file")} broken on purpose in a copy. Either it doesn't cover that file, or it tests some other folder than the copy it's given; nothing shows which. "
                    + "A pass from it isn't taken as one: change the command so that it tests the folder it runs in, or accept it as it is with the reason.");
            else if (did.InCopy) reasons.Add($"\"{line}\" names what it tested, inside the copy LlamaTree gave it. {unseen}");
            else
                return Not(CheckOutcome.Incomplete, $"Nothing shows that \"{line}\" tests the copy it's given: {(e.Broke == null ? "no source file could be broken to see whether it notices." : char.ToLowerInvariant(unseen[0]) + unseen[1..])} "
                    + "Accept it as it is with the reason, or give checks that can be seen to read the copy.");


            reasons.Add($"\"{line}\": " + (kept.Count > 0 ? string.Join("; ", kept) + "." : $"{Tests(ran)} ran.")
                + (numbersOnly && kept.Count > 0 ? " Only how many is known, not which: the same number could be other tests." + (did.CountOnlyWhy != null ? " " + did.CountOnlyWhy : "") : ""));
        }
        return e;
    }
}
