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

    /// <summary>The evaluator, kept outside the repository: the person's four examples, each named, against the checkout it is given.</summary>
    private const string Evaluator = """
        <Project>
          <Target Name="Accept">
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=10;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Adjacent" /></MSBuild>
            <Error Condition="'@(Adjacent)' != 'false'" Code="ACCEPT" Text="adjacent" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=10;B=11;C=9;D=10"><Output TaskParameter="TargetOutputs" ItemName="Reverse" /></MSBuild>
            <Error Condition="'@(Reverse)' != 'false'" Code="ACCEPT" Text="reverse adjacent" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=12;C=10;D=11"><Output TaskParameter="TargetOutputs" ItemName="Contained" /></MSBuild>
            <Error Condition="'@(Contained)' != 'true'" Code="ACCEPT" Text="contained" />
            <MSBuild Projects="$(Checkout)/booking.proj" Targets="Overlap" Properties="A=9;B=10;C=11;D=12"><Output TaskParameter="TargetOutputs" ItemName="Separated" /></MSBuild>
            <Error Condition="'@(Separated)' != 'false'" Code="ACCEPT" Text="separated" />
          </Target>
        </Project>

        """;

    private static readonly EvaluatorCommand Command = new("dotnet", ["msbuild", "{evaluator}/acceptance.proj", "-nologo", "-v:m", "-nodeReuse:false", "-p:Checkout={checkout}"], 300);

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
        await using var b = await Bench.StartAsync(Start(AcceptanceKind.BugFix), Project("&lt;=", Asserts), holdExamples: true);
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
        Assert.Equal((CheckFact.Passed, ResultLabel.Verified, OriginState.Shown, 2), (verified.Decision.Checks, verified.Decision.Label, verified.Decision.Behaviour, verified.Run.FixRound));
        Assert.Contains("\"adjacent\" didn't on the commit the run started from", verified.Decision.BehaviourWhy);
        Offers(verified, EngineeringBoard.Take(fixedCommit));
        // Each step of each go says what the examples show of the tree it ran on: the fourth fact of its origin.
        Assert.Equal([OriginState.Contradicted, OriginState.Contradicted, OriginState.Shown], verified.Run.Evidence.Select(e => e.Steps![0].Origin!.Behaviour.State));
        Assert.Equal(OriginState.Shown, verified.Page["evidence"]![2]!["steps"]![0]!["origin"]!["behaviour"]!["state"]!.GetValue<string>());

        // LlamaTree closes and starts again: the examples, and what applying them came to, are read back as they were, and nothing is applied again.
        await b.ReopenAsync();
        var reopened = await b.AgreeAsync("opened again", RunStatus.Verified);
        Assert.Equal((ResultLabel.Verified, OriginState.Shown, 4), (reopened.Decision.Label, reopened.Decision.Behaviour, reopened.Run.Behaviour.Count));
        Assert.Equal(verified.Page["acceptance"]!.ToJsonString(), reopened.Page["acceptance"]!.ToJsonString());

        // ---- Unchanged, the examples are not applied again, whatever is looked at: what was shown stays.
        await b.Dispatch.PumpAsync();
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal(4, b.Run.Behaviour.Count);
        Assert.Equal(ResultLabel.Verified, (await b.AgreeAsync("looked at again, nothing changed", RunStatus.Verified)).Decision.Label);

        // ---- The kept evaluator is changed on disk: it isn't run, what was shown no longer counts, and nothing is called verified.
        var kept = ExamplesFile(b, 1);
        var original = File.ReadAllText(kept);
        File.WriteAllText(kept, original.Replace("'@(Adjacent)' != 'false'", "'true' != 'true'"));
        await b.Dispatch.PumpAsync();
        await b.UntilAsync(() => b.Run.Behaviour.Count == 6 && b.Dispatch.Idle, "the changed files to be found");
        Assert.All(b.Run.Behaviour.TakeLast(2), e => Assert.True(e.Outcome == BehaviourOutcome.Broken && e.LogRef == null && e.Message!.EndsWith(" It wasn't run."), e.Message));
        var changed = await b.AgreeAsync("the kept evaluator changed on disk", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, OriginState.NotShown), (changed.Decision.Label, changed.Decision.Behaviour));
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
        Assert.Equal((ResultLabel.Verified, OriginState.Shown), ((await b.AgreeAsync("the kept evaluator as it was", RunStatus.Verified)) is { } again ? (again.Decision.Label, again.Decision.Behaviour) : default));

        // ---- The person gives a new version: the first stays kept, nothing shown under it counts, and the new one is applied to both commits.
        var reapplied = b.Examples = b.Barrier();
        var newer = await b.Runs.KeepExamplesAsync(b.RunId, b.Repo.Root, current => new AcceptanceStart(current!.Kind, current.Command, [.. current.Examples, new AcceptanceExample("nested", "10-11 and 9-12 overlap")],
            Evaluator: [("acceptance.proj", Evaluator.Replace("  </Target>", "    <MSBuild Projects=\"$(Checkout)/booking.proj\" Targets=\"Overlap\" Properties=\"A=10;B=11;C=9;D=12\"><Output TaskParameter=\"TargetOutputs\" ItemName=\"Nested\" /></MSBuild>\n    <Error Condition=\"'@(Nested)' != 'true'\" Code=\"ACCEPT\" Text=\"nested\" />\n  </Target>"))],
            Why: "A booking inside another has to be found whichever is given first."));
        await reapplied.ReachedAsync();
        Assert.Equal((2, 2), (newer.Version, b.Run.Acceptance.Count));
        Assert.NotEqual(set.Identity, newer.Identity);
        Assert.Equal(original, File.ReadAllText(kept));   // version 1 is where it was
        var pending = await b.AgreeAsync("a new version of the examples, not applied yet", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, OriginState.NotShown), (pending.Decision.Label, pending.Decision.Behaviour));
        Assert.Contains("8 earlier results were made with other examples or another evaluator", pending.Decision.BehaviourWhy);
        Assert.Equal(2, pending.Page["acceptance"]!["stillToRun"]!.AsArray().Count);
        b.Examples = null;
        reapplied.Open();
        await b.UntilAsync(() => b.Run.Behaviour.Count == 10 && b.Dispatch.Idle, "the new version to be applied");
        Assert.All(b.Run.Behaviour.TakeLast(2), e => Assert.Equal((2, newer.Identity), (e.Version, e.Identity)));
        var held2 = await b.AgreeAsync("the new version applied", RunStatus.Verified);
        Assert.Equal((ResultLabel.Verified, OriginState.Shown), (held2.Decision.Label, held2.Decision.Behaviour));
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
        Assert.Equal((ResultLabel.Verified, OriginState.Shown), (refused.Decision.Label, refused.Decision.Behaviour));   // the run's own result is what it was

        // Nothing was left in the repository by any of it, and the kept files are as recorded.
        Assert.Equal("", b.Repo.Git("status", "--porcelain"));
        Assert.Null(sets.Changed(b.RunId, newer));
        Assert.Empty(Directory.EnumerateDirectories(Path.GetTempPath(), "llamatree-examples-*"));
    }

    private static string? ExamplesLog(Bench b, BehaviourEvidence e) => b.Runs.Store.ReadArtifact(b.RunId, e.LogRef!);
    private static void Offers(EngineeringReliabilityTests.Shown shown, string command) => Assert.All(shown.All, t => Assert.Contains(command, t));

    // ---------------------------------------------------------------- what each kind of work asks, beside a run with no examples

    /// <summary>
    /// The same small change to a project whose rule is already right, under each kind of examples and under none. A
    /// bug fix whose examples already hold on the starting commit shows no fix, and isn't verified; a refactor and a
    /// feature are, and so is the run with no examples, exactly as before there were any.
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

        Assert.Equal((label, behaviour, CheckFact.Passed, ReviewFact.Clean), (shown.Decision.Label, shown.Decision.Behaviour, shown.Decision.Checks, shown.Decision.Reviews));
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
