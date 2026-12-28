using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// Finding which tasks a failed check belongs to: what kind of failure it is, whether it repeats, which combinations
/// of the tasks are tried and in what order, what each go is taken to show, and what the report then says about who
/// mends it and whose work is left alone. The search is tried with stand-ins for Git and the checks, so that nothing
/// depends on a process or on time; one case at the end goes through real Git and a real check command.
/// </summary>
/// <remarks>
/// The rule in most of them is the plan's: a pool permits eight connections, and workers times connections are used.
/// The commit the run started from has two workers and two connections each.
/// </remarks>
public class EngineeringIsolationTests
{
    private static IsolationTask Task(string id, params string[] dependsOn) => new(id, "Task " + id, "commit-" + id, dependsOn);

    private static FailureSignature Pool(int used = 12, int step = 0) =>
        new(step, "check pool", 1, [], [$"pool.proj: error POOL001: The pool permits 8 connections and {used} are used."], [], Words: $"{used} connections used");

    private static CheckGo Fails(int used = 12, int step = 0) => new(CheckOutcome.Failed, Pool(used, step), "failed");
    private static readonly CheckGo Passes = new(CheckOutcome.Passed, null, "Passed.");

    /// <summary>Stand-ins for Git and the checks: a combination is named by its tasks ("A+B"), and what the checks say of it is the test's to decide.</summary>
    private sealed class Fake(Func<string, CheckGo> check)
    {
        public readonly List<string> Combined = [], Checked = [];
        public Func<string, Combined?> Refuse = _ => null;
        public Func<string, CheckGo> Check = check;

        public IsolationSteps Steps => new(
            (tasks, _) =>
            {
                var name = string.Join("+", tasks.Select(t => t.Id));
                Combined.Add(name);
                return System.Threading.Tasks.Task.FromResult(Refuse(name) ?? new Combined(name));
            },
            (commit, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                Checked.Add(commit);
                return System.Threading.Tasks.Task.FromResult(Check(commit));
            },
            commit => System.Threading.Tasks.Task.FromResult<IReadOnlyList<string>>([.. commit.Split('+').Select(id => id + ".txt")]),
            commit => System.Threading.Tasks.Task.FromResult<string?>("kept/" + commit));

        /// <summary>The plan's rule: A makes the workers four, B makes the connections three, and more than eight used fails.</summary>
        public static CheckGo PoolRule(string commit)
        {
            var ids = commit.Split('+');
            var used = (ids.Contains("A") || commit == "all" ? 4 : 2) * (ids.Contains("B") || commit == "all" ? 3 : 2);
            return used > 8 ? Fails(used) : Passes;
        }
    }

    private static IsolationRequest Request(IReadOnlyList<IsolationTask> tasks, IsolationBudget? budget = null, FailureKind kind = FailureKind.NewRegression, CheckGo? original = null) =>
        new(tasks, "all", original ?? Fails(), kind, budget ?? new IsolationBudget(MaxGoes: 20), "pool (version 1)");

    private static string Names(IEnumerable<IReadOnlyList<IsolationTask>> subsets) => string.Join(" ", subsets.Select(s => string.Join("+", s.Select(t => t.Id))));

    // ---------------------------------------------------------------- which combinations

    [Fact]
    public void Combinations_are_given_smallest_first_and_never_the_whole()
    {
        Assert.Equal("A B C A+B A+C B+C", Names(FailureIsolation.Subsets([Task("A"), Task("B"), Task("C")])));
        Assert.Equal("", Names(FailureIsolation.Subsets([Task("A")])));
    }

    [Fact]
    public void A_task_is_never_given_without_what_it_depends_on()
    {
        // B was built on A: B alone, or B with C, isn't something that ever existed.
        Assert.Equal("A C A+B A+C", Names(FailureIsolation.Subsets([Task("A"), Task("B", "A"), Task("C")])));
        // Through a task in between, and whatever order they are listed in.
        Assert.Equal("A A+B", Names(FailureIsolation.Subsets([Task("C", "B"), Task("B", "A"), Task("A")])));
        // A dependency on something that isn't one of them (a review, say) holds nothing back.
        Assert.Equal("A B", Names(FailureIsolation.Subsets([Task("A", "review"), Task("B")])));
        // Two that depend on each other only ever go together.
        Assert.Equal("C A+B", Names(FailureIsolation.Subsets([Task("A", "B"), Task("B", "A"), Task("C")])));
    }

    // ---------------------------------------------------------------- the search, with stand-ins

