using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using Bench = LlamaTree.Tests.EngineeringReliabilityTests.Bench;
using Fixture = LlamaTree.Tests.EngineeringVerificationTests.Fixture;

namespace LlamaTree.Tests;

/// <summary>
/// The person's kept examples, through real runs: the booking example of the plan's Appendix A as a project
/// "dotnet msbuild" runs on any system, with the runs of a profile kept on disk, real Git, the real evaluator and the
/// tools as the agents call them (the bench of <see cref="EngineeringReliabilityTests"/>, which also reads the run
/// four ways after each step and holds them to each other). Only the agents are played. Where an order matters a
/// barrier holds one side back; nothing waits for time to pass.
/// </summary>
public class EngineeringExamplesRunTests
{
    /// <summary>Whether the bookings a–b and c–d overlap. <paramref name="rule"/>: the comparison ("&lt;=" counts bookings that only touch); null: never. A limits.props beside it that sets Off turns the rule off.</summary>
    private static string Booking(string? rule) => $"""
        <Project>
          <Import Project="$(MSBuildThisFileDirectory)limits.props" Condition="Exists('$(MSBuildThisFileDirectory)limits.props')" />
          <Target Name="Overlap" Returns="$(Overlaps)">
            <PropertyGroup>
              <Overlaps>false</Overlaps>
        {(rule == null ? "" : $"      <Overlaps Condition=\"'$(Off)' != 'true' And $(A) {rule} $(D) And $(C) {rule} $(B)\">true</Overlaps>\n")}    </PropertyGroup>
          </Target>
        </Project>

        """;

    /// <summary>The project's own test: the one case the person reported. <paramref name="asserts"/>: its condition for passing.</summary>
    private static string Suite(string asserts) => $"""
        <Project>
          <Target Name="Test">
            <MSBuild Projects="$(MSBuildProjectDirectory)/../booking.proj" Targets="Overlap" Properties="A=9;B=10;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Adjacent" /></MSBuild>
            <Error Condition="!({asserts})" Code="SUITE001" Text="assert not overlap(9, 10, 10, 11)" />
            <Message Importance="high" Text="1 passed" />
          </Target>
        </Project>

        """;

    internal const string Asserts = "'@(Adjacent)' == 'false'", Weakened = "'true' == 'true'";

    /// <summary>
    /// The evaluator, kept outside the repository: the person's four examples, each named, against the checkout it is
    /// given. It writes what each came to, by its name, to the file it is given for that ($(Report)): "held" once the
    /// example has been tried and holds, "failed" and an error when it doesn't, which ends it there.
    /// </summary>
    private const string Evaluator = """
        <Project>
          <Target Name="Accept">
            <WriteLinesToFile File="$(Report)" Lines="llamatree-examples 1" Overwrite="true" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=10;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Adjacent" /></MSBuild>
            <WriteLinesToFile File="$(Report)" Lines="failed adjacent" Condition="'@(Adjacent)' != 'false'" />
            <Error Condition="'@(Adjacent)' != 'false'" Code="ACCEPT" Text="adjacent" />
            <WriteLinesToFile File="$(Report)" Lines="held adjacent" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=10;B=11;C=9;D=10"><Output TaskParameter="TargetOutputs" ItemName="Reverse" /></MSBuild>
            <WriteLinesToFile File="$(Report)" Lines="failed reverse adjacent" Condition="'@(Reverse)' != 'false'" />
            <Error Condition="'@(Reverse)' != 'false'" Code="ACCEPT" Text="reverse adjacent" />
            <WriteLinesToFile File="$(Report)" Lines="held reverse adjacent" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=12;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Contained" /></MSBuild>
            <WriteLinesToFile File="$(Report)" Lines="failed contained" Condition="'@(Contained)' != 'true'" />
            <Error Condition="'@(Contained)' != 'true'" Code="ACCEPT" Text="contained" />
            <WriteLinesToFile File="$(Report)" Lines="held contained" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=10;C=11;D=12"><Output TaskParameter="TargetOutputs" ItemName="Separated" /></MSBuild>
            <WriteLinesToFile File="$(Report)" Lines="failed separated" Condition="'@(Separated)' != 'false'" />
            <Error Condition="'@(Separated)' != 'false'" Code="ACCEPT" Text="separated" />
            <WriteLinesToFile File="$(Report)" Lines="held separated" />
          </Target>
        </Project>

        """;

    private static readonly EvaluatorCommand Command = new("dotnet", ["msbuild", "{evaluator}/acceptance.proj", "-nologo", "-v:m", "-nodeReuse:false", "-p:Checkout={checkout}", "-p:Report={report}"], 300);

    /// <summary>One more example for the evaluator, as it has each of its own: tried, reported by its name as held or failed, and an error where it failed.</summary>
    private static string Tries(string item, string bookings, string expected, string name) =>
        $"    <MSBuild Projects=\"$(Checkout)/booking.proj\" Targets=\"Overlap\" Properties=\"{bookings}\"><Output TaskParameter=\"TargetOutputs\" ItemName=\"{item}\" /></MSBuild>\n"
        + $"    <WriteLinesToFile File=\"$(Report)\" Lines=\"failed {name}\" Condition=\"'@({item})' != '{expected}'\" />\n"
        + $"    <Error Condition=\"'@({item})' != '{expected}'\" Code=\"ACCEPT\" Text=\"{name}\" />\n"
        + $"    <WriteLinesToFile File=\"$(Report)\" Lines=\"held {name}\" />\n";

    /// <summary>The evaluator without what it does of the example <paramref name="name"/>, whose item is <paramref name="item"/>: not tried, and not reported.</summary>
    private static string Without(string evaluator, string item, string name) =>
        string.Join('\n', evaluator.Split('\n').Where(l => !l.Contains($"ItemName=\"{item}\"") && !l.Contains($"'@({item})'") && !l.Contains($"Lines=\"held {name}\"")));

    private static readonly AcceptanceExample[] Examples =
    [
        new("adjacent", "9-10 and 10-11 don't overlap"), new("reverse adjacent", "10-11 and 9-10 don't overlap"),
        new("contained", "9-12 and 10-11 overlap"), new("separated", "9-10 and 11-12 don't overlap"),
    ];

    /// <summary>
    /// The project. Its check is a command that runs the project's own test and writes a report of three tests by
    /// name, the third failed when that test fails; with lib.py not code it ends badly too, which is how the checks
    /// are seen to read the copy they are given (as in <see cref="EngineeringReliabilityTests"/>).
    /// </summary>
    internal static (string, string)[] Project(string? rule, string asserts) =>
    [
        ("booking.proj", Booking(rule)), ("tests/suite.proj", Suite(asserts)), ("notes.txt", "1\n"), ("lib.py", "x = 1\n"),
        ("report.junit.src", EngineeringReliabilityTests.Junit(cFails: false)), ("bad.junit.src", EngineeringReliabilityTests.Junit(cFails: true)),
        .. Fixture.Script("wrapper",
            "set R=report\nset E=0\nfindstr /c:\"@@@\" lib.py >nul && (echo lib.py: error: not code& set R=bad& set E=1)\ndotnet msbuild tests\\suite.proj -nologo -v:m -nodeReuse:false || (set R=bad& set E=1)\nif not exist out mkdir out\ntype !R!.junit.src > out\\report.junit\nexit /b !E!",
            "R=report; E=0\nif grep -q '@@@' lib.py; then echo 'lib.py: error: not code'; R=bad; E=1; fi\ndotnet msbuild tests/suite.proj -nologo -v:m -nodeReuse:false || { R=bad; E=1; }\nmkdir -p out && cat $R.junit.src > out/report.junit\nexit $E"),
    ];

    /// <summary>A run whose one check is the project's own test, with the person's examples of <paramref name="kind"/> (null: a run with none).</summary>
    internal static EngineeringStart Start(string? kind) => new("Let bookings that only touch stand side by side.",
        [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 1 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
        [EngineeringReliabilityTests.Checks()],
        Acceptance: kind == null ? null : new AcceptanceStart(kind, Command, Examples, Evaluator: [("acceptance.proj", Evaluator)]));

    /// <summary>The lead's plan: one task, which may change the rule, its test and the notes.</summary>
    internal static async Task PlanAsync(Bench b) => await b.OkAsync("lead", "engineering_plan", new
    {
        requestId = "plan-1", expectedPlanRevision = 0,
        tasks = new[] { new { key = "fix", title = "Fix the rule", allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = new[] { "booking.proj", "tests/suite.proj", "notes.txt" }, acceptance = new[] { "bookings that touch don't overlap" } } },
    });

    /// <summary>The run's <paramref name="n"/>th repair, once it is the latest one there is; its task and its go.</summary>
    private static (EngineeringTask Task, EngineeringAttempt? Attempt)? Mending(Bench b, int n) =>
        b.Run.Tasks.Where(t => t.Kind == TaskKind.Fix).ToList() is { } fixes && fixes.Count == n ? (fixes[^1], b.Run.Attempt(fixes[^1].CurrentAttemptId)) : null;

    private static async Task<(EngineeringTask Task, EngineeringAttempt Attempt)> MendingAsync(Bench b, int n)
    {
        await b.UntilAsync(() => Mending(b, n) is { Attempt: { SessionId: not null, Worktree: not null, Status: AttemptStatus.Running } } && b.Dispatch.Idle, $"repair {n} to be under way");
        var (task, attempt) = Mending(b, n)!.Value;
        return (task, attempt!);
    }

    /// <summary>The checks have failed on <paramref name="candidate"/> and its review is under way: the reviewer says what it found, and the run sends the result back by itself.</summary>
    private static async Task<JsonNode> ReviewedAsync(Bench b, string candidate, string request)
    {
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Failed && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } r && r.StartCommit == candidate && b.Dispatch.Idle,
            "the checks to fail and the review to start");
        var a = b.Attempt(b.Kind(TaskKind.Review));
        var seen = await b.OkAsync(a.SessionId!, "engineering_status", new { });
        await b.OkAsync(a.SessionId!, "engineering_submit", new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Read all of it.", verdict = EngineeringScheduler.Clean });
        return seen;
    }

    internal static void Write(EngineeringAttempt a, string file, string text) => File.WriteAllText(Path.Combine([a.Worktree!, .. file.Split('/')]), text);

    private static string ExamplesFile(Bench b, int version) => Path.Combine(new AcceptanceStore(b.Runs.Store).FolderOf(b.RunId, version), "acceptance.proj");

    // ---------------------------------------------------------------- Appendix A, through one run

