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
/// told; tests that ran before don't run now (by name where names are known, by number where only a number is, and
/// by number not at all once the work itself took out or rewrote a test); or nothing shows where a step's tests took
/// their code from (<see cref="OriginRules"/>): the application code its test process loaded where that is observed,
/// else a file broken in a copy that made the tests themselves come out differently. A command that only stops
/// before any test with a file broken shows that it builds the copy, and nothing of its tests; a test file named
/// inside the copy doesn't say which application code it loaded. Each is said in words, with what can be done about
/// it, and is the person's to accept with a reason: that makes the run accepted as it is, never verified.
/// </remarks>
internal static class CheckPolicy
{
    /// <summary>
    /// Which rules these are, kept with every result they judge (<see cref="EngineeringEvidence.PolicyVersion"/>).
    /// 1: before results said which rules gave them. 2: the first that do. 3: where a step's tests took their code
    /// from is asked as <see cref="OriginRules"/> asks it (a build that stops before any test, or a test file inside
    /// the copy, no longer settles it), and a count alone doesn't stand once the work touched its own tests. 4: the
    /// tests' own assembly is never taken for the application they test (a strict grade given under 3 could rest on
    /// that alone), a failure read from one report file of several stays a failure, and a TRX report whose totals
    /// and rows disagree by kind isn't relied on. 5: a changed file is the code of every project whose own file
    /// names it, whatever it is called and wherever it lies, and a text file or a picture inside a project's folder
    /// is that project's and no documentation (a strict grade given under 4 could have passed either over). 6: a
    /// changed file must be some project's for certain, with all that may build it in read, and a project is the
    /// tests' own only on what identifies that very project (a strict grade given under 5 could rest on less). 7:
    /// only a test process's own loads count, a file the runner named is the project whose build was loaded, and
    /// build files are read as XML with whatever isn't understood held in doubt (a strict grade given under 6 could
    /// rest on another process's loads, or on an item or a declaration missed for how it was written). 8: a file
    /// a build file names outright is never passed over, a property a reference to the project gives isn't settled by
    /// the project's own file, and the kinds of item the build reads by itself are those Microsoft's build files refer
    /// to (a strict grade given under 7 could rest on a copied file, a default or a compiler input passed over). 9:
    /// nothing the copy's own files write is passed over for what the command line may give, a path that climbs out
    /// of the copy and may come back in is held in doubt, a referred assembly's file and a referred project are read,
    /// and a build is a project's only where that project's compiler writes (a strict grade given under 8 could rest
    /// on an input passed over so, or on an older build staged under another folder named obj). 10: a property the
    /// command line gives never takes the place of the one the project's own file gives, a command that may run on a
    /// build made before settles nothing, a referred project has to be written as a path that can be read, every file
    /// an item is said to depend on counts, and a build is a project's only where the build's own list names that
    /// file (a strict grade given under 9 could rest on the given value alone, or on a build staged in the
    /// project's own obj). 11: the project's own folder by its property ("$(ProjectDir)") follows the rules of every
    /// property the project's file gives, and an assembly's name or a file given as a property on the command line
    /// counts (a strict grade given under 10 could rest on the project's folder though an earlier build was given
    /// another, or on the given folder alone). 12: whitespace in a build file or a given value is what MSBuild makes
    /// of it or a doubt, never trimmed away, and a command line of this step or an earlier one that moves, or may
    /// move, what the compiler writes counts as a build file doing so (a strict grade given under 11 could rest on a
    /// reference written with spaces read as if it had none, or on another project's build sent into the
    /// application's obj). 13: where two projects' files are called the same a build with a list of that name is
    /// either's, moved by a known way or not, and off Windows a name with a backslash in it leaves everything in
    /// doubt (a strict grade given under 12 could rest on another project's build sent into the application's obj by
    /// a way that wasn't recognised, or on a folder's name read as two). 14: where two projects build an assembly of
    /// one name a build of that name is any of theirs, whatever their files are called (a strict grade given under 13 could rest on another project's output
    /// copied over the application's build). 15: whatever in the copy can be seen to put a file of a
    /// project's assembly's name into a build's output leaves that project's builds uncertain (a strict grade given
    /// under 14 could rest on an older file of the name copied over the application's build), 16: an uncertain
    /// project's build is evidence of nothing anywhere, no file of an assembly's name is taken for the project's own
    /// output, the commit's files are asked by name from Git's whole list, and the name written anywhere in a build
    /// file or on a command line of the check leaves the project uncertain, without regard to case (a strict grade
    /// given under 15 could rest on a file copied over the application's build and then referred to, on one written
    /// inside an expression, or on an uncertain build loaded where the work changed only tests), 17: every text that
    /// may name a file is read in every spelling, a build file the commit holds or a command line names is read
    /// wherever it lies, a name is asked of every project that may have it before any is credited, and what the
    /// environment gives holds for every build of the check (a strict grade given under 16 could rest on a name
    /// written with "%2E" on a command line, on a project in a folder that isn't gone into, on a file loaded under
    /// another spelling of an uncertain name, on a twin by case off Windows, or on AssemblyName in the environment
    /// of tests run with "--no-build"), 18: what can't be told apart or wasn't found is left out of strict: a file
    /// loaded or named under a name that may be taken for a project's, or with "%" in its path; a name more than one
    /// project may have; a name with escaping in it; a solution with anything in it that isn't read for certain (a
    /// strict grade given under 17 could rest on a stale file under another spelling of the application's name, on
    /// one of two projects of a name credited by its contents, or on a project a solution named in a way that wasn't
    /// read), 19: what wasn't read whole never reads better than the whole would: a step whose output wasn't kept
    /// whole isn't strict, a file loaded with "%" in its path is kept however deep its escaping, a solution's lines end
    /// at a carriage return alone too, the mark that leaves everything in doubt holds whatever the work changed, and a
    /// trace still held by its writer is a part (a strict grade given under 18 could rest on names the runner gave
    /// being left out of a shortened output, on a deeply escaped name dropped from a trace, on a solution with bare
    /// carriage returns read as naming no project, or on an unread build file where nothing was asked of the work).
    /// 20: the evidence that is there has to be whole and every test file named has to be seen: a trace counts
    /// only where it is whole by its format, every file the runner said it tested has to be seen loaded as its one
    /// project's build, a file it named outside the copy is never strict, and what it named is read once for every
    /// question asked of it (a strict grade given under 19 could rest on a trace that stopped short of an older file's
    /// load, on a second test file whose process left nothing, or on a reading of the runner's names given up once).
    /// 21: a name never stands in for the file it names: each file the runner named is bound to what that very file
    /// holds, a path is taken from a trace only as the whole text stored there, and what any process of the step
    /// loaded against the copy's build leaves it not strict (a strict grade given under 20 could rest on one process
    /// seen for two test files of a name, on the genuine tail of an older file's path, or on an older application
    /// loaded by a program the tests started).
    /// 22: what each file the runner named holds is found out once for the whole decision, a failed reading kept as
    /// that, and a file whose contents aren't known is never taken to differ from another (a strict grade given under
    /// 21 could rest on two named files read differently at each asking).
    /// 23: what reads a step's builds is given the very environment the step's process was started with, with what
    /// the runner itself gives a step in it, and every name in it is one a build may have been given as a property (a
    /// strict grade given under 22 could rest on a build file's default for a name the runner gave another value).
    /// It goes
    /// up whenever what counts as a pass becomes stricter, so a pass given under fewer rules can be told from one
    /// given under these: every result and every trying of the starting commit below this number is one read by
    /// earlier rules, whichever number it has.
    /// </summary>
    public const int Version = OriginRules.PolicyVersion;