    [Fact]
    public async Task Two_tasks_that_each_pass_and_fail_together_are_reported_as_an_interaction_and_the_third_is_left_alone()
    {
        var fake = new Fake(Fake.PoolRule);
        var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")]), fake.Steps);

        Assert.Equal(IsolationStatus.Isolated, report.Status);
        Assert.Equal(IsolationShape.Interaction, report.Shape);
        Assert.Equal(["A", "B"], report.Concerns);
        Assert.Equal(["A", "B"], report.Heads);
        Assert.Equal(["C"], report.NotConcerned);
        Assert.True(report.SmallerAllPassed);
        // The identical tree once more, then each alone (the controls: all three pass), then the pair.
        Assert.Equal(["all", "A", "B", "C", "A+B"], fake.Checked);
        Assert.Equal(5, report.Goes);
        Assert.Equal([ProbeResult.Passed, ProbeResult.Passed, ProbeResult.Passed, ProbeResult.Reproduced], report.Tried.Select(p => p.Result));
        var again = Assert.IsType<Reproduction>(report.Reproduction);
        Assert.Equal(("A+B", "kept/A+B", "pool (version 1)"), (again.Commit, again.KeptAs, again.Check));
        Assert.Equal(["commit-A", "commit-B"], again.Commits);
        Assert.Equal("12 connections used", again.Failure.Words);
        Assert.Equal(["A.txt", "B.txt"], report.Files);
        Assert.Contains("An interaction: A + B together show the failure, and no smaller combination of them does.", report.Note);
        Assert.Contains("It shows without C: that work is kept as it is.", report.Note);
        // A diagnosis never stands in for the checks on the final result.
        Assert.False(report.IsFinalAcceptance);
        Assert.EndsWith(IsolationReport.AfterRepair, report.Note);
    }

    [Fact]
    public async Task One_task_that_fails_by_itself_is_the_only_one_concerned()
    {
        // B alone uses too many; A and C have nothing to do with it.
        var fake = new Fake(commit => commit == "all" || commit.Split('+').Contains("B") ? Fails() : Passes);
        var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")]), fake.Steps);

        Assert.Equal((IsolationStatus.Isolated, IsolationShape.OneTask), (report.Status, report.Shape));
        Assert.Equal(["B"], report.Concerns);
        Assert.Equal(["A", "C"], report.NotConcerned);
        Assert.Equal(["all", "A", "B"], fake.Checked);   // A passed first: the control. C was never needed.
        Assert.Contains("One task shows the failure by itself: B.", report.Note);
    }

    [Fact]
    public async Task A_task_built_on_another_is_only_tried_with_it_and_is_reported_with_it()
    {
        // B depends on A, and it is B's part that breaks the rule.
        var fake = new Fake(commit => commit == "all" || commit.Split('+').Contains("B") ? Fails() : Passes);
        var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B", "A"), Task("C")]), fake.Steps);

        Assert.DoesNotContain(fake.Combined, c => c.Split('+').Contains("B") && !c.Split('+').Contains("A"));
        Assert.Equal(["A", "C", "A+B"], fake.Combined);
        Assert.Equal((IsolationStatus.Isolated, IsolationShape.OneTask), (report.Status, report.Shape));
        Assert.Equal(["B"], report.Heads);
        Assert.Equal(["A", "B"], report.Concerns);
        Assert.Equal(["C"], report.NotConcerned);
        Assert.Equal(ProbeResult.Passed, report.Tried[0].Result);   // A alone passes: the control
        Assert.Contains("B shows the failure, with what it depends on (A + B).", report.Note);
    }

    [Fact]
    public async Task When_nothing_smaller_shows_it_the_whole_is_the_smallest_combination_demonstrated()
    {
        // Only all three together fail.
        var fake = new Fake(commit => commit == "all" ? Fails() : Passes);
        var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")]), fake.Steps);

        Assert.Equal((IsolationStatus.Isolated, IsolationShape.Interaction), (report.Status, report.Shape));
        Assert.Equal(["A", "B", "C"], report.Concerns);
        Assert.Empty(report.NotConcerned);
        Assert.Equal("all", report.Reproduction!.Commit);
        Assert.Equal(6, report.Tried.Count);
        Assert.All(report.Tried, p => Assert.Equal(ProbeResult.Passed, p.Result));
    }