    [Fact]
    public async Task A_weakened_test_and_a_constant_pass_the_projects_own_test_and_are_sent_back_by_the_kept_examples_and_the_fix_is_verified_and_held_to_them_again_when_they_change_and_on_a_moved_branch()
    {
        // The copies the checks and the examples are run in are made in a folder of this test's own, so that what the run leaves behind can be looked for exactly.
        using var own = new TempFolder();
        await using var b = await Bench.StartAsync(Start(AcceptanceKind.BugFix), Project("&lt;=", Asserts), holdExamples: true, scratch: own.Path);
        var sets = new AcceptanceStore(b.Runs.Store);
        // How many times the examples had been applied when each session was started.
        var appliedAtStart = new ConcurrentQueue<int>();
        b.Sessions.Refuse = _ => { appliedAtStart.Enqueue(b.Run.Behaviour.Count); return null; };

        // Kept when the run started, outside the repository and every worktree, and recorded in the run with its identity.
        var set = Assert.Single(b.Run.Acceptance);
        Assert.Equal((1, AcceptanceKind.BugFix, b.Run.BaseCommit), (set.Version, set.Kind, set.BaseCommit));
        Assert.Equal(set.Identity, sets.Latest(b.RunId)!.Identity);
        Assert.Null(AcceptanceStore.Misplaced(sets.FolderOf(b.RunId), [b.Repo.Root]));
        Assert.Null(sets.Changed(b.RunId, set));
        Assert.Equal("", b.Repo.Git("status", "--porcelain"));

        // ---- The starting commit: the examples are applied to it before any work is handed out.
        var held = b.Examples!;
        await held.ReachedAsync();
        await PlanAsync(b);
        Assert.Empty(b.Run.Behaviour);
        Assert.Empty(appliedAtStart);
        b.Examples = null;
        held.Open();
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Assert.Equal([1], appliedAtStart);   // the writer was started with the starting commit already judged
        var onBase = Assert.Single(b.Run.Behaviour);
        Assert.True((onBase.Role, onBase.Outcome, onBase.Example, onBase.Commit) == (BehaviourRole.Base, BehaviourOutcome.FailedExpectation, "adjacent", b.Run.BaseCommit), onBase.Message);
        var planned = await b.AgreeAsync("the plan", RunStatus.Active);
        Assert.Equal((OriginState.NotShown, 1), (planned.Decision.Behaviour, planned.Page["acceptance"]!["applied"]!.AsArray().Count));
        Assert.Equal(ExamplesLog(b, onBase), b.Runs.Store.ReadArtifact(b.RunId, planned.Page["logs"]!.AsArray().Single(l => l!["kind"]!.GetValue<string>() == EngineeringLogs.Examples)!["ref"]!.GetValue<string>()));

        // ---- Weakened: the test keeps its name and always passes. The project's own check ends well, and the kept examples send it back.
        var writer = b.Attempt("fix");
        Write(writer, "tests/suite.proj", Suite(Weakened));
        var weakened = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Failed && b.Dispatch.Idle, "the checks to fail");
        var first = await b.AgreeAsync("the weakened test", RunStatus.Verifying);
        Assert.Equal((CheckFact.Failed, ResultLabel.None, OriginState.Contradicted), (first.Decision.Checks, first.Decision.Label, first.Decision.Behaviour));
        Assert.All(first.All, t => Assert.Contains("adjacent", t));
        // The reviewer is shown what the work did to its own test. Its clean review doesn't outvote the examples: the result is sent back.
        var reviewer = await ReviewedAsync(b, weakened, "review-1");
        Assert.Contains(reviewer["task"]!["flags"]!.AsArray(), f => f!.GetValue<string>().StartsWith("In tests/suite.proj the work "));
        var (fix1, mending1) = await MendingAsync(b, 1);
        var weak = Assert.Single(b.Run.Evidence);
        Assert.True((weak.Outcome, weak.Steps![0].ExitCode) == (CheckOutcome.Failed, 0), weak.Note);   // its own command passed
        Assert.Contains("The example \"adjacent\" doesn't hold", weak.Note);
        Assert.Contains("9-10 and 10-11 don't overlap", weak.Note);
        Assert.Equal((BehaviourRole.Candidate, BehaviourOutcome.FailedExpectation, "adjacent"), (b.Run.Behaviour[^1].Role, b.Run.Behaviour[^1].Outcome, b.Run.Behaviour[^1].Example));
        // What it did to its own test is listed for the person and the reviewer: flagged, and not by itself why it failed.
        Assert.Contains(weak.Flags!, f => f.Path == "tests/suite.proj");
        Assert.DoesNotContain(weak.Reasons ?? [], r => weak.Flags!.Any(f => r.Contains(f.What, StringComparison.Ordinal)));
        Assert.Equal(1, b.Run.FixRound);
        Assert.Equal(weakened, mending1.StartCommit);
        await b.AgreeAsync("the weakened test, sent back", RunStatus.Verifying);

        // ---- Constant: "never overlaps", with the test as it was. Again the project's check passes, and the examples don't hold.
        Write(mending1, "tests/suite.proj", Suite(Asserts));
        Write(mending1, "booking.proj", Booking(null));
        var constant = await b.HandInAsync(fix1, "hand-2");
        await b.UntilAsync(() => b.Run.Evidence.Count == 2 && b.Kind(TaskKind.Verification).Status == WorkStatus.Failed && b.Dispatch.Idle, "the checks to fail");
        var second = await b.AgreeAsync("the constant", RunStatus.Verifying);
        Assert.Equal((CheckFact.Failed, ResultLabel.None, OriginState.Contradicted), (second.Decision.Checks, second.Decision.Label, second.Decision.Behaviour));
        await ReviewedAsync(b, constant, "review-2");
        var (fix2, mending2) = await MendingAsync(b, 2);
        Assert.Equal(2, b.Run.Evidence.Count);
        var flat = b.Run.Evidence[^1];
        Assert.True((flat.Outcome, flat.Steps![0].ExitCode, flat.CandidateCommit) == (CheckOutcome.Failed, 0, constant), flat.Note);
        Assert.Contains("The example \"contained\" doesn't hold", flat.Note);
        Assert.Equal((BehaviourRole.Repaired, BehaviourOutcome.FailedExpectation, "contained"), (b.Run.Behaviour[^1].Role, b.Run.Behaviour[^1].Outcome, b.Run.Behaviour[^1].Example));
        Assert.Equal(2, b.Run.FixRound);   // each sent back counts as a go at mending, under the one limit there is
        await b.AgreeAsync("the constant, sent back", RunStatus.Verifying);