    /// <summary>
    /// Whether <paramref name="e"/> itself says what each step of <paramref name="profile"/> did, as a pass must: a
    /// record for every step, in the checks' own order, each saying of itself that it ran to its end, ended with exit
    /// code 0 and passed (a build as much as the tests), and that it is the kind of step the checks have there. A
    /// record that is there and says nothing is no more than none: the runner writes all of this for every go.
    /// </summary>
    public static bool SaysEachStep(CheckProfile profile, EngineeringEvidence e) =>
        e.Steps is { } steps && steps.Count == profile.Steps.Count
        && profile.Steps.Select((step, i) => steps[i] is { Ran: true, ExitCode: 0, Outcome: StepOutcome.Passed } did && did.Step == i && did.Tests == step.Tests).All(said => said);

    /// <summary>A step that isn't there at all in <paramref name="e"/>'s list (null where a record should be) is made one that says nothing: it is read as that everywhere, and never as a step that passed.</summary>
    public static void Blank(EngineeringEvidence e)
    {
        for (var i = 0; e.Steps != null && i < e.Steps.Count; i++) e.Steps[i] ??= new StepEvidence();
    }

    /// <summary>What one try with a file broken (<paramref name="p"/>) showed of the step at <paramref name="step"/>, as the rules for a step's origin read it.</summary>
    internal static ProbeTried Tried(EngineeringProbe p, int step) => p.Steps.FirstOrDefault(s => s.Step == step) is { } s
        // A try kept before each step said whether it stopped before its tests has the one flag for all of them.
        ? new ProbeTried(p.File, s.Noticed, s.Noticed == true && (s.BeforeTests ?? p.BeforeTests), p.LogRef) : new ProbeTried(p.File, null, false, p.LogRef);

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
    /// <param name="noticed">
    /// For each step, whether it stopped ending well with a source file broken on purpose (or is known to have run
    /// fewer tests); null where that wasn't seen, or isn't known. Read only where <paramref name="e"/> keeps no try
    /// of its own (<see cref="EngineeringEvidence.Probes"/>): those say the same for each file, and more.
    /// </param>
    /// <param name="names">The tests kept under a <see cref="StepEvidence.NamesRef"/>: those that ran, and those skipped, with how many times each.</param>
    /// <param name="common">Where two commits are expected: what both started from, so tests each added aren't taken for the same ones.</param>
    /// <param name="flags">
    /// What the work does to its own tests (<see cref="PatchFlags"/>): once it took one out or rewrote one, a step
    /// whose tests are known by number only isn't a pass. Null: not looked at, which is the caller's to answer for.
    /// </param>
    public static EngineeringEvidence Assess(CheckProfile profile, EngineeringEvidence e, IReadOnlyList<Expected> expected, IReadOnlyList<bool?>? noticed,
        Func<string, TestNames?> names, IReadOnlyList<StepEvidence>? common = null, IReadOnlyList<PatchFlag>? flags = null)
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
        // Each file broken in a copy, as this step took it: every try the go keeps, else the one the caller says of.
        IReadOnlyList<ProbeTried> Tries(int i) => e.Probes is { Count: > 0 } all ? [.. all.Select(p => Tried(p, i))]
            : noticed != null && i < noticed.Count && noticed[i] is { } saw ? [new ProbeTried(e.Broke ?? "a file", saw, saw && e.NoticedBeforeTests == true, e.BrokenLogRef)]
            : e.Broke != null ? [new ProbeTried(e.Broke, null, false, e.BrokenLogRef)] : [];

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
                    // No fewer, by number: that stands only while the work left the tests it had alone.
                    if (flags != null && OriginRules.CountOnly(line, flags) is { } swapped) return Not(CheckOutcome.Incomplete, swapped);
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
            // 3. It tested the copy it was given. A runner that names a file outside it settles that it didn't. Else where
            // its tests took their code from is what was observed of the step itself (the application code its test
            // process loaded), and where nothing settled that, what files broken in a copy showed.
            if (did.Elsewhere != null)
                return Not(CheckOutcome.Incomplete, $"\"{line}\" tested {did.Elsewhere}, which isn't in the copy LlamaTree gave it: what passed isn't this candidate. Change the command so that it tests the folder it runs in.");
            var tried = Tries(i);
            var watched = did.Origin is { Adapter: not "probe" } o ? o : null;
            var origin = watched != null && (watched.IsSettled() || tried.Count == 0) ? watched : ProbeOrigin.Decide(i, ran, tried) with { Behaviour = StepOrigin.BehaviourNotAsked };
            if (watched != null && origin != watched) reasons.Add($"\"{line}\": {watched.Loaded.Why} So a file was broken in a copy to see whether its tests notice.");
            did.Origin = origin;
            var grade = OriginRules.Grade(origin);
            // What it printed names the folder the run was started in, and no file broken in the copy stopped it: it looks
            // to be testing that folder. Only the application code seen to be loaded from the copy's own build answers that.
            if (grade != OriginGrade.Strict && grade != OriginGrade.NotCandidate && !tried.Any(t => t.Noticed == true) && did.Mentioned != null && !did.InCopy)
                return Not(CheckOutcome.Incomplete, $"\"{line}\" {(tried.Any(t => t.Noticed == false) ? $"went on passing with {(e.Broke ?? "a file")} broken on purpose in a copy" : "couldn't be seen to notice a file broken in a copy")}, and what it printed names {did.Mentioned}, the folder the run was started in. "
                    + "It looks to be testing that folder and not the copy it's given. Change the command so that it tests the folder it runs in, or accept it as it is with the reason.");
            var from = OriginRules.Assess(line, origin);
            if (from.Outcome != CheckOutcome.Passed) return Not(CheckOutcome.Incomplete, from.Note);
            reasons.Add(from.Note);

            reasons.Add($"\"{line}\": " + (kept.Count > 0 ? string.Join("; ", kept) + "." : $"{Tests(ran)} ran.")
                + (numbersOnly && kept.Count > 0 ? " Only how many is known, not which: the same number could be other tests." + (did.CountOnlyWhy != null ? " " + did.CountOnlyWhy : "") : ""));
        }
        return e;
    }
}