    [Fact]
    public async Task Two_goes_at_the_identical_tree_that_disagree_are_unstable_and_nobody_is_blamed()
    {
        var goes = 0;
        var fake = new Fake(commit => commit == "all" && goes++ == 0 ? Passes : Fake.PoolRule(commit));
        var original = Fails();
        var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")], original: original), fake.Steps);

        Assert.Equal(IsolationStatus.Unstable, report.Status);
        Assert.Same(original, report.Original);                   // both are kept
        Assert.Equal(CheckOutcome.Passed, report.Rerun!.Outcome);
        Assert.Empty(report.Concerns);
        Assert.Empty(report.NotConcerned);                        // and nobody is cleared either
        Assert.Empty(fake.Combined);
        Assert.Equal(1, report.Goes);
        Assert.StartsWith("Unstable:", report.Note);

        // Failing again another way is no agreement either.
        var other = new Fake(commit => commit == "all" ? Fails(used: 9) : Passes);
        var differs = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B")]), other.Steps);
        Assert.Equal(IsolationStatus.Unstable, differs.Status);
        Assert.Equal(CheckOutcome.Failed, differs.Rerun!.Outcome);
        Assert.Empty(other.Combined);

        // The control: the same tasks, failing the same way the second time, are searched.
        var steady = new Fake(Fake.PoolRule);
        Assert.Equal(IsolationStatus.Isolated, (await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")]), steady.Steps)).Status);
    }

    [Fact]
    public async Task A_second_go_that_couldnt_be_run_leaves_it_not_known_whether_the_failure_repeats()
    {
        var fake = new Fake(_ => new CheckGo(CheckOutcome.Incomplete, null, "\"dotnet\" isn't installed here, or isn't on the path."));
        var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B")]), fake.Steps);

        Assert.Equal(IsolationStatus.Inconclusive, report.Status);
        Assert.Contains("isn't installed here", report.Note);
        Assert.Empty(report.Concerns);
        Assert.Empty(fake.Combined);
    }

    [Fact]
    public async Task Without_the_second_go_the_failure_is_taken_as_it_stands()
    {
        var fake = new Fake(Fake.PoolRule);
        var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")], new IsolationBudget(MaxGoes: 20, Rerun: false)), fake.Steps);

        Assert.Null(report.Rerun);
        Assert.Equal(["A", "B", "C", "A+B"], fake.Checked);
        Assert.Equal(["A", "B"], report.Concerns);
    }

    [Fact]
    public async Task Cancelling_part_way_stops_the_search_and_reports_what_was_tried()
    {
        using var cancel = new CancellationTokenSource();
        var fake = new Fake(Fake.PoolRule);
        var rule = fake.Check;
        fake.Check = commit =>
        {
            if (commit == "B") cancel.Cancel();   // while B is being checked
            cancel.Token.ThrowIfCancellationRequested();
            return rule(commit);
        };
        var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")]), fake.Steps, cancel.Token);

        Assert.Equal((IsolationStatus.NotIsolated, IsolationStop.Cancelled), (report.Status, report.Stop));
        Assert.Equal(["A"], report.Tried.Select(p => string.Join("+", p.TaskIds)));
        Assert.Equal(ProbeResult.Passed, report.Tried[0].Result);
        Assert.Equal(["all", "A", "B"], fake.Checked);            // nothing after it
        Assert.Empty(report.Concerns);
        Assert.Empty(report.NotConcerned);
        Assert.Null(report.Reproduction);
        Assert.Contains("cancelled", report.Note);
        Assert.Contains("Tried: A: passes.", report.Note);

        // Cancelled before anything: nothing at all is run.
        var none = new Fake(Fake.PoolRule);
        var before = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B")]), none.Steps, cancel.Token);
        Assert.Equal((IsolationStatus.NotIsolated, IsolationStop.Cancelled, 0), (before.Status, before.Stop, before.Goes));
        Assert.Empty(none.Checked);

        // The control: the same search left to run finds the pair.
        var whole = new Fake(Fake.PoolRule);
        Assert.Equal(["A", "B"], (await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")]), whole.Steps)).Concerns);
    }

    [Fact]
    public async Task A_budget_that_runs_out_ends_it_not_isolated_with_what_was_tried()
    {
        var fake = new Fake(Fake.PoolRule);
        var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")], new IsolationBudget(MaxGoes: 3)), fake.Steps);

        Assert.Equal((IsolationStatus.NotIsolated, IsolationStop.Budget), (report.Status, report.Stop));
        Assert.Equal(["all", "A", "B"], fake.Checked);            // the second go at the whole counts as one
        Assert.Equal(3, report.Goes);
        Assert.Empty(report.Concerns);
        Assert.Empty(report.NotConcerned);                        // A and B passed alone, and still aren't cleared
        Assert.StartsWith("Not isolated within the budget. Tried: A: passes; B: passes.", report.Note);

        // No goes at all allowed: nothing is run.
        var none = new Fake(Fake.PoolRule);
        var nothing = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B")], new IsolationBudget(MaxGoes: 0)), none.Steps);
        Assert.Equal((IsolationStatus.NotIsolated, IsolationStop.Budget), (nothing.Status, nothing.Stop));
        Assert.Empty(none.Checked);

        // Combinations that can't be put together use up their own allowance, not the goes.
        var stuck = new Fake(Fake.PoolRule) { Refuse = _ => new Combined(null, ProbeWhy.Conflict, "conflict") };
        var conflicts = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")], new IsolationBudget(MaxGoes: 20, MaxCombinations: 2)), stuck.Steps);
        Assert.Equal((IsolationStatus.NotIsolated, IsolationStop.Budget, 2), (conflicts.Status, conflicts.Stop, conflicts.Tried.Count));

        // The control: two more goes and the same search finds the pair.
        var enough = new Fake(Fake.PoolRule);
        Assert.Equal(IsolationStatus.Isolated, (await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")], new IsolationBudget(MaxGoes: 5)), enough.Steps)).Status);
    }

    [Fact]
    public async Task A_combination_that_conflicts_cant_be_had_or_fails_another_way_counts_for_nothing()
    {
        // A can't be combined cleanly, C only exists on top of another task's work, and B alone fails to build at all.
        var fake = new Fake(commit => commit == "B" ? new CheckGo(CheckOutcome.Failed, new FailureSignature(0, "check pool", 1, [], ["src/B.cs: error CS0103: The name 'x' does not exist"], [], Words: "CS0103"))
            : commit is "all" or "A+B" ? Fails() : Passes)
        {
            Refuse = name => name == "A" ? new Combined(null, ProbeWhy.Conflict, "The commits conflict.") : name == "C" ? new Combined(null, ProbeWhy.Invalid, "It holds A's work too.") : null,
        };
        var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B"), Task("C")]), fake.Steps);

        Assert.Equal([(ProbeResult.Inconclusive, ProbeWhy.Conflict), (ProbeResult.Inconclusive, ProbeWhy.OtherFailure), (ProbeResult.Inconclusive, ProbeWhy.Invalid), (ProbeResult.Reproduced, ProbeWhy.None)],
            report.Tried.Select(p => (p.Result, p.Why)));
        Assert.Equal(["all", "B", "A+B"], fake.Checked);          // what couldn't be combined was never checked
        // B's other failure didn't make it B's, and A's conflict didn't clear A: the pair is what was demonstrated.
        Assert.Equal(["A", "B"], report.Concerns);
        Assert.False(report.SmallerAllPassed);
        Assert.Equal(3, report.Unsettled.Count);
        Assert.Contains("so a smaller cause isn't ruled out", report.Note);
        Assert.DoesNotContain("no smaller combination", report.Note);
    }

    [Fact]
    public async Task Only_a_new_regression_is_searched_for_among_the_tasks()
    {
        foreach (var kind in new[] { FailureKind.ExistingFailure, FailureKind.Infrastructure, FailureKind.Inconclusive })
        {
            var fake = new Fake(Fake.PoolRule);
            var report = await FailureIsolation.DiagnoseAsync(Request([Task("A"), Task("B")], kind: kind), fake.Steps);
            Assert.Equal((IsolationStatus.NotAttempted, kind, 0), (report.Status, report.Kind, report.Goes));
            Assert.Empty(fake.Checked);
            Assert.Empty(report.Concerns);
        }
        // The control is every other test here: the same request as a new regression is searched.
        var nothing = await FailureIsolation.DiagnoseAsync(Request([]), new Fake(Fake.PoolRule).Steps);
        Assert.Equal(IsolationStatus.NotAttempted, nothing.Status);
    }

    // ---------------------------------------------------------------- what a failure is, and when two are the same

    [Fact]
    public void A_go_that_didnt_pass_is_one_of_four_things_and_they_stay_apart()
    {
        static EngineeringEvidence Of(string outcome, params StepEvidence[] steps) => new() { Outcome = outcome, Steps = [.. steps] };
        var ran = new StepEvidence { Ran = true, ExitCode = 1, Outcome = StepOutcome.Failed };

        Assert.Null(FailureIsolation.KindOf(Of(CheckOutcome.Passed, new StepEvidence { Ran = true, ExitCode = 0 })));
        Assert.Equal(FailureKind.NewRegression, FailureIsolation.KindOf(Of(CheckOutcome.Failed, ran)));
        Assert.Equal(FailureKind.ExistingFailure, FailureIsolation.KindOf(Of(CheckOutcome.ExistingFailure, ran)));
        // A tool that isn't installed or ran out of time, and a copy that couldn't be written (no step was reached).
        Assert.Equal(FailureKind.Infrastructure, FailureIsolation.KindOf(Of(CheckOutcome.Incomplete, new StepEvidence { Ran = false, Outcome = StepOutcome.Inconclusive })));
        Assert.Equal(FailureKind.Infrastructure, FailureIsolation.KindOf(Of(CheckOutcome.Incomplete)));
        // It failed and can't be told from what was there; it ended well without showing enough tests; tests went missing.
        Assert.Equal(FailureKind.Inconclusive, FailureIsolation.KindOf(Of(CheckOutcome.UnclassifiedFailure, ran)));
        Assert.Equal(FailureKind.Inconclusive, FailureIsolation.KindOf(Of(CheckOutcome.Incomplete, new StepEvidence { Ran = true, ExitCode = 0, Outcome = StepOutcome.Inconclusive })));
        Assert.Equal(FailureKind.Inconclusive, FailureIsolation.KindOf(Of(CheckOutcome.FewerTests, new StepEvidence { Ran = true, ExitCode = 0 })));
    }

    [Fact]
    public void The_same_failure_is_the_same_cases_at_the_same_step()
    {
        static CheckGo Go(FailureSignature f) => new(CheckOutcome.Failed, f);
        var byTest = new FailureSignature(1, "test", 1, ["Pool.Holds\tPoolTests", "Pool.Drains\tPoolTests"], [], []);

        Assert.Equal(ProbeResult.Reproduced, FailureIsolation.Compare(byTest, Go(byTest with { Tests = ["Other.Test", "Pool.Drains\tPoolTests", "Pool.Holds\tPoolTests"] })).Result);
        Assert.Equal((ProbeResult.Inconclusive, ProbeWhy.PartOfIt), Two(FailureIsolation.Compare(byTest, Go(byTest with { Tests = ["Pool.Holds\tPoolTests"] }))));
        Assert.Equal((ProbeResult.Inconclusive, ProbeWhy.OtherFailure), Two(FailureIsolation.Compare(byTest, Go(byTest with { Tests = ["Other.Test"] }))));
        // The same name in another class is another test.
        Assert.Equal((ProbeResult.Inconclusive, ProbeWhy.OtherFailure), Two(FailureIsolation.Compare(byTest, Go(byTest with { Tests = ["Pool.Holds\tElsewhere", "Pool.Drains\tElsewhere"] }))));
        // A build that breaks before the tests is an unrelated failure, not the tests passing.
        Assert.Equal((ProbeResult.Inconclusive, ProbeWhy.OtherFailure), Two(FailureIsolation.Compare(byTest, Go(new FailureSignature(0, "build", 1, [], ["a.cs: error CS1: x"], [])))));
        // The same step failing with a compiler's error where tests failed before isn't the same failure either.
        Assert.Equal((ProbeResult.Inconclusive, ProbeWhy.OtherFailure), Two(FailureIsolation.Compare(byTest, Go(byTest with { Tests = [], Named = ["a.cs: error CS1: x"] }))));
        // The step in question passing, with a later one failing, is that step passing.
        Assert.Equal(ProbeResult.Passed, FailureIsolation.Compare(byTest, Go(new FailureSignature(2, "lint", 1, [], [], ["bad"]))).Result);
        Assert.Equal(ProbeResult.Passed, FailureIsolation.Compare(byTest, Passes).Result);
        Assert.Equal((ProbeResult.Inconclusive, ProbeWhy.Infrastructure), Two(FailureIsolation.Compare(byTest, new CheckGo(CheckOutcome.Incomplete, null, "out of time"))));

        // With no test or error named: the step, how it ended, and what it said going wrong.
        var bySaying = new FailureSignature(0, "run", 3, [], [], ["fatal: pool exhausted"]);
        Assert.Equal(ProbeResult.Reproduced, FailureIsolation.Compare(bySaying, Go(bySaying with { })).Result);
        Assert.Equal((ProbeResult.Inconclusive, ProbeWhy.OtherFailure), Two(FailureIsolation.Compare(bySaying, Go(bySaying with { Message = ["fatal: disk full"] }))));
        Assert.Equal((ProbeResult.Inconclusive, ProbeWhy.OtherFailure), Two(FailureIsolation.Compare(bySaying, Go(bySaying with { ExitCode = 139 }))));
        Assert.Equal((ProbeResult.Inconclusive, ProbeWhy.NotComparable), Two(FailureIsolation.Compare(bySaying, Go(bySaying with { Whole = false }))));

        static (ProbeResult, ProbeWhy) Two((ProbeResult Result, ProbeWhy Why, string Note) c) => (c.Result, c.Why);
    }

    [Fact]
    public void A_failed_go_is_known_by_its_failing_tests_or_by_what_its_step_printed_whatever_folder_it_ran_in()
    {
        var profile = new CheckProfile { Id = "p", Steps = [new CheckStep { Executable = "dotnet", Arguments = ["build"] }, new CheckStep { Executable = "dotnet", Arguments = ["test"], Tests = true }] };
        string Log(string folder, string sum) => $"Commit c\nTree t\n\n$ dotnet build\nok\n\n[exit code 0]\n\n$ dotnet test\n{folder}\\src\\Pool.cs(10,5): error CS0103: The name 'x' does not exist [{folder}\\p.csproj]\nfatal: pool exhausted at {sum}\n\n[exit code 1]\n"
            + "\n==== The same checks on the commit the run started from, every step of them ====\nCommit b\n\n$ dotnet build\nok\n\n[exit code 0]\n\n$ dotnet test\nall good\n\n[exit code 0]\n";
        var kept = new Dictionary<string, string>
        {
            ["log1"] = Log(@"C:\Temp\llamatree-check-0123456789ab", "12"), ["log2"] = Log(@"C:\Temp\llamatree-check-ba9876543210", "12"),
            ["names"] = new TestCount(Counting.Report, 1, 1, 0, [new TestSeen(new TestCase("Holds", "PoolTests"), TestResult.Failed), new TestSeen(new TestCase("Opens", "PoolTests"), TestResult.Passed)]).NamesText!,
        };
        EngineeringEvidence Evidence(string log, string? names = null) => new()
        {
            Outcome = CheckOutcome.Failed, LogRef = log,
            Steps = [new StepEvidence { Step = 0, Ran = true, ExitCode = 0, Outcome = StepOutcome.Passed }, new StepEvidence { Step = 1, Command = "dotnet test", Ran = true, ExitCode = 1, Outcome = StepOutcome.Failed, NamesRef = names }],
        };

        // By what the step printed, the baseline's part of the log left out, and the folder of the go with it.
        var (one, two) = (FailureIsolation.GoOf(Evidence("log1"), profile, kept.GetValueOrDefault), FailureIsolation.GoOf(Evidence("log2"), profile, kept.GetValueOrDefault));
        Assert.Equal(1, one.Failure!.Step);
        Assert.Equal(@".\src\Pool.cs: error CS0103: The name 'x' does not exist", Assert.Single(one.Failure.Named));
        Assert.Equal(["fatal: pool exhausted at 12"], one.Failure.Message);
        Assert.Equal(ProbeResult.Reproduced, FailureIsolation.Compare(one.Failure, two).Result);
        Assert.DoesNotContain("all good", FailureIsolation.StepOutput(kept["log1"], profile, 1));

        // By the failing tests where a report named them.
        var named = FailureIsolation.GoOf(Evidence("log1", "names"), profile, kept.GetValueOrDefault);
        Assert.Equal([new TestCase("Holds", "PoolTests").Line], named.Failure!.Tests);
        Assert.Contains("Holds", named.Failure.Words);

        // A go that passed, or couldn't be run, has no failing case.
        Assert.Null(FailureIsolation.GoOf(new EngineeringEvidence { Outcome = CheckOutcome.Incomplete, Note = "out of time" }, profile, kept.GetValueOrDefault).Failure);
        // And a log that is gone leaves the step and how it ended, which is not enough to call two failures the same.
        var bare = FailureIsolation.GoOf(Evidence("gone"), profile, kept.GetValueOrDefault);
        Assert.Equal((ProbeResult.Inconclusive, ProbeWhy.NotComparable), (FailureIsolation.Compare(bare.Failure!, bare).Result, FailureIsolation.Compare(bare.Failure!, bare).Why));
    }

    [Fact]
    public void The_tasks_searched_among_are_the_accepted_ones_that_changed_files_with_what_each_was_built_on()
    {
        static EngineeringTask T(string id, string kind, string? commit, params string[] on) => new() { Id = id, Title = id, Kind = kind, Status = WorkStatus.Accepted, OutputCommit = commit, DependsOn = [.. on] };
        var run = new EngineeringRun
        {
            Tasks =
            [
                T("A", TaskKind.Implementation, "a"), T("look", TaskKind.Review, null, "A"), T("B", TaskKind.Implementation, "b", "look"), T("C", TaskKind.Implementation, "c"),
                T("all", TaskKind.Integration, "i", "A", "B", "C"), T("mend", TaskKind.Fix, "m"),
                new EngineeringTask { Id = "D", Kind = TaskKind.Implementation, Status = WorkStatus.Failed, OutputCommit = "d" },
            ],
        };
        var tasks = FailureIsolation.TasksOf(run);

        Assert.Equal(["A", "B", "C", "mend"], tasks.Select(t => t.Id));
        Assert.Equal(["A"], tasks[1].DependsOn);                  // through the review in between
        Assert.Empty(tasks[2].DependsOn);
        Assert.Equal(["A", "B", "C"], tasks[3].DependsOn);        // a mending was built on the whole candidate
        Assert.Equal("b", tasks[1].Commit);
    }

    // ---------------------------------------------------------------- with real Git and a real check

    private sealed class Fixture : IDisposable
    {
        public readonly TempRepo Repo = new();
        public readonly TempFolder Data = new();
        public readonly CheckRunner Runner;
        public readonly EngineeringRun Run;

        /// <summary>
        /// The rule as a check any machine with the .NET SDK can run (the same on Windows, Linux and macOS): a project
        /// for "dotnet msbuild" that multiplies the two numbers and reports an error, as a compiler would, past eight.
        /// </summary>
        public static readonly CheckProfile Profile = new()
        {
            Id = "pool", Name = "Pool", Version = 1,
            Steps = [new CheckStep { Executable = "dotnet", Arguments = ["msbuild", "pool.proj", "-nologo", "-v:m", "-nodeReuse:false"], TimeoutSeconds = 300 }],
        };

        public Fixture()
        {
            Runner = new CheckRunner(new EngineeringStore(Data.Path));
            Repo.Commit(("workers.txt", "2\n"), ("connections.txt", "2\n"), ("notes.txt", "pool\n"), ("pool.proj", """
                <Project>
                  <Target Name="Check">
                    <PropertyGroup>
                      <Workers>$([System.IO.File]::ReadAllText('$(MSBuildProjectDirectory)/workers.txt').Trim())</Workers>
                      <Connections>$([System.IO.File]::ReadAllText('$(MSBuildProjectDirectory)/connections.txt').Trim())</Connections>
                      <Used>$([MSBuild]::Multiply($(Workers), $(Connections)))</Used>
                    </PropertyGroup>
                    <Error Condition="$(Used) &gt; 8" Code="POOL001" Text="The pool permits 8 connections and $(Used) are used." />
                    <Message Importance="high" Text="pool ok: $(Used) of 8 connections used" />
                  </Target>
                </Project>

                """));
            Run = new EngineeringRun { RunId = "run1", PlanRevision = 1, RepoIdentity = Repo.Root, BaseCommit = Head() };
        }

        public string Head() => Repo.Git("rev-parse", "HEAD").Trim();

        /// <summary>A commit that changes one file, on <paramref name="from"/>, and an accepted task that holds it.</summary>
        public string Work(string id, string file, string content, string? from = null, params string[] dependsOn)
        {
            Repo.Git("switch", "-q", "--detach", from ?? Run.BaseCommit);
            Repo.Commit((file, content));
            var tip = Head();
            Repo.Git("switch", "-q", "main");
            if (id.Length > 0) Run.Tasks.Add(new EngineeringTask { Id = id, Title = "Task " + id, Kind = TaskKind.Implementation, Status = WorkStatus.Accepted, OutputCommit = tip, DependsOn = [.. dependsOn] });
            return tip;
        }

        public void Dispose()
        {
            Repo.Dispose();
            Data.Dispose();
        }
    }

    [Fact]
    public async Task The_pool_of_eight_end_to_end_A_and_B_are_an_interaction_C_is_kept_and_the_repair_passes_as_a_candidate()
    {
        using var f = new Fixture();
        // A: four workers (4 x 2 = 8, allowed). B: three connections each (2 x 3 = 6, allowed). C: nothing to do with the pool.
        var (a, b, c) = (f.Work("A", "workers.txt", "4\n"), f.Work("B", "connections.txt", "3\n"), f.Work("C", "notes.txt", "pool, with notes\n"));
        var verifier = new Verifier(f.Runner);
        var candidate = await CandidateBuilder.CombineAsync(f.Repo.Root, [a, b, c]);
        Assert.Equal(CombineStatus.Clean, candidate.Status);
        var before = f.Repo.Snapshot();

        // Together they use twelve: the candidate's checks fail, and that is new.
        var failed = await verifier.CandidateAsync(f.Run, Fixture.Profile, candidate.Commit!, null, null, [], CancellationToken.None);
        Assert.Equal(CheckOutcome.Failed, failed.Outcome);
        Assert.Equal(FailureKind.NewRegression, FailureIsolation.KindOf(failed));

        var report = await FailureIsolation.DiagnoseAsync(f.Runner, f.Run, Fixture.Profile, failed, new IsolationBudget(MaxGoes: 8));

        Assert.Equal((IsolationStatus.Isolated, IsolationShape.Interaction), (report.Status, report.Shape));
        Assert.Equal(["A", "B"], report.Concerns);
        Assert.Equal(["C"], report.NotConcerned);
        Assert.True(report.SmallerAllPassed);
        // The identical tree failed the same way again, each task alone passed (the controls), and the pair failed.
        Assert.Equal(CheckOutcome.Failed, report.Rerun!.Outcome);
        Assert.Equal([("A", ProbeResult.Passed), ("B", ProbeResult.Passed), ("C", ProbeResult.Passed), ("A+B", ProbeResult.Reproduced)],
            report.Tried.Select(p => (string.Join("+", p.TaskIds), p.Result)));
        Assert.Equal(5, report.Goes);
        var again = report.Reproduction!;
        Assert.Equal([a, b], again.Commits);
        Assert.Equal("pool (version 1)", again.Check);
        Assert.Contains("error POOL001: The pool permits 8 connections and 12 are used.", Assert.Single(again.Failure.Named));
        Assert.Equal(["connections.txt", "workers.txt"], report.Files);
        // The reproduction is a commit of its own, kept for the run, and holds none of C's work.
        Assert.Equal(again.Commit, f.Repo.Git("rev-parse", again.KeptAs!).Trim());
        Assert.Equal("pool\n", f.Repo.Git("show", again.Commit + ":notes.txt"));
        // Nothing a diagnosis ran is evidence for the run, and nobody's folder was touched.
        Assert.False(report.IsFinalAcceptance);
        Assert.Empty(f.Run.Evidence);
        Assert.Equal(before, f.Repo.Snapshot());

        // The repair, by the owners it concerns: workers back to two, on the whole candidate. Checked as any candidate is, it passes,
        // with B's three connections and C's notes as they were.
        var repaired = f.Work("", "workers.txt", "2\n", candidate.Commit);
        var mended = await verifier.CandidateAsync(f.Run, Fixture.Profile, repaired, null, null, [], CancellationToken.None);
        Assert.Equal(CheckOutcome.Passed, mended.Outcome);
        Assert.Equal("3\n", f.Repo.Git("show", repaired + ":connections.txt"));
        Assert.Equal("pool, with notes\n", f.Repo.Git("show", repaired + ":notes.txt"));
    }

    [Fact]
    public async Task Real_commits_that_conflict_or_carry_another_tasks_work_are_not_a_combination()
    {
        using var f = new Fixture();
        var a = f.Work("A", "workers.txt", "4\n");
        var b = f.Work("B", "connections.txt", "3\n", from: a);              // built on A's commit, and the plan doesn't say so
        var c = f.Work("C", "workers.txt", "3\n");                            // changes the line A changes
        var d = f.Work("D", "notes.txt", "pool, with notes\n");
        var tasks = FailureIsolation.TasksOf(f.Run);
        var steps = FailureIsolation.Real(f.Runner, f.Run, Fixture.Profile, tasks);
        IsolationTask Of(string id) => tasks.Single(t => t.Id == id);

        var carried = await steps.Combine([Of("B")], CancellationToken.None);
        Assert.Equal((null, ProbeWhy.Invalid), (carried.Commit, carried.Why));
        Assert.Contains("holds the work of A", carried.Note);
        var conflict = await steps.Combine([Of("A"), Of("C")], CancellationToken.None);
        Assert.Equal((null, ProbeWhy.Conflict), (conflict.Commit, conflict.Why));
        Assert.Contains("workers.txt", conflict.Note);

        // The controls: B with the A it was built on, and two that have nothing in common.
        Assert.Equal(b, (await steps.Combine([Of("A"), Of("B")], CancellationToken.None)).Commit);
        var clean = await steps.Combine([Of("A"), Of("D")], CancellationToken.None);
        Assert.Equal(ProbeWhy.None, clean.Why);
        Assert.Equal(["notes.txt", "workers.txt"], await steps.Files!(clean.Commit!));
        Assert.NotEqual(c, d);
    }
}