        // ---- Fixed: the end of a booking is exclusive. The check passes, the examples hold, and once it is reviewed the run is verified.
        Write(mending2, "booking.proj", Booking("&lt;"));
        var fixedCommit = await b.HandInAsync(fix2, "hand-3");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } reviewing && reviewing.StartCommit == fixedCommit && b.Dispatch.Idle,
            "the checks to pass on the fix and its review to start");
        Assert.NotEqual(weakened, fixedCommit);
        Assert.True(b.Run.Evidence[^1].Outcome == CheckOutcome.Passed, b.Run.Evidence[^1].Note);
        Assert.Equal((BehaviourRole.Repaired, BehaviourOutcome.Passed, fixedCommit), (b.Run.Behaviour[^1].Role, b.Run.Behaviour[^1].Outcome, b.Run.Behaviour[^1].Commit));
        Assert.Equal(4, b.Run.Behaviour.Count);   // the starting commit once, and each result once
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-3");
        var verified = await b.AgreeAsync("the fix, reviewed", RunStatus.Verified);
        // (Its check is a script around msbuild: checks passed, the examples shown, and not verified for that alone.
        // Seen strictly, the same run is verified: the examples keep nothing from it now.)
        Assert.Equal((CheckFact.Passed, ResultLabel.ChecksPassed, OriginState.Shown, 2), (verified.Decision.Checks, verified.Decision.Label, verified.Decision.Behaviour, verified.Run.FixRound));
        SeenStrictly.ShortByOriginOnly(verified.Decision);
        Assert.Equal(ResultLabel.Verified, SeenStrictly.IfStrict(verified.Run).Label);
        Assert.Contains("\"adjacent\" didn't on the commit the run started from", verified.Decision.BehaviourWhy);
        Offers(verified, EngineeringBoard.Take(fixedCommit));
        // Each step of each go says what the examples show of the tree it ran on: the fourth fact of its origin.
        Assert.Equal([OriginState.Contradicted, OriginState.Contradicted, OriginState.Shown], verified.Run.Evidence.Select(e => e.Steps![0].Origin!.Behaviour.State));
        Assert.Equal(OriginState.Shown, verified.Page["evidence"]![2]!["steps"]![0]!["origin"]!["behaviour"]!["state"]!.GetValue<string>());

        // LlamaTree closes and starts again: the examples, and what applying them came to, are read back as they were, and nothing is applied again.
        await b.ReopenAsync();
        var reopened = await b.AgreeAsync("opened again", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, ResultLabel.Verified, OriginState.Shown, 4), (reopened.Decision.Label, SeenStrictly.IfStrict(reopened.Run).Label, reopened.Decision.Behaviour, reopened.Run.Behaviour.Count));
        Assert.Equal(verified.Page["acceptance"]!.ToJsonString(), reopened.Page["acceptance"]!.ToJsonString());

        // ---- Unchanged, the examples are not applied again, whatever is looked at: what was shown stays.
        await b.Dispatch.PumpAsync();
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal(4, b.Run.Behaviour.Count);
        Assert.Equal(ResultLabel.Verified, SeenStrictly.IfStrict((await b.AgreeAsync("looked at again, nothing changed", RunStatus.Verified)).Run).Label);

        // ---- The kept evaluator is changed on disk: it isn't run, what was shown no longer counts, and nothing is called verified.
        var kept = ExamplesFile(b, 1);
        var original = File.ReadAllText(kept);
        File.WriteAllText(kept, original.Replace("'@(Adjacent)' != 'false'", "'true' != 'true'"));
        await b.Dispatch.PumpAsync();
        await b.UntilAsync(() => b.Run.Behaviour.Count == 6 && b.Dispatch.Idle, "the changed files to be found");
        Assert.All(b.Run.Behaviour.TakeLast(2), e => Assert.True(e.Outcome == BehaviourOutcome.Broken && e.LogRef == null && e.Message!.EndsWith(" It wasn't run."), e.Message));
        var changed = await b.AgreeAsync("the kept evaluator changed on disk", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, ResultLabel.ChecksPassed, OriginState.NotShown), (changed.Decision.Label, SeenStrictly.IfStrict(changed.Run).Label, changed.Decision.Behaviour));
        Assert.Contains(changed.Decision.Notes, n => n.Contains("don't show that the result does what was asked"));
        // And it is found once: looked at again while still changed, nothing more is noted.
        await b.Dispatch.PumpAsync();
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal(6, b.Run.Behaviour.Count);
        // As kept again, the comparison is made again on both commits, and the result is verified by it.
        File.WriteAllText(kept, original);
        await b.Dispatch.PumpAsync();
        await b.UntilAsync(() => b.Run.Behaviour.Count == 8 && b.Dispatch.Idle, "the examples to be applied again");
        Assert.Equal([(BehaviourRole.Base, BehaviourOutcome.FailedExpectation), (BehaviourRole.Repaired, BehaviourOutcome.Passed)], b.Run.Behaviour.TakeLast(2).Select(e => (e.Role, e.Outcome)));
        Assert.Equal((ResultLabel.Verified, OriginState.Shown), ((await b.AgreeAsync("the kept evaluator as it was", RunStatus.Verified)) is { } again ? (SeenStrictly.IfStrict(again.Run).Label, again.Decision.Behaviour) : default));

        // ---- The person gives a new version: the first stays kept, nothing shown under it counts, and the new one is applied to both commits.
        var reapplied = b.Examples = b.Barrier();
        var newer = await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => new AcceptanceStart(current!.Kind, current.Command, [.. current.Examples, new AcceptanceExample("nested", "10-11 and 9-12 overlap")],
            Evaluator: [("acceptance.proj", Evaluator.Replace("  </Target>", Tries("Nested", "A=10;B=11;C=9;D=12", "true", "nested") + "  </Target>"))],
            Why: "A booking inside another has to be found whichever is given first."));
        await reapplied.ReachedAsync();
        Assert.Equal((2, 2), (newer.Version, b.Run.Acceptance.Count));
        Assert.NotEqual(set.Identity, newer.Identity);
        Assert.Equal(original, File.ReadAllText(kept));   // version 1 is where it was
        // Nothing is offered while the new version waits to be applied (review 4: until then the command stayed, and stayed for good where a version was never applied).
        var pending = await b.AgreeAsync("a new version of the examples, not applied yet", RunStatus.Verified, withheld: "Version 2 of the examples you gave for this run hasn't been applied to the result yet");
        Assert.Equal((ResultLabel.ChecksPassed, ResultLabel.ChecksPassed, OriginState.NotShown), (pending.Decision.Label, SeenStrictly.IfStrict(pending.Run).Label, pending.Decision.Behaviour));
        Assert.Contains("8 earlier results were made with other examples or another evaluator", pending.Decision.BehaviourWhy);
        Assert.Equal(2, pending.Page["acceptance"]!["stillToRun"]!.AsArray().Count);
        b.Examples = null;
        reapplied.Open();
        await b.UntilAsync(() => b.Run.Behaviour.Count == 10 && b.Dispatch.Idle, "the new version to be applied");
        Assert.All(b.Run.Behaviour.TakeLast(2), e => Assert.Equal((2, newer.Identity), (e.Version, e.Identity)));
        var held2 = await b.AgreeAsync("the new version applied", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, ResultLabel.Verified, OriginState.Shown), (held2.Decision.Label, SeenStrictly.IfStrict(held2.Run).Label, held2.Decision.Behaviour));
        Assert.Equal([false, false, false, false, false, false, false, false, true, true], held2.Page["acceptance"]!["applied"]!.AsArray().Select(a => a!["counts"]!.GetValue<bool>()));
        // Only the person's own versions are taken, each newer than the last and for this run's starting commit; and results under anything else say nothing.
        Assert.Equal(EngineeringScheduler.WrongExamples, (await b.Coordinator.SendAsync(new KeepAcceptance(set))).Code);
        Assert.Equal(EngineeringScheduler.WrongExamples, (await b.Coordinator.SendAsync(new KeepAcceptance(newer with { Version = 3, BaseCommit = fixedCommit }))).Code);
        Assert.Equal(EngineeringScheduler.WrongExamples, (await b.Coordinator.SendAsync(new RecordBehaviour([b.Run.Behaviour[^1] with { Identity = "another" }]))).Code);
        Assert.Equal(10, b.Run.Behaviour.Count);

        // ---- The branch moves: the same examples are applied to what would land on it.
        b.Repo.Commit(("moved.txt", "1\n"));
        await b.LandAsync();
        var landed = Assert.Single(b.Run.Landings);
        Assert.True(landed.Outcome == LandingOutcome.Passed, landed.Note);
        Assert.Equal((OriginState.Shown, 11), (landed.Behaviour, b.Run.Behaviour.Count));
        Assert.Equal((BehaviourRole.Landing, BehaviourOutcome.Passed, landed.Commit, landed.Tree, 2), (b.Run.Behaviour[^1].Role, b.Run.Behaviour[^1].Outcome, b.Run.Behaviour[^1].Commit, b.Run.Behaviour[^1].Tree, b.Run.Behaviour[^1].Version));
        var moved = await b.AgreeAsync("the branch moved, and the examples hold on what would land", RunStatus.Verified, landing: EngineeringBoard.Take(landed.Commit!));
        Assert.Equal(OriginState.Shown, moved.Page["take"]!["landing"]!["behaviour"]!.GetValue<string>());

        // It moves again, to something that turns the rule off: the project's own test still passes on the two together,
        // the examples don't hold on them, and nothing is offered to take.
        b.Repo.Commit(("limits.props", "<Project><PropertyGroup><Off>true</Off></PropertyGroup></Project>\n"));
        await b.LandAsync();
        var off = b.Run.Landings[^1];
        Assert.True(off.Outcome == LandingOutcome.NotPassed, off.Note);
        Assert.Contains("The example \"contained\" doesn't hold", off.Note);
        var offChecks = Assert.Single(b.Run.Evidence, e => e.AttemptId == "landing:" + off.Id);
        Assert.Equal((CheckOutcome.Failed, 0), (offChecks.Outcome, offChecks.Steps![0].ExitCode));
        Assert.Equal((BehaviourRole.Landing, BehaviourOutcome.FailedExpectation, "contained"), (b.Run.Behaviour[^1].Role, b.Run.Behaviour[^1].Outcome, b.Run.Behaviour[^1].Example));
        var refused = await b.AgreeAsync("the branch moved to where the examples don't hold", RunStatus.Verified, withheld: "contained");
        Assert.All(refused.All, t => Assert.DoesNotContain("git merge --ff-only", t));
        Assert.Equal((ResultLabel.ChecksPassed, ResultLabel.Verified, OriginState.Shown), (refused.Decision.Label, SeenStrictly.IfStrict(refused.Run).Label, refused.Decision.Behaviour));   // the run's own result is what it was

        // Nothing was left in the repository by any of it, and the kept files are as recorded.
        Assert.Equal("", b.Repo.Git("status", "--porcelain"));
        Assert.Null(sets.Changed(b.RunId, newer));
        // Every copy the examples were applied in is gone again, with its index: looked for in this test's own folder,
        // where nothing is another test's, so it is held exactly and without waiting. (It was looked for in the
        // machine's temporary folder, where another test's copy that outlived the wait failed this one.)
        Assert.Empty(Directory.GetFileSystemEntries(own.Path, "llamatree-examples-*"));
        Assert.True(b.Run.Behaviour.Count >= 11);   // the control: they were applied, each in a copy made there
    }

    // ---------------------------------------------------------------- examples that couldn't be applied are applied again, a bounded number of times (closing review)

    /// <summary>
    /// The result's files can't be read when the examples are to be applied to it (Git fails for a moment): what is
    /// kept of that go has no tree, so it says nothing of any tree. It isn't "applied": the examples are applied
    /// again by themselves, and then show what they show. Where Git fails every time, that is done a set number of
    /// times and no more, and every place says that the examples couldn't be applied and why, with nothing offered.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Examples_that_couldnt_be_applied_for_want_of_the_commits_files_are_applied_again_a_set_number_of_times_and_then_said_not_to_have_been(bool forGood)
    {
        await using var b = await Bench.StartAsync(Start(AcceptanceKind.BugFix), Project("&lt;=", Asserts));
        var fails = 0;
        b.Dispatch.Behaviour.Unread = commit => commit != b.Run.BaseCommit && (forGood || Interlocked.Increment(ref fails) == 1);
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Write(b.Attempt("fix"), "booking.proj", Booking("&lt;"));
        var candidate = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        int Unread() => b.Run.Behaviour.Count(e => e.Commit == candidate && e.Tree.Length == 0);

        if (!forGood)
        {
            await b.UntilAsync(() => b.Run.Behaviour.Any(e => e.Commit == candidate && e.Tree.Length > 0) && b.Dispatch.Idle, "the examples to be applied to the result again");
            Assert.Equal((1, BehaviourOutcome.Passed), (Unread(), b.Run.Behaviour.Last(e => e.Commit == candidate).Outcome));
            var applied = await b.AgreeAsync("the examples applied at the second go", RunStatus.Verified);
            Assert.Equal(OriginState.Shown, applied.Decision.Behaviour);
            Assert.Null(EngineeringBehaviour.Unheld(b.Run, null));
            Offers(applied, "git merge --ff-only " + candidate);
            return;
        }
        await b.UntilAsync(() => Unread() == EngineeringBehaviour.Tries && b.Dispatch.Idle, "the examples to be given up");
        await Task.Delay(TimeSpan.FromSeconds(1));
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal(EngineeringBehaviour.Tries, Unread());   // and no more, however often the run is looked at
        var given = await b.AgreeAsync("the examples given up", RunStatus.Verified, withheld: "LlamaTree tried 3 times");
        Assert.Equal(OriginState.NotShown, given.Decision.Behaviour);
        Assert.All(given.All, t => Assert.Contains("LlamaTree tried 3 times and doesn", t));
        Assert.All(given.All, t => Assert.Contains("That commit isn", t));   // why
        Assert.All(given.All, t => Assert.DoesNotContain("look at the run again in a moment", t));
        Assert.All(given.All, t => Assert.DoesNotContain("git merge --ff-only", t));
    }

    /// <summary>
    /// Git gives the result's tree and then can't write its files out: a folder's listing can't be read
    /// ("read-tree"), or a file's contents can't ("checkout-index"). The commit's files never got to the copy, so
    /// that is the same as its tree not being given: what is kept of the go has no tree, the examples are applied
    /// again a set number of times and no more, and then every place says they couldn't be applied and why, with
    /// nothing offered. (It was kept with the tree, as if the evaluator had run on it and got nowhere: not tried
    /// again, and the result offered to take with the examples never applied to it.)
    /// </summary>
    [Theory]
    [InlineData("tests", "read-tree")]
    [InlineData("booking.proj", "checkout-index")]
    public async Task Examples_whose_copy_of_the_commits_files_couldnt_be_written_out_are_applied_again_a_set_number_of_times_and_then_said_not_to_have_been(string lost, string fails)
    {
        await using var b = await Bench.StartAsync(Start(AcceptanceKind.BugFix), Project("&lt;=", Asserts));
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Write(b.Attempt("fix"), "booking.proj", Booking("&lt;"));
        Write(b.Attempt("fix"), "tests/suite.proj", Suite(Asserts) + "<!-- 9-10 and 10-11 -->\n");   // so that the result's tests folder is its own, and not the starting commit's too
        var candidate = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Run.Behaviour.Any(e => e.Commit == candidate && e.Outcome == BehaviourOutcome.Passed) && b.Dispatch.Idle, "the examples to hold on the result");
        Offers(await b.AgreeAsync("the examples applied, " + fails, RunStatus.Verified), "git merge --ff-only " + candidate);

        // The repository loses one thing only the result has: Git still gives the result's tree, and can't write its files out.
        var id = b.Repo.Git("rev-parse", "--verify", candidate + ":" + lost).Trim();
        var kept = Path.Combine(b.Repo.Root, ".git", "objects", id[..2], id[2..]);
        Assert.True(File.Exists(kept), $"{lost} of the result isn't kept as a file of its own in {b.Repo.Root}");
        File.SetAttributes(kept, FileAttributes.Normal);
        File.Delete(kept);
        Assert.Equal(40, b.Repo.Git("rev-parse", "--verify", candidate + "^{tree}").Trim().Length);   // the control: the tree is still given

        // The person gives the examples again, as a new version: applied to the starting commit, and to the result as far as that goes.
        var newer = await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => new AcceptanceStart(current!.Kind, current.Command, current.Examples, Evaluator: [("acceptance.proj", Evaluator)], Why: "Asked again as it was."));
        List<BehaviourEvidence> Gone() => [.. b.Run.Behaviour.Where(e => e.Version == newer.Version && e.Commit == candidate)];
        await b.UntilAsync(() => Gone().Count > 0 && b.Dispatch.Idle, "the new version to be applied to the result");
        Assert.All(Gone(), e => Assert.True((e.Outcome, e.Tree, e.LogRef) == (BehaviourOutcome.Broken, "", null), $"kept as if the examples had been applied to a tree: {e.Outcome} on \"{e.Tree}\" ({e.Message})"));
        await b.UntilAsync(() => Gone().Count == EngineeringBehaviour.Tries && b.Dispatch.Idle, "the examples to be given up");
        await Task.Delay(TimeSpan.FromSeconds(1));
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal(EngineeringBehaviour.Tries, Gone().Count);   // and no more, however often the run is looked at
        Assert.All(Gone(), e => Assert.True(EngineeringBehaviour.Unread(e) && e.Tree.Length == 0, e.Message));
        Assert.Equal((BehaviourRole.Base, BehaviourOutcome.FailedExpectation), b.Run.Behaviour.Last(e => e.Version == newer.Version && e.Commit == b.Run.BaseCommit) is { } onBase ? (onBase.Role, onBase.Outcome) : default);   // the control: the copies are made, where the files can be
        var given = await b.AgreeAsync("the examples given up, " + fails, RunStatus.Verified, withheld: "LlamaTree tried 3 times");
        Assert.Equal(OriginState.NotShown, given.Decision.Behaviour);
        Assert.All(given.All, t => Assert.Contains("LlamaTree tried 3 times and doesn", t));
        Assert.All(given.All, t => Assert.Contains("be written out to apply the examples to", t));   // why
        Assert.All(given.All, t => Assert.DoesNotContain("look at the run again in a moment", t));
        Assert.All(given.All, t => Assert.DoesNotContain("git merge --ff-only", t));
    }

    /// <summary>
    /// A finished bug fix is given its examples again, and this time the files of the commit the run started from
    /// can't be read, while the result's can and the examples hold on it. A bug fix is shown by the two together, so
    /// the examples are owed to the starting commit as they are to the result: nothing is offered while that is tried
    /// again, and where it fails every time every place says the examples couldn't be applied there and why. (The
    /// go with no tree was read as the evaluator getting nowhere on the starting commit, which waits for nothing: the
    /// result stayed offered to take.)
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Examples_that_couldnt_be_applied_to_the_starting_commit_leave_nothing_offered_though_they_hold_on_the_result(bool forGood)
    {
        await using var b = await Bench.StartAsync(Start(AcceptanceKind.BugFix), Project("&lt;=", Asserts));
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Write(b.Attempt("fix"), "booking.proj", Booking("&lt;"));
        var candidate = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Run.Behaviour.Any(e => e.Commit == candidate && e.Outcome == BehaviourOutcome.Passed) && b.Dispatch.Idle, "the examples to hold on the result");
        Offers(await b.AgreeAsync("the examples applied", RunStatus.Verified), "git merge --ff-only " + candidate);

        var fails = 0;
        b.Dispatch.Behaviour.Unread = commit => commit == b.Run.BaseCommit && (forGood || Interlocked.Increment(ref fails) == 1);
        var newer = await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => new AcceptanceStart(current!.Kind, current.Command, current.Examples, Evaluator: [("acceptance.proj", Evaluator)], Why: "Asked again as it was."));
        List<BehaviourEvidence> On(string commit) => [.. b.Run.Behaviour.Where(e => e.Version == newer.Version && e.Commit == commit)];
        if (!forGood)
        {
            await b.UntilAsync(() => On(b.Run.BaseCommit).Any(e => e.Tree.Length > 0) && On(candidate).Count > 0 && b.Dispatch.Idle, "the examples to be applied to the starting commit again");
            Assert.Equal([BehaviourOutcome.Broken, BehaviourOutcome.FailedExpectation], On(b.Run.BaseCommit).Select(e => e.Outcome));
            var applied = await b.AgreeAsync("the examples applied to the starting commit at the second go", RunStatus.Verified);
            Assert.Equal(OriginState.Shown, applied.Decision.Behaviour);
            Offers(applied, "git merge --ff-only " + candidate);
            return;
        }
        await b.UntilAsync(() => On(b.Run.BaseCommit).Count == EngineeringBehaviour.Tries && On(candidate).Count > 0 && b.Dispatch.Idle, "the examples to be given up on the starting commit");
        await Task.Delay(TimeSpan.FromSeconds(1));
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal(EngineeringBehaviour.Tries, On(b.Run.BaseCommit).Count);   // and no more, however often the run is looked at
        Assert.Equal(BehaviourOutcome.Passed, Assert.Single(On(candidate)).Outcome);   // the control: they hold on the result, and were applied to it once
        Assert.Contains("the commit the run started from", EngineeringBehaviour.Unheld(b.Run, null));
        var given = await b.AgreeAsync("the examples given up on the starting commit", RunStatus.Verified, withheld: "LlamaTree tried 3 times");
        Assert.Equal(OriginState.NotShown, given.Decision.Behaviour);
        Assert.All(given.All, t => Assert.Contains("be applied to the commit the run started from", t));
        Assert.All(given.All, t => Assert.Contains("That commit isn", t));   // why
        Assert.All(given.All, t => Assert.DoesNotContain("didn't get as far as an example", t.Replace("\\u0027", "'")));   // no evaluator ran there
        Assert.All(given.All, t => Assert.DoesNotContain("git merge --ff-only", t));
    }

    /// <summary>
    /// The branch moved by a commit that changes no file, so what would land has the result's very files under a
    /// commit of its own, and the examples held on both. The examples are given again: they hold on the result, and
    /// the files of what would land can't be read. That the files are the same doesn't make the result's pass a pass
    /// of what would land: the examples were to be applied to that commit, and that failed. It is tried again a set
    /// number of times, then said, and nothing is offered. (What the examples showed of a commit was read by its
    /// files alone, so the result's pass was taken for what would land, and the command to take it stayed.)
    /// </summary>
    [Fact]
    public async Task A_pass_on_the_result_isnt_taken_for_what_would_land_when_the_examples_couldnt_be_applied_to_that_though_its_files_are_the_same()
    {
        await using var b = await Bench.StartAsync(Start(AcceptanceKind.BugFix), Project("&lt;=", Asserts));
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Write(b.Attempt("fix"), "booking.proj", Booking("&lt;"));
        var candidate = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Run.Behaviour.Any(e => e.Commit == candidate && e.Outcome == BehaviourOutcome.Passed) && b.Dispatch.Idle, "the examples to hold on the result");
        b.Repo.Git("commit", "-q", "--allow-empty", "-m", "Nothing changed");
        await b.LandAsync();
        var landed = b.Run.Landings[^1];
        Assert.True(landed.Outcome == LandingOutcome.Passed && landed.Commit != candidate && landed.Tree == b.TreeOf(candidate), landed.Note);   // the control: another commit, the same files
        await b.UntilAsync(() => b.Run.Behaviour.Any(e => e.Commit == landed.Commit && e.Outcome == BehaviourOutcome.Passed) && b.Dispatch.Idle, "the examples to hold on what would land");
        var take = EngineeringBoard.Take(landed.Commit!);
        Offers(await b.AgreeAsync("the branch moved by nothing", RunStatus.Verified, landing: take), take);

        b.Dispatch.Behaviour.Unread = commit => commit == landed.Commit;
        var newer = await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => new AcceptanceStart(current!.Kind, current.Command, current.Examples, Evaluator: [("acceptance.proj", Evaluator)], Why: "Asked again as it was."));
        List<BehaviourEvidence> On(string commit) => [.. b.Run.Behaviour.Where(e => e.Version == newer.Version && e.Commit == commit)];
        await b.UntilAsync(() => On(landed.Commit!).Count == EngineeringBehaviour.Tries && On(candidate).Count > 0 && On(b.Run.BaseCommit).Count > 0 && b.Dispatch.Idle, "the examples to be given up on what would land");
        await Task.Delay(TimeSpan.FromSeconds(1));
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal(EngineeringBehaviour.Tries, On(landed.Commit!).Count);
        Assert.All(On(landed.Commit!), e => Assert.True(EngineeringBehaviour.Unread(e), e.Message));
        Assert.Equal((BehaviourOutcome.Passed, landed.Tree), Assert.Single(On(candidate)) is { } held ? (held.Outcome, held.Tree) : default);   // the control: the same files, and the examples hold on them under the result's commit
        var now = b.Run.Landings[^1];
        Assert.True(now.Behaviour == OriginState.NotShown, $"what would land is said to be {now.Behaviour}: {now.BehaviourWhy}");
        var given = await b.AgreeAsync("the examples given up on what would land", RunStatus.Verified, withheld: "LlamaTree tried 3 times");
        Assert.All(given.All, t => Assert.Contains("be applied to what would land on your branch", t));
        Assert.All(given.All, t => Assert.DoesNotContain("git merge --ff-only", t));
    }

    /// <summary>
    /// The look at the run that follows the keeping of a go with no tree comes while the applying that made it is
    /// still ending, as it does whenever the run's change is told before the one who sent it is answered. That look
    /// finds an applying under way and starts none; the applying then looks itself as it ends, so the examples are
    /// applied again then and not at whatever happens next in the run. Here nothing else happens: the run is looked at
    /// only when a go at the examples is kept, and at that very moment.
    /// </summary>
    [Fact]
    public async Task Examples_to_be_applied_again_are_applied_when_the_applying_before_ends_though_the_run_was_looked_at_while_it_was_ending()
    {
        using var repo = new TempRepo();
        using var data = new TempFolder();
        using var scratch = new TempFolder();
        repo.Commit(Project("&lt;=", Asserts));
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        EngineeringDispatch dispatch = null!;
        EngineeringRuns runs = null!;
        var (kept, looked) = (0, 0);
        runs = new EngineeringRuns(data.Path, null, c =>
        {
            // Not attached: this run is looked at when the test says, and at no other time.
            dispatch = new EngineeringDispatch(c, new EngineeringDispatchTests.Sessions { Coordinator = c }, new GitWorkspaces(), new LlamaTree.Teams.TeamSnapshots(), new CheckRunner(runs.Store, temp: scratch.Path));
            dispatch.Behaviour.Unread = _ => true;
            c.Committed += run =>
            {
                // Told of the change before whoever sent it is answered: the applying that sent this is still under way.
                if (run.Behaviour.Count == kept) return;
                kept = run.Behaviour.Count;
                var look = dispatch.PumpAsync();
                looked++;
                GC.KeepAlive(look);
            };
        });
        var id = (await runs.StartAsync("lead", repo.Root, Start(AcceptanceKind.BugFix))).RunId;
        var coordinator = runs.Of(id)!;
        try
        {
            await dispatch.PumpAsync();   // the run is this dispatcher's: the examples are applied to the commit it started from
            for (var until = DateTime.UtcNow.AddMinutes(2); !(coordinator.Run.Behaviour.Count > 0 && dispatch.Idle); await Task.Delay(20))
                Assert.True(DateTime.UtcNow < until, "the examples were never applied");
            Assert.All(coordinator.Run.Behaviour, e => Assert.True(EngineeringBehaviour.Unread(e) && e.Commit == coordinator.Run.BaseCommit, e.Message));
            Assert.True(coordinator.Run.Behaviour.Count == EngineeringBehaviour.Tries, $"the run is at rest with the examples applied {coordinator.Run.Behaviour.Count} time(s) and still to be applied to {EngineeringBehaviour.Needed(coordinator.Run).Count} commit(s)");
            Assert.Equal(EngineeringBehaviour.Tries, looked);   // the control: it was looked at as each go was kept, and only then
            Assert.Empty(EngineeringBehaviour.Needed(coordinator.Run));
        }
        finally
        {
            await coordinator.DisposeAsync();
        }
    }

    /// <summary>
    /// The kept evaluator was changed on disk, and the files of the commit the examples are to be applied to can't be
    /// read either. A go there never gets as far as finding the evaluator changed, so what is kept of it doesn't say
    /// "it wasn't run": it has no tree. Three such goes are the end of it, whatever else is true of the kept files:
    /// the run comes to rest. (That the kept files had changed and the last go didn't say so asked for one more go
    /// each time one was kept, and each go kept started the next, without end.) The run is looked at as each go is
    /// kept, at that very moment, as in the test above.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Three_goes_that_never_got_to_a_commits_files_are_the_end_of_it_though_the_kept_evaluator_was_changed_too(bool changedFirst)
    {
        using var repo = new TempRepo();
        using var data = new TempFolder();
        using var scratch = new TempFolder();
        repo.Commit(Project("&lt;=", Asserts));
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");
        EngineeringDispatch dispatch = null!;
        EngineeringRuns runs = null!;
        var kept = 0;
        runs = new EngineeringRuns(data.Path, null, c =>
        {
            dispatch = new EngineeringDispatch(c, new EngineeringDispatchTests.Sessions { Coordinator = c }, new GitWorkspaces(), new LlamaTree.Teams.TeamSnapshots(), new CheckRunner(runs.Store, temp: scratch.Path));
            dispatch.Behaviour.Unread = _ => true;
            c.Committed += run =>
            {
                if (run.Behaviour.Count == kept) return;
                kept = run.Behaviour.Count;
                GC.KeepAlive(dispatch.PumpAsync());
            };
        });
        var id = (await runs.StartAsync("lead", repo.Root, Start(AcceptanceKind.BugFix))).RunId;
        var coordinator = runs.Of(id)!;
        var evaluator = Path.Combine(new AcceptanceStore(runs.Store).FolderOf(id, 1), "acceptance.proj");
        void Change() => File.WriteAllText(evaluator, File.ReadAllText(evaluator).Replace("'@(Adjacent)' != 'false'", "'true' != 'true'"));
        async Task RestAsync()
        {
            // At rest, or past the end already: one go more than the set number is enough to say it didn't stop.
            for (var until = DateTime.UtcNow.AddMinutes(2); !(coordinator.Run.Behaviour.Count > EngineeringBehaviour.Tries || (coordinator.Run.Behaviour.Count > 0 && dispatch.Idle)); await Task.Delay(20))
                Assert.True(DateTime.UtcNow < until, "the run never came to rest");
        }
        try
        {
            if (changedFirst) Change();
            await dispatch.PumpAsync();
            await RestAsync();
            if (!changedFirst)
            {
                // Given up with the files as kept; found changed only then, and the run looked at again.
                Assert.Equal(EngineeringBehaviour.Tries, coordinator.Run.Behaviour.Count);
                Change();
                await dispatch.PumpAsync();
                await RestAsync();
            }
            Assert.NotNull(dispatch.Behaviour.Changed(coordinator.Run));   // the control: the kept files are found changed
            Assert.True(coordinator.Run.Behaviour.Count == EngineeringBehaviour.Tries, $"the examples were applied {coordinator.Run.Behaviour.Count} times and counting");
            Assert.All(coordinator.Run.Behaviour, e => Assert.True(EngineeringBehaviour.Unread(e) && !EngineeringBehaviour.NotRun(e), e.Message));
            Assert.True(dispatch.Idle);
            Assert.Empty(EngineeringBehaviour.Needed(coordinator.Run, dispatch.Behaviour.Changed(coordinator.Run)));
            Assert.Empty(EngineeringBehaviour.Needed(coordinator.Run));   // nor once the files are as kept again: only a new version has them applied
            // Looked at again, as often as one likes: nothing more.
            await dispatch.PumpAsync();
            await dispatch.PumpAsync();
            Assert.True(dispatch.Idle && coordinator.Run.Behaviour.Count == EngineeringBehaviour.Tries);
        }
        finally
        {
            await coordinator.DisposeAsync();
        }
    }

    /// <summary>
    /// What applying the examples came to couldn't be kept (the disk was full at that moment). Nothing of it is in
    /// the run, so it isn't done: the next time the run is looked at the examples are applied again.
    /// </summary>
    [Fact]
    public async Task Examples_whose_result_couldnt_be_kept_are_applied_again_the_next_time_the_run_is_looked_at()
    {
        await using var b = await Bench.StartAsync(Start(AcceptanceKind.BugFix), Project("&lt;=", Asserts), holdExamples: true);
        var held = b.Examples!;
        await held.ReachedAsync();
        var refused = 0;
        b.Refuse = run => run.Behaviour.Count > 0 && Interlocked.Increment(ref refused) == 1;
        b.Examples = null;
        held.Open();
        await b.UntilAsync(() => Volatile.Read(ref refused) >= 1 && b.Dispatch.Idle, "the save of what the examples showed to be refused");
        Assert.Empty(b.Run.Behaviour);
        // The run is looked at again: the lead plans.
        await PlanAsync(b);
        await b.UntilAsync(() => b.Run.Behaviour.Count == 1 && b.Attempt("fix") is { SessionId: not null } && b.Dispatch.Idle, "the examples to be applied again, and the writer to start");
        Assert.Equal((BehaviourRole.Base, b.Run.BaseCommit), (b.Run.Behaviour[0].Role, b.Run.Behaviour[0].Commit));
    }

    /// <summary>
    /// The evaluator's program isn't installed. The examples then show nothing, and nothing more is to be applied:
    /// the result can still be taken, and in every place (the page, the lead's tool, the record and the run's panel)
    /// it is called checks passed and not verified, with why. Behaviour as it was at the closing review, kept.
    /// </summary>
    [Fact]
    public async Task With_an_evaluator_that_isnt_installed_the_result_can_be_taken_and_every_place_says_it_isnt_verified_and_why()
    {
        var start = Start(AcceptanceKind.Feature);
        await using var b = await Bench.StartAsync(start with { Acceptance = start.Acceptance! with { Command = Command with { Executable = "llamatree-no-such-evaluator" } } }, Project("&lt;=", Asserts));
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Write(b.Attempt("fix"), "booking.proj", Booking("&lt;"));
        var candidate = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");

        Assert.All(b.Run.Behaviour, e => Assert.Equal(BehaviourOutcome.Broken, e.Outcome));
        Assert.Empty(EngineeringBehaviour.Needed(b.Run));   // nothing more is to be applied, so nothing is waited for
        Assert.Null(EngineeringBehaviour.Unheld(b.Run, null));
        var shown = await b.AgreeAsync("an evaluator that isn't installed", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, OriginState.NotShown, "Checks passed, not verified"), (shown.Decision.Label, shown.Decision.Behaviour, shown.Decision.Text));
        Assert.NotEqual(ResultLabel.Verified, SeenStrictly.IfStrict(shown.Run).Label);   // and the examples alone keep it from that
        var panel = b.Runs.PanelOf(b.Run).ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        foreach (var (where, text) in new[] { ("the page", shown.Page.ToJsonString()), ("the lead's tool", shown.View.ToJsonString()), ("the record", shown.Record.ToJsonString()), ("the record's text", shown.Text), ("the run's panel", panel) })
        {
            Assert.True(text.Contains("Checks passed, not verified", StringComparison.Ordinal), where + " doesn't call the result checks passed, not verified");
            Assert.True(text.Contains("on the path", StringComparison.Ordinal), where + " doesn't say that the evaluator isn't installed: " + (where == "the run's panel" ? text : ""));
            Assert.False(text.Contains("\"status\":\"verified\"", StringComparison.Ordinal), where + " says verified");
        }
        // It can be taken, as what it is.
        Offers(shown, "git merge --ff-only " + candidate);
    }

    /// <summary>
    /// The branch moves by a commit that changes no file, so what would land has the result's very files under
    /// another commit, and the examples are applied to it too. What there is to read of the examples on the result is
    /// still what the evaluator printed on the result's own commit: never the later go's on the other commit.
    /// </summary>
    [Fact]
    public async Task What_the_evaluator_printed_for_the_result_is_of_the_results_own_commit_though_another_commit_has_the_same_files()
    {
        await using var b = await Bench.StartAsync(Start(AcceptanceKind.BugFix), Project("&lt;=", Asserts));
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Write(b.Attempt("fix"), "booking.proj", Booking("&lt;"));
        var candidate = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var own = b.Run.Behaviour.Single(e => e.Commit == candidate);
        Assert.Equal((own.Commit, own.LogRef), (EngineeringBehaviour.About(b.Run)!.Commit, EngineeringBehaviour.About(b.Run)!.LogRef));

        b.Repo.Git("commit", "-q", "--allow-empty", "-m", "Nothing changed");
        await b.LandAsync();
        var landed = b.Run.Landings[^1];
        await b.UntilAsync(() => b.Run.Behaviour.Any(e => e.Commit == landed.Commit) && b.Dispatch.Idle, "the examples to be applied to what would land");
        var later = b.Run.Behaviour.Last(e => e.Commit == landed.Commit);
        // The control: another commit, the same files, applied later and with a log of its own.
        Assert.True(landed.Commit != candidate && later.Tree == own.Tree && later.LogRef != own.LogRef && b.Run.Behaviour.IndexOf(later) > b.Run.Behaviour.IndexOf(own), landed.Note);

        var about = EngineeringBehaviour.About(b.Run)!;
        Assert.Equal((candidate, own.LogRef), (about.Commit, about.LogRef));
    }

    private static string? ExamplesLog(Bench b, BehaviourEvidence e) => b.Runs.Store.ReadArtifact(b.RunId, e.LogRef!);
    private static void Offers(EngineeringReliabilityTests.Shown shown, string command) => Assert.All(shown.All, t => Assert.Contains(command, t));

    // ---------------------------------------------------------------- a failure the examples show, decided on, and the examples changed under the decision

    /// <summary>The evaluator with one more example, named <paramref name="name"/>: that the booking 10–11 inside 9–12 overlaps it.</summary>
    private static string WithNested(string name) => Evaluator.Replace("  </Target>", Tries("Nested", "A=10;B=11;C=9;D=12", "true", name) + "  </Target>");

    [Fact]
    public async Task A_result_that_breaks_an_example_is_a_known_failure_though_the_examples_show_no_bug_and_a_decision_or_an_offer_made_under_one_version_of_them_doesnt_stand_under_another()
    {
        // The rule is right on the starting commit, so the examples (of a bug fix) already hold there: they show no bug.
        // The work breaks the rule and weakens the project's own test so that it still passes.
        await using var b = await Bench.StartAsync(Start(AcceptanceKind.BugFix) with { Limits = new EngineeringLimits { FixRounds = 0 } }, Project("&lt;", Asserts));
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Write(b.Attempt("fix"), "booking.proj", Booking("&lt;="));
        Write(b.Attempt("fix"), "tests/suite.proj", Suite(Weakened));
        var broken = await b.HandInAsync(b.Task("fix"), "hand-1");

        // ---- The checks' own steps end well. The examples held on the starting commit and one doesn't on the result:
        // that is a failed check with its reason (it was "not shown", and the result went on to be offered).
        await ReviewedAsync(b, broken, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal([(BehaviourRole.Base, BehaviourOutcome.Passed), (BehaviourRole.Candidate, BehaviourOutcome.FailedExpectation)], b.Run.Behaviour.Select(e => (e.Role, e.Outcome)));
        var failed = await b.AgreeAsync("the result breaks an example that held before", RunStatus.NeedsDecision);
        Assert.Equal((CheckFact.Failed, ResultLabel.None, OriginState.Contradicted), (failed.Decision.Checks, failed.Decision.Label, failed.Decision.Behaviour));
        Assert.Contains("The example \"adjacent\" doesn't hold on this tree. It held on the commit the run started from.", failed.Decision.BehaviourWhy);
        Assert.Contains("The example \"adjacent\" doesn't hold", b.Run.Evidence[^1].Note);
        Assert.Equal(0, b.Run.Evidence[^1].Steps![0].ExitCode);
        Assert.Null(failed.Page["take"]);
        Assert.All(failed.All, t => Assert.DoesNotContain("git merge --ff-only", t));

        // The person begins to accept that failure as it is, and doesn't send it: what they were shown is bound to version 1 and what it shows.
        var checks = b.Kind(TaskKind.Verification);
        var draft = failed.Seen(checks);
        var v1 = Assert.Single(b.Run.Acceptance);
        Assert.Equal($"v1:{v1.Identity}:{OriginState.Contradicted}", draft["examples"]!.GetValue<string>());

        // ---- They give a new version instead (one more example). It is applied to both commits; the result fails it too.
        var v2 = await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => new AcceptanceStart(current!.Kind, current.Command, [.. current.Examples, new AcceptanceExample("nested", "10-11 and 9-12 overlap")],
            Evaluator: [("acceptance.proj", WithNested("nested"))], Why: "A booking inside another has to be found whichever is given first."));
        await b.UntilAsync(() => b.Run.Behaviour.Count == 4 && b.Dispatch.Idle, "the new version to be applied");
        var again = await b.AgreeAsync("a new version, which the result fails as well", RunStatus.NeedsDecision);
        Assert.Equal((2, OriginState.Contradicted), (v2.Version, again.Decision.Behaviour));
        // The approval drafted under version 1 isn't taken: it was of other examples than the result is held to now.
        var old = await b.Coordinator.SendAsync(b.Decision("accept", checks, draft, "Touching bookings may overlap for now."));
        Assert.Equal(EngineeringScheduler.StaleDecision, old.Code);
        Assert.Contains("the examples the result is held to, or what they show of it, have changed since you were shown it", old.Message);
        Assert.Null(b.Kind(TaskKind.Verification).Exception);
        var still = await b.AgreeAsync("the approval drafted under the earlier version refused", RunStatus.NeedsDecision);
        Assert.Equal(again.Decision.ToJson().ToJsonString(), still.Decision.ToJson().ToJsonString());
        // The control: decided on as it is shown now, it is taken, and the result is theirs to take, called what it is.
        var fresh = await b.Coordinator.SendAsync(b.Decision("accept", checks, still.Seen(checks), "Touching bookings may overlap for now."));
        Assert.True(fresh.Ok, fresh.Code + ": " + fresh.Message);
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var accepted = await b.AgreeAsync("the failure under version 2 accepted as it is", RunStatus.AcceptedWithException);
        Assert.Equal((ResultLabel.Accepted, OriginState.Contradicted), (accepted.Decision.Label, accepted.Decision.Behaviour));
        Assert.Equal($"v2:{v2.Identity}:{OriginState.Contradicted}", b.Kind(TaskKind.Verification).ExceptionFor!.Examples);
        Offers(accepted, EngineeringBoard.Take(broken));
        await b.LandAsync();
        var landed = Assert.Single(b.Run.Landings);
        Assert.Equal((LandingOutcome.AsItIs, broken, ResultLabel.Accepted), (landed.Outcome, landed.Commit, landed.Label));
        var offered = await b.AgreeAsync("checked against a branch that hasn't moved", RunStatus.AcceptedWithException, landing: EngineeringBoard.Take(broken));
        Offers(offered, EngineeringBoard.Take(broken));

        // ---- The run is over, and the examples change again: a third version, which the result fails too. What was
        // accepted was the failure under version 2. Nothing is offered under version 3, in any place, with the reason.
        var v3 = await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => new AcceptanceStart(current!.Kind, current.Command, [.. current.Examples.Take(4), new AcceptanceExample("inside", "10-11 and 9-12 overlap")],
            Evaluator: [("acceptance.proj", WithNested("inside"))], Why: "Named as the team names it."));
        await b.UntilAsync(() => b.Run.Behaviour.Count == 6 && b.Dispatch.Idle, "the third version to be applied");
        Assert.All(b.Run.Behaviour.TakeLast(2), e => Assert.Equal((3, v3.Identity), (e.Version, e.Identity)));
        var withheld = await b.AgreeAsync("a third version the result fails, after the run was over", RunStatus.AcceptedWithException, withheld: "Version 3 of the examples you gave for this run doesn't hold on the result");
        Assert.All(withheld.All, t => Assert.DoesNotContain("git merge --ff-only", t));
        Assert.All(withheld.All, t => Assert.Contains("adjacent", t));
        Assert.Equal(OriginState.Contradicted, withheld.Decision.Behaviour);
        Assert.False(EngineeringBehaviour.Accepted(b.Run));

        // The control: a version the result doesn't fail (the examples it breaks taken out). Nothing is contradicted, so
        // what was checked against the branch is offered again by the same command; and nothing is shown by it either.
        var v4 = await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => new AcceptanceStart(current!.Kind, current.Command, [Examples[2], Examples[3]],
            Evaluator: [("acceptance.proj", Without(Without(Evaluator, "Adjacent", "adjacent"), "Reverse", "reverse adjacent"))], Why: "Touching bookings are left out of it."));
        await b.UntilAsync(() => b.Run.Behaviour.Count == 8 && b.Dispatch.Idle, "the fourth version to be applied");
        Assert.All(b.Run.Behaviour.TakeLast(2), e => Assert.Equal((4, BehaviourOutcome.Passed), (e.Version, e.Outcome)));
        var back = await b.AgreeAsync("a fourth version the result doesn't fail", RunStatus.AcceptedWithException, landing: EngineeringBoard.Take(broken));
        Assert.Equal((4, OriginState.NotShown, ResultLabel.Accepted), (v4.Version, back.Decision.Behaviour, back.Decision.Label));
        Offers(back, EngineeringBoard.Take(broken));
    }

    // ---------------------------------------------------------------- what each kind of work asks, beside a run with no examples

    /// <summary>
    /// The same small change to a project whose rule is already right, under each kind of examples and under none. A
    /// bug fix whose examples already hold on the starting commit shows no fix, and isn't verified; a refactor and a
    /// feature are, and so is the run with no examples, exactly as before there were any. The project's check is a
    /// script around msbuild, so as it was run none of them is verified (nothing watched which code its tests loaded);
    /// <paramref name="label"/> is what each is called with that one thing seen strictly, which is where the examples decide.
    /// </summary>
    [Theory]
    [InlineData(null, ResultLabel.Verified, OriginState.NotApplicable)]
    [InlineData(AcceptanceKind.BugFix, ResultLabel.ChecksPassed, OriginState.NotShown)]
    [InlineData(AcceptanceKind.Refactor, ResultLabel.Verified, OriginState.Shown)]
    [InlineData(AcceptanceKind.Feature, ResultLabel.Verified, OriginState.Shown)]
    public async Task A_result_is_held_to_the_examples_as_its_kind_of_work_asks_and_a_run_with_none_is_what_it_was(string? kind, string label, string behaviour)
    {
        await using var b = await Bench.StartAsync(Start(kind), Project("&lt;", Asserts));
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Write(b.Attempt("fix"), "notes.txt", "2\n");
        var made = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        var shown = await b.AgreeAsync("reviewed", RunStatus.Verified);

        Assert.Equal((ResultLabel.ChecksPassed, behaviour, CheckFact.Passed, ReviewFact.Clean), (shown.Decision.Label, shown.Decision.Behaviour, shown.Decision.Checks, shown.Decision.Reviews));
        Assert.Equal((label, behaviour), (SeenStrictly.IfStrict(shown.Run).Label, SeenStrictly.IfStrict(shown.Run).Behaviour));
        if (label == ResultLabel.Verified) SeenStrictly.ShortByOriginOnly(shown.Decision);
        Assert.Equal(0, b.Run.FixRound);   // not shown is not a failed check: nothing is sent to be mended for it
        Assert.All(b.Run.Evidence, e => Assert.Equal(CheckOutcome.Passed, e.Outcome));
        Offers(shown, EngineeringBoard.Take(made));   // and the result can be taken either way, called what it is
        if (kind == null)
        {
            // Nothing is asked, kept or said of examples, and each step's fourth fact is what it always was.
            Assert.Empty(b.Run.Acceptance);
            Assert.Empty(b.Run.Behaviour);
            Assert.Null(shown.Page["acceptance"]);
            Assert.Null(shown.View["acceptance"]);
            Assert.Null(shown.Record["acceptance"]);
            Assert.False(Directory.Exists(new AcceptanceStore(b.Runs.Store).FolderOf(b.RunId)));
            Assert.All(b.Run.Evidence.SelectMany(e => e.Steps ?? []).Where(s => s.Origin != null), s => Assert.Equal(OriginState.NotApplicable, s.Origin!.Behaviour.State));
            Assert.DoesNotContain(shown.Decision.Notes, n => n.Contains("examples", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            Assert.Equal(kind == AcceptanceKind.BugFix ? 1 : 0, shown.Decision.Notes.Count(n => n.Contains("The examples you gave for this run don't show")));
            if (kind == AcceptanceKind.BugFix) Assert.Contains("already hold on the commit the run started from", shown.Decision.BehaviourWhy);
            Assert.Equal([BehaviourRole.Base, BehaviourRole.Candidate], b.Run.Behaviour.Select(e => e.Role));
            Assert.All(b.Run.Behaviour, e => Assert.Equal(BehaviourOutcome.Passed, e.Outcome));
        }
    }

    // ---------------------------------------------------------------- what the evaluator reported of each example, said the same in every place

    /// <summary>
    /// One run, its result held in turn to five evaluators: one that reports every example as holding, one that
    /// reports one of two, one that only ends well, one that reports an example as failing and ends with 0, and one
    /// that reports an example twice. Each time the window's page, the lead's engineering_status, record.json and
    /// record.md say the same of it, in the same numbers and the same words; only the first is the examples shown,
    /// and only under the first could the result be verified.
    /// </summary>
    [Fact]
    public async Task What_an_evaluator_reported_of_each_example_is_said_the_same_in_the_window_the_leads_tool_and_both_forms_of_the_record()
    {
        await using var b = await Bench.StartAsync(Start(AcceptanceKind.Feature), Project("&lt;", Asserts));
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Write(b.Attempt("fix"), "notes.txt", "2\n");
        var made = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        var take = EngineeringBoard.Take(made);
        var applied = 0;

        async Task<EngineeringReliabilityTests.Shown> Said(string step, string text, string state, int reported, int of, string shows, bool takeable)
        {
            applied += 2;   // the starting commit, and the result
            await b.UntilAsync(() => b.Run.Behaviour.Count == applied && b.Dispatch.Idle, step + ": the examples to be applied");
            var shown = await b.AgreeAsync(step, EngineeringScheduler.Status(b.Run), withheld: takeable ? null : "doesn't hold on the result");
            var line = "What the evaluator reported on the result: " + text;
            foreach (var (where, kept) in new[] { ("the window", shown.Page["acceptance"]!), ("engineering_status", shown.View["acceptance"]!), ("record.json", shown.Record["acceptance"]!) })
            {
                var tally = kept["tally"]!;
                Assert.True((text, state, reported, of, line) == (tally["text"]!.GetValue<string>(), tally["state"]!.GetValue<string>(), tally["reported"]!.GetValue<int>(), tally["examples"]?.GetValue<int>() ?? 0, kept["reportLine"]!.GetValue<string>()),
                    $"{step}: {where} says {tally.ToJsonString()} and \"{kept["reportLine"]}\"");
                // The go on the result itself, in the list of every time the examples were applied: the same count, and its line ends in the same words.
                var last = kept["applied"]!.AsArray()[^1]!;
                Assert.Equal((tally.ToJsonString(), true), (last["tally"]!.ToJsonString(), last["text"]!.GetValue<string>().EndsWith("): " + text, StringComparison.Ordinal)));
            }
            Assert.Contains(line, shown.Text);   // record.md, under what the examples are said to show
            Assert.Contains($"- Version {b.Run.Acceptance[^1].Version} on the result ({made[..10]}): {text}", shown.Text);
            Assert.Equal((shows, state), (shown.Decision.Behaviour, shown.Decision.Examples!.State));
            // Only every example reported as holding is the examples holding, anywhere; and only that could be verified.
            Assert.Equal(state == BehaviourOutcome.Passed, shown.All.Any(t => t.Contains("kept examples hold")));
            Assert.Equal(state == BehaviourOutcome.Passed ? ResultLabel.Verified : ResultLabel.ChecksPassed, SeenStrictly.IfStrict(shown.Run).Label);
            if (takeable) Offers(shown, take);
            else Assert.All(shown.All, t => Assert.DoesNotContain("git merge --ff-only", t));
            return shown;
        }
        Task Give(IReadOnlyList<AcceptanceExample> examples, string evaluator, string why) =>
            b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => new AcceptanceStart(current!.Kind, current.Command, examples, Evaluator: [("acceptance.proj", evaluator)], Why: why));
        AcceptanceExample[] two = [Examples[0], Examples[2]];   // adjacent, contained
        var onlyAdjacent = Without(Without(Without(Evaluator, "Reverse", "reverse adjacent"), "Contained", "contained"), "Separated", "separated");
        var both = Without(Without(Evaluator, "Reverse", "reverse adjacent"), "Separated", "separated");

        // Every example reported as holding: shown, 4 of 4.
        await Said("complete and held", "4 of 4 reported: 4 held, 0 failed.", BehaviourOutcome.Passed, 4, 4, OriginState.Shown, takeable: true);

        // Two examples, and an evaluator that tries and reports one: 1 of 2 reported. Not shown; the result can still be taken, called what it is.
        await Give(two, onlyAdjacent, "Two examples, one of them tried.");
        var partial = await Said("one of two reported", "1 of 2 reported: 1 held, 0 failed. Not reported: \"contained\".", BehaviourOutcome.Insufficient, 1, 2, OriginState.NotShown, takeable: true);
        Assert.Contains(partial.Decision.Notes, n => n.Contains("The examples you gave for this run don't show that the result does what was asked") && n.Contains("1 of 2 reported"));

        // An evaluator that only ends well: said as that, in the one wording.
        await Give(two, "<Project>\n  <Target Name=\"Accept\">\n    <Message Importance=\"high\" Text=\"all good\" />\n  </Target>\n</Project>\n", "An evaluator that reports nothing.");
        var unreported = await Said("ended well, nothing reported", "The evaluator ended well. It did not report each example.", BehaviourOutcome.EndedWell, 0, 0, OriginState.NotShown, takeable: true);
        Assert.All(b.Run.Behaviour.TakeLast(2), e => Assert.Equal((BehaviourOutcome.EndedWell, 0, null), (e.Outcome, e.ExitCode, e.Report)));
        Assert.Contains(unreported.Decision.Notes, n => n.Contains("The evaluator ended well. It did not report each example."));

        // An example reported as failing by an evaluator that ends with 0: a failure all the same, and nothing is offered.
        await Give(two, both.Replace("'@(Contained)' != 'true'", "'@(Contained)' != 'false'").Replace("<Error Condition=\"'@(Contained)' != 'false'\" Code=\"ACCEPT\" Text=\"contained\" />", "").Replace("<WriteLinesToFile File=\"$(Report)\" Lines=\"held contained\" />", "<WriteLinesToFile File=\"$(Report)\" Lines=\"held contained\" Condition=\"'@(Contained)' == 'false'\" />"),
            "An evaluator that expects the other thing of the second, and ends well whatever it finds.");
        var failed = await Said("an example reported as failing, ended with 0", "2 of 2 reported: 1 held, 1 failed (\"contained\").", BehaviourOutcome.FailedExpectation, 2, 2, OriginState.Contradicted, takeable: false);
        Assert.All(b.Run.Behaviour.TakeLast(2), e => Assert.Equal((BehaviourOutcome.FailedExpectation, 0, "contained"), (e.Outcome, e.ExitCode, e.Example)));

        // An example reported twice: nothing of the report is counted.
        await Give(two, both.Replace("  </Target>", "    <WriteLinesToFile File=\"$(Report)\" Lines=\"held adjacent\" />\n  </Target>"), "An evaluator that reports the first twice.");
        await Said("an example reported twice", "The evaluator's report of the examples isn't counted: \"adjacent\" is in it twice.", BehaviourOutcome.Insufficient, 0, 2, OriginState.NotShown, takeable: true);
    }

    /// <summary>
    /// One run whose result fails two of three examples, held to them as a new feature and then as a refactor (one of
    /// the two fails on the starting commit too, so only the other is the change's). The evaluator reports the two
    /// in another order than the examples are declared in. Each time the window's page, the lead's
    /// engineering_status, record.json and record.md give the same state, the same sentence with the same names in
    /// the same order, and the same counts with the same names in the same order.
    /// </summary>
    [Fact]
    public async Task Several_failing_examples_are_named_and_counted_the_same_in_the_window_the_leads_tool_and_both_forms_of_the_record()
    {
        // The starting commit lets bookings that only touch overlap ("adjacent" fails there); its own test doesn't mind.
        await using var b = await Bench.StartAsync(Start(null), Project("&lt;=", Weakened));
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        // The writer's change: only bookings that touch overlap. "adjacent" still fails, and "contained" fails now.
        Write(b.Attempt("fix"), "booking.proj", "<Project>\n  <Target Name=\"Overlap\" Returns=\"$(Overlaps)\">\n    <PropertyGroup>\n      <Overlaps>false</Overlaps>\n      <Overlaps Condition=\"$(B) == $(C)\">true</Overlaps>\n    </PropertyGroup>\n  </Target>\n</Project>\n");
        var made = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");

        // Declared as separated, contained, adjacent; reported as contained, adjacent, separated; each reported whatever it came to, and the evaluator ends with 0.
        AcceptanceExample[] three = [Examples[3], Examples[2], Examples[0]];
        static string Reports(string item, string bookings, string expected, string name) =>
            $"    <MSBuild Projects=\"$(Checkout)/booking.proj\" Targets=\"Overlap\" Properties=\"{bookings}\"><Output TaskParameter=\"TargetOutputs\" ItemName=\"{item}\" /></MSBuild>\n"
            + $"    <WriteLinesToFile File=\"$(Report)\" Lines=\"failed {name}\" Condition=\"'@({item})' != '{expected}'\" />\n"
            + $"    <WriteLinesToFile File=\"$(Report)\" Lines=\"held {name}\" Condition=\"'@({item})' == '{expected}'\" />\n";
        var evaluator = "<Project>\n  <Target Name=\"Accept\">\n    <WriteLinesToFile File=\"$(Report)\" Lines=\"llamatree-examples 1\" Overwrite=\"true\" />\n"
            + Reports("Contained", "A=9;B=12;C=10;D=11", "true", "contained") + Reports("Adjacent", "A=9;B=10;C=10;D=11", "false", "adjacent") + Reports("Separated", "A=9;B=10;C=11;D=12", "false", "separated")
            + "  </Target>\n</Project>\n";

        async Task<EngineeringReliabilityTests.Shown> Said(string step, int version, string state, string said, string counted, string[] failed, bool onBase)
        {
            await b.UntilAsync(() => b.Run.Behaviour.Any(e => e.Version == version && e.Commit == made) && (!onBase || b.Run.Behaviour.Any(e => e.Version == version && e.Commit == b.Run.BaseCommit)) && b.Dispatch.Idle, step + ": the examples to be applied");
            var shown = await b.AgreeAsync(step, EngineeringScheduler.Status(b.Run), withheld: $"Version {version} of the examples you gave for this run doesn't hold on the result");
            foreach (var (where, all) in new[] { ("the window", (JsonNode)shown.Page), ("engineering_status", shown.View), ("record.json", shown.Record) })
            {
                var (kept, decision) = (all["acceptance"]!, all["decision"]!);
                var tally = kept["tally"]!;
                Assert.True((state, said, counted, "What the evaluator reported on the result: " + counted) == (kept["state"]!.GetValue<string>(), kept["said"]!.GetValue<string>(), tally["text"]!.GetValue<string>(), kept["reportLine"]!.GetValue<string>()),
                    $"{step}: {where} says {kept["state"]}: {kept["said"]} / {tally.ToJsonString()}");
                Assert.Equal(failed, tally["failed"]!.AsArray().Select(n => n!.GetValue<string>()));
                // What the window's lines are made of (EngineeringChecks.examplesLines puts these three out as they are; tests/web/engineering-checks.test.js holds it to that with these strings).
                Assert.Equal("contradicted", kept["stateText"]!.GetValue<string>());
                Assert.Equal((BehaviourOutcome.FailedExpectation, 3, 3, 1), (tally["state"]!.GetValue<string>(), tally["examples"]!.GetValue<int>(), tally["reported"]!.GetValue<int>(), tally["held"]!.AsArray().Count));
                Assert.Equal((state, said, tally.ToJsonString()), (decision["behaviour"]!.GetValue<string>(), decision["behaviourWhy"]!.GetValue<string>(), decision["tally"]!.ToJsonString()));
            }
            // record.md: the same sentence and the same count, as text.
            Assert.Contains(said, shown.Text);
            Assert.Contains("What the evaluator reported on the result: " + counted, shown.Text);
            Assert.Equal((state, said), (shown.Decision.Behaviour, shown.Decision.BehaviourWhy));
            Assert.All(shown.All, t => Assert.DoesNotContain("git merge --ff-only", t));
            Assert.Equal(ResultLabel.ChecksPassed, SeenStrictly.IfStrict(shown.Run).Label);
            return shown;
        }
        const string Counted = "3 of 3 reported: 1 held, 2 failed (\"contained\", \"adjacent\").";

        // A new feature: both failures are the result's, named in the one order.
        await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, _ => new AcceptanceStart(AcceptanceKind.Feature, Command, three, Evaluator: [("acceptance.proj", evaluator)]));
        var feature = await Said("a feature failing two of three", 1, OriginState.Contradicted, "The examples \"adjacent\", \"contained\" don't hold on this tree.", Counted, ["contained", "adjacent"], onBase: false);
        Assert.Equal((BehaviourOutcome.FailedExpectation, 0), (feature.Run.Behaviour[^1].Outcome, feature.Run.Behaviour[^1].ExitCode));

        // A refactor: "adjacent" fails on the starting commit too, so it isn't the change's; "contained" is, and is the one named. The counts are of the result's go, as before.
        await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => new AcceptanceStart(AcceptanceKind.Refactor, current!.Command, three, Evaluator: [("acceptance.proj", evaluator)], Why: "Held as a refactor."));
        var refactor = await Said("a refactor with one failure of its own", 2, OriginState.Contradicted, "The example \"contained\" doesn't hold on this tree. It held on the commit the run started from. 2 earlier results were made with other examples or another evaluator and aren't counted.", Counted, ["contained", "adjacent"], onBase: true);
        var there = refactor.Run.Behaviour.Last(e => e.Version == 2 && e.Commit == b.Run.BaseCommit);
        Assert.Equal((BehaviourOutcome.FailedExpectation, "3 of 3 reported: 2 held, 1 failed (\"adjacent\")."), (there.Outcome, ExampleTally.Of(there).Text));
    }

    // ---------------------------------------------------------------- the same examples given again as a new version, to a run that is over (review 4)

    [Fact]
    public async Task The_same_examples_given_again_as_a_new_version_are_applied_again_and_nothing_is_offered_to_take_while_a_version_waits_to_be_applied()
    {
        // A run with no examples, and over: its rule lets bookings that only touch overlap, and its own test doesn't mind.
        await using var b = await Bench.StartAsync(Start(null), [.. Project("&lt;=", Weakened), ("tools/acceptance.proj", Evaluator)]);
        await PlanAsync(b);
        await b.UntilAsync(() => b.Attempt("fix") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        Write(b.Attempt("fix"), "notes.txt", "2\n");
        var made = await b.HandInAsync(b.Task("fix"), "hand-1");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the review to start");
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        var take = EngineeringBoard.Take(made);
        Offers(await b.AgreeAsync("over, with no examples", RunStatus.Verified), take);   // a run with no examples is offered as it always was

        // Version 1, as the window sends it (engineering.acceptance), held at the moment it is about to be applied.
        var gate = b.Barrier();
        b.Dispatch.BeforeExamples = _ => gate.HoldAsync();
        const string Line = "dotnet msbuild {evaluator}/acceptance.proj -nologo -v:m -nodeReuse:false -p:Checkout={checkout} -p:Report={report}";
        var v1 = await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => EngineeringBehaviour.Read(Message(new
        {
            acceptanceKind = AcceptanceKind.Feature, acceptanceCommand = Line, acceptanceFiles = "tools/acceptance.proj", acceptanceExamples = "adjacent: 9-10 and 10-11 don't overlap",
        }), current));
        await gate.ReachedAsync();
        // Kept and not applied yet: what is offered hasn't been held to it, so nothing is offered, and every place says what it waits for.
        var waiting = await b.AgreeAsync("version 1 kept, and not applied yet", EngineeringScheduler.Status(b.Run), withheld: "Version 1 of the examples you gave for this run hasn't been applied to the result yet");
        Assert.All(waiting.All, t => Assert.DoesNotContain("git merge --ff-only", t));
        Assert.Contains("LlamaTree applies it by itself", EngineeringBoard.Offer(b.Run, b.Runs.Sight(b.RunId))!.Withheld);

        // Applied, the result fails it: nothing is offered, now for that.
        gate.Open();
        b.Dispatch.BeforeExamples = null;
        await b.UntilAsync(() => b.Run.Behaviour.Any(e => e.Version == 1 && e.Commit == made) && b.Dispatch.Idle, "version 1 to be applied to the result");
        var failed = await b.AgreeAsync("version 1 doesn't hold", EngineeringScheduler.Status(b.Run), withheld: "Version 1 of the examples you gave for this run doesn't hold on the result");
        Assert.All(failed.All, t => Assert.DoesNotContain("git merge --ff-only", t));

        // The very same examples again, as version 2, with a reason: the window's own message once more.
        var v2 = await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => EngineeringBehaviour.Read(Message(new { acceptanceExamples = "adjacent: 9-10 and 10-11 don't overlap", acceptanceWhy = "The same, asked again." }), current));
        Assert.Equal((2, v1.Identity), (v2.Version, v2.Identity));
        // At no moment from here on is the command back: version 2 waits to be applied, and then doesn't hold either.
        Assert.Null(EngineeringBoard.Offer(b.Run, b.Runs.Sight(b.RunId))!.Command);
        await b.UntilAsync(() => b.Run.Behaviour.Any(e => e.Version == 2 && e.Commit == made) && b.Dispatch.Idle, "version 2 to be applied to the result, though its contents are version 1's");
        Assert.Equal(OriginState.Contradicted, ResultDecision.Of(b.Run).Behaviour);
        var again = await b.AgreeAsync("version 2 doesn't hold", EngineeringScheduler.Status(b.Run), withheld: "Version 2 of the examples you gave for this run doesn't hold on the result");
        Assert.All(again.All, t => Assert.DoesNotContain("git merge --ff-only", t));
    }

    // ---------------------------------------------------------------- as the window sends them

    private static JsonElement Message(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement;

    [Fact]
    public void The_examples_are_read_from_what_the_window_sends_and_what_cant_be_meant_is_refused_in_words()
    {
        // Nothing of them sent: a run with no examples.
        Assert.Null(EngineeringBehaviour.Read(Message(new { goal = "x" })));

        var read = EngineeringBehaviour.Read(Message(new
        {
            acceptanceKind = "bug-fix", acceptanceCommand = "node {evaluator}/accept.js {checkout}", acceptanceFiles = "accept.js\n\n  data/cases.json  \n",
            acceptanceExamples = "adjacent: 9-10 and 10-11 don't overlap\n\ncontained\n",
        }))!;
        Assert.Equal((AcceptanceKind.BugFix, "node", 300), (read.Kind, read.Command.Executable, read.Command.TimeoutSeconds));
        Assert.Equal(["{evaluator}/accept.js", "{checkout}"], read.Command.Arguments);
        Assert.Equal([new AcceptanceExample("adjacent", "9-10 and 10-11 don't overlap"), new AcceptanceExample("contained", "")], read.Examples);
        Assert.Equal(["accept.js", "data/cases.json"], read.Paths);

        // Each thing that can't be meant is refused with what to do, and nothing is made into something else.
        void Refused(object msg, string words, AcceptanceSet? current = null) => Assert.Contains(words, Assert.Throws<ArgumentException>(() => EngineeringBehaviour.Read(Message(msg), current)).Message);
        Refused(new { acceptanceKind = "tidy", acceptanceCommand = "node a.js", acceptanceExamples = "a: b" }, "what kind of work");
        Refused(new { acceptanceKind = "feature", acceptanceExamples = "a: b" }, "Give the command");
        Refused(new { acceptanceKind = "feature", acceptanceCommand = "node a.js" }, "at least one example");
        Refused(new { acceptanceKind = "feature", acceptanceCommand = "node a.js", acceptanceExamples = "a: b\na: c" }, "the same name");
        Refused(new { acceptanceKind = "feature", acceptanceCommand = "node a.js", acceptanceExamples = string.Join("\n", Enumerable.Range(0, 21).Select(i => "e" + i)) }, "up to 20 examples");
        Refused(new { acceptanceKind = "feature", acceptanceCommand = "node a.js", acceptanceExamples = "a: b", acceptanceSeconds = 0 }, "from 1 to 3600 seconds");

        // A new version takes what isn't sent from the one there is, and must say why it changes.
        var current = new AcceptanceSet(1, AcceptanceKind.Refactor, "c0", new EvaluatorCommand("node", ["a.js"], 60), [new AcceptanceExample("a", "b")], [], "e", "x", DateTime.UtcNow);
        Refused(new { acceptanceExamples = "a: b\nc: d" }, "Say why", current);
        var next = EngineeringBehaviour.Read(Message(new { acceptanceExamples = "a: b\nc: d", acceptanceWhy = "One more case." }), current)!;
        Assert.Equal((AcceptanceKind.Refactor, "node", 60, 2, "One more case."), (next.Kind, next.Command.Executable, next.Command.TimeoutSeconds, next.Examples.Count, next.Why));
    }

    [Fact]
    public async Task Files_named_for_the_examples_are_copied_as_they_are_and_a_run_isnt_started_without_one_that_is_missing()
    {
        // The evaluator named by its path in the folder the run is started in: it is kept as it is now, outside the repository.
        var start = Start(null) with { Acceptance = new AcceptanceStart(AcceptanceKind.Feature, Command, Examples, Paths: ["tools/acceptance.proj"]) };
        await using var b = await Bench.StartAsync(start, [.. Project("&lt;", Asserts), ("tools/acceptance.proj", Evaluator)]);
        var set = Assert.Single(b.Run.Acceptance);
        Assert.Equal(["acceptance.proj"], set.Files.Select(f => f.Name));
        Assert.Equal(Evaluator, File.ReadAllText(ExamplesFile(b, 1)));
        // Changed in the repository afterwards, the kept one is what it was: that copy is what judges.
        File.WriteAllText(Path.Combine(b.Repo.Root, "tools", "acceptance.proj"), "<Project />\n");
        Assert.Null(new AcceptanceStore(b.Runs.Store).Changed(b.RunId, set));

        // A file that isn't there: said, and no run is started and nothing kept.
        var missing = Start(null) with { Acceptance = new AcceptanceStart(AcceptanceKind.Feature, Command, Examples, Paths: ["nowhere.proj"]) };
        var refused = await Assert.ThrowsAsync<ArgumentException>(() => b.Runs.StartAsync("another", b.Repo.Root, missing));
        Assert.Contains("There is no file nowhere.proj", refused.Message);
        Assert.Single(b.Runs.All);
    }
}
