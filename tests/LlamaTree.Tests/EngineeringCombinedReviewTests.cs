using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Teams.Engineering;
using Bench = LlamaTree.Tests.EngineeringReliabilityTests.Bench;

namespace LlamaTree.Tests;

/// <summary>
/// "Review combined result", through real runs (the bench of <see cref="EngineeringReliabilityTests"/>: the runs of a
/// profile on disk, real Git, a real check, the tools as the agents call them, and the run read four ways after each
/// step). The person's branch moves, the result is combined with it and checked, and a review of exactly that commit
/// is asked for. What it comes to changes what the landing is called and never what may be taken. Each thing happens
/// in the order the test makes it happen; nothing waits for time to pass.
/// </summary>
public class EngineeringCombinedReviewTests
{
    /// <summary>The checks of a real .NET application with its tests: one "dotnet test" that builds the copy, runs its tests and writes a TRX report of them.</summary>
    private static CheckProfile DotNetChecks() => EngineeringVerificationTests.Fixture.Profile(new CheckStep
    {
        Executable = "dotnet", Arguments = ["test", "tests/App.Tests", "-nologo", "--logger", "trx;LogFileName=tests.trx", "--results-directory", "TestResults"],
        TimeoutSeconds = 600, Tests = true, Report = TestReports.Trx, ReportPath = "TestResults/tests.trx",
    });

    /// <summary>
    /// A run of one task, taken to its end. As it was written first, of the reliability tests' own project, whose check
    /// is a script that copies a report it was given: checked, reviewed clean with a reviewer, and not verified, since
    /// nothing watched which code its tests loaded. With <paramref name="strict"/>, of a real .NET application whose
    /// tests are run by "dotnet test" and seen to load the candidate's own build: verified with a reviewer.
    /// </summary>
    private static async Task<(Bench Bench, string Result)> OverAsync(bool reviewer = true, bool strict = false, bool independent = false, EngineeringLimits? limits = null, TimeProvider? clock = null)
    {
        var b = await Bench.StartAsync(new EngineeringStart(strict ? "Change the rule." : "Change the library.",
            [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 1 }, .. reviewer ? new[] { new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true } } : []],
            [strict ? DotNetChecks() : EngineeringReliabilityTests.Checks()], limits ?? (independent ? new EngineeringLimits { IndependentReview = true } : null)), strict ? DotNetProject.Files("<") : EngineeringReliabilityTests.Project, clock: clock);
        var file = strict ? "src/App/Booking.cs" : "lib.py";
        await b.OkAsync("lead", "engineering_plan", new
        {
            requestId = "plan-1", expectedPlanRevision = 0,
            tasks = new[] { new { key = "a", title = "Change a", allowedRoleIds = new[] { "writer" }, dependsOn = Array.Empty<string>(), writeScopes = new[] { file }, acceptance = new[] { "a is done" } } },
        });
        await b.UntilAsync(() => b.Attempt("a") is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the writer's session");
        File.WriteAllText(Path.Combine(b.Attempt("a").Worktree!, file), strict ? DotNetProject.Booking("<=") : "x = 2\n");
        await b.HandInAsync(b.Task("a"), "hand-a");
        if (reviewer)
        {
            await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the reviewer to start");
            await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        }
        await b.UntilAsync(() => RunStatus.Over(EngineeringScheduler.Status(b.Run)) && b.Dispatch.Idle, "the run to be over");
        var over = await b.AgreeAsync("the run over", RunStatus.Verified);
        if (!reviewer) Assert.Equal((ResultLabel.ChecksPassed, ReviewFact.NotRequested), (over.Decision.Label, over.Decision.Reviews));
        else if (!strict) SeenStrictly.ShortByOriginOnly(over.Decision);
        else
        {
            // The test process was watched: it loaded App.dll as the copy built it, by content. Nothing was broken to find out.
            Assert.True(over.Decision.Label == ResultLabel.Verified, over.Decision.Text + ": " + string.Join(" ", over.Decision.Notes) + " | where the tests took their code from: " + string.Join(" ", b.Run.Evidence.SelectMany(e => e.Steps ?? []).Select(s => s.Origin?.Loaded.Why)));
            Assert.Equal((TestCoverage.Identities, OriginGrade.Strict, null), (over.Decision.Coverage, over.Decision.Origin, over.Decision.OriginWhy));
            var origin = Assert.Single(Assert.Single(b.Run.Evidence).Steps!).Origin!;
            Assert.Equal(("dotnet", false, OriginGrade.Strict), (origin.Adapter, origin.Preview, OriginRules.Grade(origin)));
            Assert.Contains(origin.Modules!, m => m is { Name: "App.dll", InCopy: true, Matches: true });
            Assert.Null(b.Run.Evidence[0].Probes);
            Assert.All(over.All, t => Assert.DoesNotContain(ResultDecision.NotStrict, t));
        }
        return (b, b.Kind(TaskKind.Integration).OutputCommit!);
    }

    /// <summary>The review of what <paramref name="landing"/> combined, and its go, once a session has it.</summary>
    private static async Task<(EngineeringTask Task, EngineeringAttempt Attempt)> ReviewingAsync(Bench b, EngineeringLanding landing)
    {
        EngineeringTask? Its() => b.Run.Tasks.LastOrDefault(t => t.Kind == TaskKind.CombinedReview && t.LandingId == landing.Id);
        await b.UntilAsync(() => Its() is { } t && b.Run.Attempt(t.CurrentAttemptId) is { SessionId: not null, Worktree: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the review of the combined result to be under way");
        return (Its()!, b.Run.Attempt(Its()!.CurrentAttemptId)!);
    }

    private static object Verdict(EngineeringAttempt a, string request, string verdict, string summary) =>
        new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary, verdict };

    private static async Task<EngineeringLanding> LandedAsync(Bench b)
    {
        await b.LandAsync();
        var landed = b.Run.Landings[^1];
        Assert.True(landed.Outcome == LandingOutcome.Passed, landed.Note + " | compared: " + string.Join(" ", landed.Compared));
        return landed;
    }

    // ---------------------------------------------------------------- asked for, clean, and then the branch moves again

    [Fact]
    public async Task What_would_land_on_a_moved_branch_is_verified_only_once_a_fresh_session_reviewed_that_very_commit_clean_and_no_longer_when_the_branch_moves_again()
    {
        // A real .NET application, its tests run by "dotnet test" and seen to load the build of each commit they are run
        // on: the one kind of check a result, and what would land, is called verified on.
        var (b, result) = await OverAsync(strict: true);
        await using var _ = b;
        var first = b.Attempt(b.Kind(TaskKind.Review));
        var own = ResultDecision.Of(b.Run).ToJson().ToJsonString();

        // The branch hasn't moved: the result itself would land, the run's own reviews are of it, and there is nothing combined to review.
        await b.LandAsync();
        var asItIs = await b.AgreeAsync("checked against a branch that hasn't moved", RunStatus.Verified, landing: EngineeringBoard.Take(result));
        Assert.Null(asItIs.Page["take"]!["reviewCombined"]);
        Assert.StartsWith(EngineeringScheduler.NothingCombined + ":", (await b.CallAsync("lead", "engineering_review_landing", new { })).Text);
        Assert.DoesNotContain(b.Run.Tasks, t => t.Kind == TaskKind.CombinedReview);

        // It moves. The combination passes its checks, and nobody has read the two together: checked, not reviewed, not verified.
        b.Repo.Commit(("moved.txt", "1\n"));
        var landed = await LandedAsync(b);
        var take = EngineeringBoard.Take(landed.Commit!);
        var unread = await b.AgreeAsync("the branch moved, checked against it", RunStatus.Verified, landing: take);
        Assert.Equal((null, null, ReviewFact.Pending, false), (landed.Combined, landed.Label, landed.Reviews, landed.Reviewed));
        Assert.Equal((landed.Id, true), (unread.Page["take"]!["reviewCombined"]!["landing"]!.GetValue<string>(), unread.Page["take"]!["reviewCombined"]!["can"]!.GetValue<bool>()));
        // Said so beside it, while it is so.
        Assert.EndsWith("That combination is checked, not verified: the reviews were of the result alone, before the two were combined, and nobody has reviewed them together.", landed.Note);
        Assert.All(unread.All, t => Assert.Contains("nobody has reviewed them together", t));

        // ---- Asked for through the lead's tool, for the person: a reviewer of the run gets exactly that commit, in a new session that can't change files.
        var before = b.Sessions.Started.Count;
        var asked = await b.OkAsync("lead", "engineering_review_landing", new { });
        Assert.Equal((landed.Id, landed.Commit), (asked["landingId"]!.GetValue<string>(), asked["commit"]!.GetValue<string>()));
        var (task, reviewing) = await ReviewingAsync(b, landed);
        Assert.Equal(asked["taskId"]!.GetValue<string>(), task.Id);
        Assert.Equal((landed.Commit, landed.Commit, first.RoleId), (reviewing.StartCommit, Assert.Single(reviewing.InputCommits), reviewing.RoleId));
        Assert.Equal(landed.Tree, b.Repo.Git("-C", reviewing.Worktree!, "rev-parse", "HEAD^{tree}").Trim());
        Assert.Equal(before + 1, b.Sessions.Started.Count);
        var (earlier, started) = (b.Sessions.Started.Single(s => s.Id == first.SessionId), b.Sessions.Started.Single(s => s.Id == reviewing.SessionId));
        Assert.NotEqual(first.SessionId, reviewing.SessionId);
        Assert.DoesNotContain(b.Run.Attempts, a => a != reviewing && a.SessionId == reviewing.SessionId);   // it has neither written nor reviewed in this run
        Assert.Equal((earlier.Command, first.Guard), (started.Command, reviewing.Guard));   // started as the run's own review was: the same guard against writing
        Assert.NotNull(reviewing.Guard);
        Assert.Contains("review of what would land", started.Brief);
        Assert.Contains("change no files", started.Brief);
        Assert.Single(b.Run.Workers, w => w.RoleId == first.RoleId);   // within the role's own number: no second reviewer was made
        // The run is over all the while, and its own result is called what it was; what would land is being reviewed, and can be taken meanwhile.
        var under = await b.AgreeAsync("the review of the combined result under way", RunStatus.Verified, landing: take);
        Assert.Equal((CombinedReviewState.Pending, null, ReviewFact.Pending), (b.Run.Landings[^1].Combined, b.Run.Landings[^1].Label, b.Run.Landings[^1].Reviews));
        Assert.Equal(own, under.Decision.ToJson().ToJsonString());
        Assert.Contains("being reviewed as it would land", under.Page["take"]!["landing"]!["reviewsText"]!.GetValue<string>());
        // Asked for a second time, by either way: refused, and nothing more is given out.
        Assert.StartsWith(EngineeringScheduler.AlreadyAsked + ":", (await b.CallAsync("lead", "engineering_review_landing", new { landingId = landed.Id })).Text);
        Assert.Contains("asked for already", (await Assert.ThrowsAsync<ArgumentException>(() => b.Runs.ReviewLandingAsync(b.RunId, b.Repo.Root))).Message);
        Assert.Single(b.Run.Tasks, t => t.Kind == TaskKind.CombinedReview);
        // Only the lead asks, and only for the latest check against the branch.
        Assert.StartsWith("not_lead:", (await b.CallAsync(reviewing.SessionId!, "engineering_review_landing", new { })).Text);
        Assert.StartsWith(EngineeringScheduler.StaleLanding + ":", (await b.CallAsync("lead", "engineering_review_landing", new { landingId = b.Run.Landings[0].Id })).Text);

        // ---- The reviewer reads its task through its tools, as in any review, and hands in clean.
        var seen = await b.OkAsync(reviewing.SessionId!, "engineering_status", new { });
        Assert.Equal((task.Id, TaskKind.CombinedReview, "nothing", landed.Commit), (seen["task"]!["taskId"]!.GetValue<string>(), seen["task"]!["kind"]!.GetValue<string>(), seen["task"]!["mayChange"]!.GetValue<string>(), seen["task"]!["startsFrom"]!.GetValue<string>()));
        await b.OkAsync(reviewing.SessionId!, "engineering_submit", Verdict(reviewing, "combined-1", EngineeringScheduler.Clean, "Read the two together: nothing to fix."));
        await b.UntilAsync(() => b.Run.TaskOf(task.Id)!.Status == WorkStatus.Accepted && b.Dispatch.Idle, "the review of the combined result to be recorded");
        var kept = Assert.Single(b.Run.Landings[^1].CombinedReviews);
        Assert.Equal(new CombinedReview(reviewing.AttemptId, landed.Commit!, landed.Tree!, landed.Tip, Fresh: true, Finished: true), kept);
        Assert.True(b.Run.Attempt(reviewing.AttemptId)!.FolderUnchanged);   // its folder was compared with what it was given, as for any review
        Assert.Contains(reviewing.SessionId!, b.Sessions.Stopped);
        var verified = await b.AgreeAsync("what would land, reviewed clean", RunStatus.Verified, landing: take);
        Assert.Equal((CombinedReviewState.Valid, ResultLabel.Verified, ReviewFact.Clean, true), (b.Run.Landings[^1].Combined, b.Run.Landings[^1].Label, b.Run.Landings[^1].Reviews, b.Run.Landings[^1].Reviewed));
        Assert.Equal(own, verified.Decision.ToJson().ToJsonString());
        foreach (var where in new[] { verified.Page["take"]!["landing"]!, verified.View["landing"]!, verified.Record["landings"]!.AsArray().Single(l => l!["current"]!.GetValue<bool>())! })
            Assert.Equal((ResultLabel.Verified, CombinedReviewState.Valid, EngineeringScheduler.Clean), (where["label"]!.GetValue<string>(), where["combinedReview"]!.GetValue<string>(), where["combinedVerdict"]!.GetValue<string>()));
        Assert.All(verified.All, t => Assert.Contains("reviewed as it would land: a fresh session read the combined result itself", t));
        // And nothing beside it goes on saying what was true before the review: not the go's own note, and not the
        // record's words on how to check a branch against it.
        Assert.EndsWith("That combination is verified: reviewed as it would land: a fresh session read the combined result itself, for your branch as it was checked, and found nothing to fix.", b.Run.Landings[^1].Note);
        Assert.All(verified.All, t => Assert.DoesNotContain("nobody has reviewed them together", t));
        Assert.All(verified.All, t => Assert.DoesNotContain("That combination is checked, not verified", t));
        Assert.DoesNotContain("reviewed by nobody", verified.Text);
        Assert.Contains("or the tree of the check against the branch below that is marked as the one to take when this was written", verified.Text);
        Assert.StartsWith(EngineeringScheduler.AlreadyAsked + ":", (await b.CallAsync("lead", "engineering_review_landing", new { })).Text);

        // LlamaTree closes and starts again: all of it is read back as it was.
        await b.ReopenAsync();
        await b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        var reopened = await b.AgreeAsync("opened again", RunStatus.Verified, landing: take);
        Assert.Equal((ResultLabel.Verified, kept), (reopened.Run.Landings[^1].Label, Assert.Single(reopened.Run.Landings[^1].CombinedReviews)));

        // ---- The branch moves again. The review was of something that won't land now: stale, said so, and nothing is called verified or offered.
        b.Repo.Commit(("moved-again.txt", "1\n"));
        await b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        var stale = await b.AgreeAsync("the branch moved again after the review", RunStatus.Verified, withheld: "Your branch has moved");
        var was = b.Run.Landings[^1];
        Assert.Equal((CombinedReviewState.Invalidated, null, ReviewFact.Stale, false, b.Head()), (was.Combined, was.Label, was.Reviews, was.Reviewed, was.MovedTo));
        Assert.Contains("Your branch moved again", was.CombinedWhy);
        Assert.All(stale.All, t => Assert.Contains("its review no longer counts", t));
        Assert.Equal(own, stale.Decision.ToJson().ToJsonString());
        Assert.False(stale.Page["take"]!["reviewCombined"]!["can"]!.GetValue<bool>());
        Assert.StartsWith(EngineeringScheduler.StaleLanding + ":", (await b.CallAsync("lead", "engineering_review_landing", new { })).Text);

        // Checked against the branch again: a new combination, not reviewed, for which a review can be asked; the earlier one keeps what it was.
        var again = await LandedAsync(b);
        Assert.NotEqual(landed.Commit, again.Commit);
        var anew = await b.AgreeAsync("checked against the branch again", RunStatus.Verified, landing: EngineeringBoard.Take(again.Commit!));
        Assert.Equal((null, null, false, true), (again.Combined, again.Label, again.Reviewed, anew.Page["take"]!["reviewCombined"]!["can"]!.GetValue<bool>()));
        Assert.Equal(CombinedReviewState.Invalidated, b.Run.Landings[^2].Combined);
    }

    // ---------------------------------------------------------------- the branch moves, or is checked again, while the review is under way

    [Fact]
    public async Task A_review_of_something_that_wont_land_any_more_is_taken_back_and_what_it_hands_in_later_isnt_kept_and_findings_are_shown_with_the_result_still_takeable()
    {
        var (b, _) = await OverAsync();
        await using var __ = b;
        b.Repo.Commit(("moved.txt", "1\n"));
        var landed = await LandedAsync(b);

        // ---- Asked for through the window; the reviewer has it, and hasn't handed in, when the branch moves again.
        await b.Runs.ReviewLandingAsync(b.RunId, b.Repo.Root);
        var (task, reviewing) = await ReviewingAsync(b, landed);
        b.Repo.Commit(("moved-again.txt", "1\n"));
        await b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);   // as the window does before the run is shown to be acted on
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal((WorkStatus.Cancelled, AttemptStatus.Revoked), (b.Run.TaskOf(task.Id)!.Status, b.Run.Attempt(reviewing.AttemptId)!.Status));
        Assert.Contains(reviewing.SessionId!, b.Sessions.Stopped);
        // Its review, handed in after that, isn't kept: nothing is reviewed, and nothing is called verified.
        var late = await b.CallAsync(reviewing.SessionId!, "engineering_submit", Verdict(reviewing, "late-1", EngineeringScheduler.Clean, "Nothing to fix."));
        Assert.True(late.Refused, late.Text);
        var moved = await b.AgreeAsync("the branch moved while the combined result was being reviewed", RunStatus.Verified, withheld: "Your branch has moved");
        var was = b.Run.Landings[^1];
        Assert.Equal((CombinedReviewState.Invalidated, null, false), (was.Combined, was.Label, was.Reviewed));
        Assert.Empty(was.CombinedReviews);
        Assert.Null(b.Run.Attempt(reviewing.AttemptId)!.Verdict);
        Assert.All(moved.All, t => Assert.DoesNotContain("a fresh session read the combined result itself", t));

        // ---- Checked again and asked again; this time the result is checked against the branch once more while the review is under way.
        var second = await LandedAsync(b);
        await b.OkAsync("lead", "engineering_review_landing", new { landingId = second.Id });
        var (task2, reviewing2) = await ReviewingAsync(b, second);
        Assert.NotEqual(reviewing.SessionId, reviewing2.SessionId);
        var third = await LandedAsync(b);   // a new go at landing: what the review was given is an earlier go's
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal((WorkStatus.Cancelled, AttemptStatus.Revoked), (b.Run.TaskOf(task2.Id)!.Status, b.Run.Attempt(reviewing2.AttemptId)!.Status));
        var late2 = await b.CallAsync(reviewing2.SessionId!, "engineering_submit", Verdict(reviewing2, "late-2", EngineeringScheduler.Clean, "Nothing to fix."));
        Assert.True(late2.Refused, late2.Text);
        var replaced = await b.AgreeAsync("checked against the branch again while the combined result was being reviewed", RunStatus.Verified, landing: EngineeringBoard.Take(third.Commit!));
        Assert.Equal((null, null, false), (third.Combined, third.Label, third.Reviewed));
        Assert.All(b.Run.Landings, l => Assert.Null(l.Label is ResultLabel.Verified ? l.Label : null));
        Assert.All(replaced.All, t => Assert.DoesNotContain("a fresh session read the combined result itself", t));

        // ---- Reviewed for the branch as it is, and the reviewer finds something: shown, not verified, and still the person's to take.
        await b.Runs.ReviewLandingAsync(b.RunId, b.Repo.Root);
        var (task3, reviewing3) = await ReviewingAsync(b, third);
        await b.OkAsync(reviewing3.SessionId!, "engineering_submit", Verdict(reviewing3, "combined-3", EngineeringScheduler.Findings, "moved.txt and lib.py disagree about x."));
        await b.UntilAsync(() => b.Run.TaskOf(task3.Id)!.Status == WorkStatus.Accepted && b.Dispatch.Idle, "the review of the combined result to be recorded");
        var take = EngineeringBoard.Take(third.Commit!);
        var found = await b.AgreeAsync("the reviewer of the combined result found something", RunStatus.Verified, landing: take);
        var now = b.Run.Landings[^1];
        Assert.Equal((CombinedReviewState.Valid, EngineeringScheduler.Findings, null, ReviewFact.Findings, false), (now.Combined, now.CombinedVerdict, now.Label, now.Reviews, now.Reviewed));
        Assert.All(found.All, t => Assert.Contains("the reviewer found something", t));
        Assert.All(found.All, t => Assert.Contains("moved.txt and lib.py disagree about x.", t));
        Assert.All(found.All, t => Assert.Contains(take, t));   // the command is offered as before, with what the review said beside it
        SeenStrictly.ShortByOriginOnly(found.Decision);   // the run's own result is what it was
        // Taken with that command, the branch is at exactly what was checked and reviewed.
        b.Repo.Git("merge", "-q", "--ff-only", third.Commit!);
        Assert.Equal((third.Commit, third.Tree), (b.Head(), b.TreeOf("HEAD")));
    }

    // ---------------------------------------------------------------- checks that don't show which code the tests loaded

    [Fact]
    public async Task What_would_land_checked_by_a_script_that_copies_a_report_is_reviewed_clean_as_it_would_land_and_not_called_verified_and_says_why_everywhere()
    {
        var (b, _) = await OverAsync();
        await using var __ = b;
        b.Repo.Commit(("moved.txt", "1\n"));
        var landed = await LandedAsync(b);
        var take = EngineeringBoard.Take(landed.Commit!);

        // The combination passed its checks, with every test by name, and a fresh session that can't change files reads that very commit and finds nothing.
        await b.OkAsync("lead", "engineering_review_landing", new { });
        var (task, reviewing) = await ReviewingAsync(b, landed);
        await b.OkAsync(reviewing.SessionId!, "engineering_submit", Verdict(reviewing, "combined-1", EngineeringScheduler.Clean, "Read the two together: nothing to fix."));
        await b.UntilAsync(() => b.Run.TaskOf(task.Id)!.Status == WorkStatus.Accepted && b.Dispatch.Idle, "the review of the combined result to be recorded");
        var reviewed = await b.AgreeAsync("what would land, checked by a script and reviewed clean", RunStatus.Verified, landing: take);
        var now = b.Run.Landings[^1];
        var own = Assert.Single(b.Run.Evidence, e => e.AttemptId == "landing:" + now.Id);
        Assert.Equal((CheckOutcome.Passed, now.Commit, now.Tree), (own.Outcome, own.CandidateCommit, own.TreeId));
        Assert.NotNull(Assert.Single(own.Steps!).NamesRef);

        // Reviewed as it would land, and it counts as that. It isn't called verified: nothing watched which code the
        // combination's tests loaded, nor the result's own. Each place says so, with why, and none says verified.
        Assert.Equal((CombinedReviewState.Valid, EngineeringScheduler.Clean, ReviewFact.Clean, true, null), (now.Combined, now.CombinedVerdict, now.Reviews, now.Reviewed, now.Label));
        Assert.Contains("which shows that they read the copy, and not which application code they loaded", now.NotVerifiedWhy);
        Assert.All(reviewed.All, t => Assert.Contains("reviewed as it would land: a fresh session read the combined result itself", t));
        Assert.All(reviewed.All, t => Assert.Contains("It is checked and reviewed, and not called verified: ", t));
        foreach (var where in new[] { reviewed.Page["take"]!["landing"]!, reviewed.View["landing"]!, reviewed.Record["landings"]!.AsArray().Single(l => l!["current"]!.GetValue<bool>())! })
            Assert.Equal((null, CombinedReviewState.Valid, EngineeringScheduler.Clean), (where["label"]?.GetValue<string>(), where["combinedReview"]!.GetValue<string>(), where["combinedVerdict"]!.GetValue<string>()));
        Assert.All(reviewed.All, t => Assert.DoesNotContain("\"label\":\"verified\"", t));
        // It is still the person's to take, by the same command.
        Assert.All(reviewed.All, t => Assert.Contains(take, t));

        // Read back the same after LlamaTree starts again.
        await b.ReopenAsync();
        await b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        var reopened = await b.AgreeAsync("opened again", RunStatus.Verified, landing: take);
        Assert.Equal((null, now.NotVerifiedWhy), (reopened.Run.Landings[^1].Label, reopened.Run.Landings[^1].NotVerifiedWhy));
    }

    // ---------------------------------------------------------------- a run with nobody who reviews

    [Fact]
    public async Task A_run_with_nobody_who_reviews_says_so_when_a_review_of_the_combined_result_is_asked_for_and_starts_nothing()
    {
        var (b, _) = await OverAsync(reviewer: false);
        await using var __ = b;
        b.Repo.Commit(("moved.txt", "1\n"));
        var landed = await LandedAsync(b);
        var sessions = b.Sessions.Started.Count;

        var shown = await b.AgreeAsync("the branch moved, in a run with no reviewer", RunStatus.Verified, landing: EngineeringBoard.Take(landed.Commit!));
        var can = shown.Page["take"]!["reviewCombined"]!;
        Assert.Equal((false, landed.Id), (can["can"]!.GetValue<bool>(), can["landing"]!.GetValue<string>()));
        Assert.Contains("This run has nobody who reviews", can["whyNot"]!.GetValue<string>());
        // Asked for all the same, by the lead and by the window: refused with that reason, by name, and not passed over in silence.
        var refused = await b.CallAsync("lead", "engineering_review_landing", new { });
        Assert.True(refused.Refused);
        Assert.StartsWith(EngineeringScheduler.NoReviewer + ": This run has nobody who reviews", refused.Text);
        Assert.Contains("This run has nobody who reviews", (await Assert.ThrowsAsync<ArgumentException>(() => b.Runs.ReviewLandingAsync(b.RunId, b.Repo.Root))).Message);
        Assert.Equal(EngineeringScheduler.NoReviewer, (await b.Coordinator.SendAsync(new RequestLandingReview(landed.Id))).Code);

        Assert.DoesNotContain(b.Run.Tasks, t => t.Kind == TaskKind.CombinedReview);
        Assert.Equal(sessions, b.Sessions.Started.Count);
        var after = await b.AgreeAsync("after it was refused", RunStatus.Verified, landing: EngineeringBoard.Take(landed.Commit!));
        Assert.Equal((null, null, ReviewFact.NotRequested, false), (b.Run.Landings[^1].Combined, b.Run.Landings[^1].Label, b.Run.Landings[^1].Reviews, b.Run.Landings[^1].Reviewed));
        Assert.Equal(shown.Page["take"]!.ToJsonString(), after.Page["take"]!.ToJsonString());
    }

    // ---------------------------------------------------------------- the branch as it is when the review comes in (review 2)

    /// <summary>A run that is over, its result combined with a branch that moved, and a reviewer at work on exactly that; with what every change of the run made of that landing, in order.</summary>
    private static async Task<(Bench Bench, EngineeringLanding Landed, EngineeringTask Task, EngineeringAttempt Reviewing, System.Collections.Concurrent.ConcurrentQueue<(string? Label, string? Combined, bool? Reviewed)> Shown)> UnderReviewAsync(bool independent = false, bool strict = false, EngineeringLimits? limits = null, TimeProvider? clock = null)
    {
        var (b, _) = await OverAsync(strict: strict, independent: independent, limits: limits, clock: clock);
        b.Repo.Commit(("moved.txt", "1\n"));
        var landed = await LandedAsync(b);
        await b.Runs.ReviewLandingAsync(b.RunId, b.Repo.Root);
        var (task, reviewing) = await ReviewingAsync(b, landed);
        var shown = new System.Collections.Concurrent.ConcurrentQueue<(string?, string?, bool?)>();
        b.Coordinator.Committed += r => shown.Enqueue((r.Landings[^1].Label, r.Landings[^1].Combined, r.Landings[^1].Reviewed));
        return (b, landed, task, reviewing, shown);
    }

    [Theory]
    [InlineData("tip")]
    [InlineData("branch")]
    [InlineData("unreadable")]
    public async Task A_clean_review_handed_in_after_the_branch_moved_switched_or_stopped_being_readable_never_makes_what_would_land_verified_though_nobody_looked_in_between(string what)
    {
        var (b, landed, task, reviewing, shown) = await UnderReviewAsync();
        await using var _ = b;
        // While the reviewer reads, and with nobody looking at the run (no window, no lead's tool, no record):
        if (what == "tip") b.Repo.Commit(("moved-again.txt", "1\n"));
        else if (what == "branch") b.Repo.Git("checkout", "-q", "-b", "elsewhere");   // another branch, at the very same commit
        else b.Runs.Where = (_, _) => throw new IOException("the folder is locked");

        await b.OkAsync(reviewing.SessionId!, "engineering_submit", Verdict(reviewing, "combined-1", EngineeringScheduler.Clean, "Nothing to fix."));
        await b.UntilAsync(() => b.Run.TaskOf(task.Id)!.Status == WorkStatus.Accepted && b.Dispatch.Idle, "the review of the combined result to be recorded");
        // The review is in, and LlamaTree itself reads the branch before it counts for anything.
        await b.UntilAsync(() => b.Run.Landings[^1].Combined == (what == "unreadable" ? EngineeringCombined.Unconfirmed : CombinedReviewState.Invalidated) && (what != "unreadable" || b.Run.Landings[^1].Unread != null), "the branch to be read again");
        // At no moment was it called verified, reviewed or validly reviewed: not between the hand-in and the look either.
        Assert.All(shown, s => Assert.NotEqual((ResultLabel.Verified, CombinedReviewState.Valid, (bool?)true), (s.Label, s.Combined, s.Reviewed)));
        Assert.DoesNotContain(shown, s => s.Label == ResultLabel.Verified || s.Combined == CombinedReviewState.Valid || s.Reviewed == true);
        var was = b.Run.Landings[^1];
        Assert.Equal((null, false), (was.Label, was.Reviewed));
        Assert.Equal(landed.Id, was.Id);

        if (what == "unreadable")
        {
            Assert.Contains("couldn't read your branch", was.CombinedWhy);
            Assert.Contains("the folder is locked", was.CombinedWhy);
            var unknown = await b.AgreeAsync("the review in, the branch not readable", RunStatus.Verified, withheld: "couldn't read your branch");
            Assert.All(unknown.All, t => Assert.Contains("its review is in and not counted yet", t));
            Assert.All(unknown.All, t => Assert.DoesNotContain("a fresh session read the combined result itself", t));
            Assert.StartsWith(EngineeringScheduler.AlreadyAsked + ":", (await b.CallAsync("lead", "engineering_review_landing", new { })).Text);
            // Readable again, and where it was: seen at the next look, and only then is it what the review says.
            b.Runs.Where = EngineeringLandings.WhereAsync;
            var seen = await b.AgreeAsync("readable again", RunStatus.Verified, landing: EngineeringBoard.Take(landed.Commit!));
            // It counts now: valid and reviewed. It isn't called verified, and for one reason, which is not the review: this
            // project's check is a script, so nothing watched which code its tests loaded. (With checks seen strictly a
            // review that counts makes it verified: the test of a branch that is still where it was, below.)
            var counted = seen.Run.Landings[^1];
            Assert.Equal((CombinedReviewState.Valid, ReviewFact.Clean, true, null, null), (counted.Combined, counted.Reviews, counted.Reviewed, counted.Unread, counted.Label));
            Assert.Equal(EngineeringCombined.Unverified(seen.Run, counted), counted.NotVerifiedWhy);
            Assert.Contains("which application code they loaded", counted.NotVerifiedWhy);
            return;
        }
        Assert.Equal((ReviewFact.Stale, b.Head()), (was.Reviews, was.MovedTo));
        Assert.Contains(what == "tip" ? "Your branch moved again" : "elsewhere", was.CombinedWhy);
        var moved = await b.AgreeAsync("the review in for a branch that had moved", RunStatus.Verified, withheld: "Your branch has moved");
        Assert.All(moved.All, t => Assert.Contains("its review no longer counts", t));
        Assert.All(moved.All, t => Assert.DoesNotContain("a fresh session read the combined result itself", t));
        Assert.StartsWith(EngineeringScheduler.StaleLanding + ":", (await b.CallAsync("lead", "engineering_review_landing", new { })).Text);
        // Back on the branch it was checked for does not bring the review back: it is checked against the branch again.
        if (what == "branch")
        {
            b.Repo.Git("checkout", "-q", "-");
            await b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
            Assert.Equal((CombinedReviewState.Invalidated, null), (b.Run.Landings[^1].Combined, b.Run.Landings[^1].Label));
        }
    }

    // ---------------------------------------------------------------- a review of what would land, made without its required guard (review 2)

    [Theory]
    [InlineData("claude")]   // its session is seen to have been started without what was asked
    [InlineData(null)]       // what it was started with can't be read
    public async Task A_review_of_what_would_land_that_found_nothing_without_its_required_guard_is_its_own_state_and_never_makes_it_verified(string? startedAs)
    {
        // A real .NET project, its tests seen to load the candidate's build: with a guarded review what would land here is verified (the test of a branch that is still where it was), so the guard is the one thing missing.
        var (b, _) = await OverAsync(strict: true);
        await using var __ = b;
        b.Repo.Commit(("moved.txt", "1\n"));
        var landed = await LandedAsync(b);
        // The run's own review had its guard, and its result is verified. The session started for this review doesn't get what was asked for it.
        b.Sessions.Ran = _ => startedAs;
        b.Dispatch.LookAgainAfter = TimeSpan.FromMilliseconds(1);
        await b.Runs.ReviewLandingAsync(b.RunId, b.Repo.Root);
        var (task, reviewing) = await ReviewingAsync(b, landed);
        Assert.Equal((null, true, RoleNeed.ReadOnly, false, true), (reviewing.Guard, reviewing.Launch!.Missing, reviewing.Launch.Required, reviewing.Launch.Confirmed, reviewing.Launch.ToldGuarded));
        Assert.Contains("started so that it can't change files", b.Sessions.Started.Single(s => s.Id == reviewing.SessionId).Brief);

        await b.OkAsync(reviewing.SessionId!, "engineering_submit", Verdict(reviewing, "combined-1", EngineeringScheduler.Clean, "Nothing to fix."));
        await b.UntilAsync(() => b.Run.TaskOf(task.Id)!.Status == WorkStatus.Accepted && b.Run.Landings[^1].Combined == CombinedReviewState.Valid && b.Dispatch.Idle, "the review of the combined result to be recorded and the branch read");
        var take = EngineeringBoard.Take(landed.Commit!);
        var shown = await b.AgreeAsync("what would land, read without the required guard", RunStatus.Verified, landing: take);
        var now = b.Run.Landings[^1];
        // In, of exactly this commit for the branch as it is, and found nothing: and not a clean review, so not verified.
        Assert.Equal((CombinedReviewState.Valid, EngineeringScheduler.Clean, ReviewFact.GuardMissing, false, null), (now.Combined, now.CombinedVerdict, now.Reviews, now.Reviewed, now.Label));
        Assert.Equal(ResultLabel.Verified, shown.Decision.Label);   // the run's own result is what it was
        // Nothing else keeps it from verified: its own checks are strict and by name, and the run's result is verified. Only the review isn't clean.
        Assert.Null(now.NotVerifiedWhy);
        Assert.Null(EngineeringCombined.Unverified(b.Run, now));
        foreach (var where in new[] { shown.Page["take"]!["landing"]!, shown.View["landing"]!, shown.Record["landings"]!.AsArray().Single(l => l!["current"]!.GetValue<bool>())! })
            Assert.Equal((null, CombinedReviewState.Valid, ReviewFact.GuardMissing), (where["label"]?.GetValue<string>(), where["combinedReview"]!.GetValue<string>(), where["reviews"]!.GetValue<string>()));
        Assert.All(shown.All, t => Assert.Contains("required guard missing, so it isn", t));
        Assert.All(shown.All, t => Assert.DoesNotContain("a fresh session read the combined result itself, for your branch as it was checked, and found nothing to fix", t));
        Assert.All(shown.All, t => Assert.DoesNotContain("the reviewer found something", t));
        // What its session was started with is said in every place, with what its brief had told it.
        Assert.All(shown.All, t => Assert.Contains(startedAs == null ? "LlamaTree hasn" : "that was not true for this go", t));
        Assert.All(shown.All, t => Assert.Contains(take, t));   // still the person's to take, as checked
    }

    /// <summary>
    /// The session that reviews what would land was seen started with its guard, and is then started again without it
    /// before it hands in. Handing in as that process while the disk refuses the save that keeps the guard as lost
    /// ("save"), or started once more with the guard before handing in ("between"): either way its review, which
    /// found nothing, is never one that makes what would land verified.
    /// </summary>
    [Theory]
    [InlineData("save")]
    [InlineData("between")]
    public async Task A_review_of_what_would_land_by_a_session_that_ran_without_its_guard_before_handing_in_never_makes_it_verified(string how)
    {
        var (b, _) = await OverAsync(strict: true);
        await using var __ = b;
        b.Repo.Commit(("moved.txt", "1\n"));
        var landed = await LandedAsync(b);
        b.Dispatch.LookAgainAfter = TimeSpan.FromMilliseconds(1);
        await b.Runs.ReviewLandingAsync(b.RunId, b.Repo.Root);
        var (task, reviewing) = await ReviewingAsync(b, landed);
        const string Guarded = "claude --disallowedTools Edit,Write,NotebookEdit";
        Assert.Equal((true, Guarded), (reviewing.Launch!.Seen, reviewing.Launch.Ran));
        var session = reviewing.SessionId!;

        b.Sessions.Restart(session, "claude");
        if (how == "between")
        {
            // Seen as it starts, and then started with the guard again: the process that hands in has it.
            await b.Runs.StartedAsync(session, b.Sessions.StartOf(session)!);
            b.Sessions.Restart(session, Guarded);
            await b.Runs.StartedAsync(session, b.Sessions.StartOf(session)!);
        }
        // "save": the disk is full for the first save that would keep the guard as lost, and for no other.
        var refused = 0;
        b.Refuse = run => how == "save" && run.Attempt(reviewing.AttemptId) is { Launch.Missing: true } && Interlocked.Increment(ref refused) == 1;
        var first = await b.CallAsync(session, "engineering_submit", Verdict(reviewing, "combined-1", EngineeringScheduler.Clean, "Nothing to fix."));
        Assert.False(b.Run.Attempt(reviewing.AttemptId) is { Verdict: EngineeringScheduler.Clean, Launch.Seen: true }, "The review of what would land is in as clean under a guard its session was without before it handed in.");
        if (how == "save")
        {
            Assert.True(first.Refused, first.Text);
            Assert.StartsWith("not_saved:", first.Text);
            Assert.Equal((AttemptStatus.Running, null), (b.Run.Attempt(reviewing.AttemptId)!.Status, b.Run.Attempt(reviewing.AttemptId)!.Verdict));
            await b.OkAsync(session, "engineering_submit", Verdict(reviewing, "combined-1", EngineeringScheduler.Clean, "Nothing to fix."));
        }
        else Assert.False(first.Refused, first.Text);
        await b.UntilAsync(() => b.Run.TaskOf(task.Id)!.Status == WorkStatus.Accepted && b.Run.Landings[^1].Combined == CombinedReviewState.Valid && b.Dispatch.Idle, "the review of the combined result to be recorded and the branch read");
        var shown = await b.AgreeAsync("what would land, read by a session that ran without its guard (" + how + ")", RunStatus.Verified, landing: EngineeringBoard.Take(landed.Commit!));
        var (now, a) = (b.Run.Landings[^1], b.Run.Attempt(reviewing.AttemptId)!);
        Assert.Equal((false, true, null, "claude"), (a.Launch!.Seen, a.Launch.Missing, a.Guard, a.Launch.Ran));
        Assert.Equal((CombinedReviewState.Valid, EngineeringScheduler.Clean, ReviewFact.GuardMissing, false, null), (now.Combined, now.CombinedVerdict, now.Reviews, now.Reviewed, now.Label));
        Assert.All(shown.All, t => Assert.Contains("required guard missing, so it isn", t));
        Assert.All(shown.All, t => Assert.Contains(how == "save" ? "When its review was handed in, its session was restarted as " : "Before its review was handed in, its session was started as ", t));
        Assert.All(shown.All, t => Assert.DoesNotContain("a fresh session read the combined result itself, for your branch as it was checked, and found nothing to fix", t));
    }

    // ---------------------------------------------------------------- whoever reviews what would land is a reviewer, though the run is over (review 2)

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Whoever_reviews_what_would_land_is_kept_apart_as_any_reviewer_is_and_is_driven_by_nobody_until_that_review_is_in_though_the_run_itself_is_over(bool independent)
    {
        var (b, landed, task, reviewing, _) = await UnderReviewAsync(independent);
        await using var __ = b;
        Assert.False(EngineeringFeature.Live(b.Run));   // the run is over: only this review is still to come in
        var (reviewer, writer, earlier) = (reviewing.SessionId!, b.Attempt("a").SessionId!, b.Attempt(b.Kind(TaskKind.Review)).SessionId!);
        Assert.Equal(3, new[] { reviewer, writer, earlier }.Distinct().Count());

        // The session that reviewed the result alone, to the one reading what would land: never, whatever the option says.
        Assert.Equal(ReviewContact.Reviewers, b.Runs.Contact(earlier, reviewer));
        // An author and the lead: only where the run keeps its reviews independent, as for any review.
        Assert.Equal(independent ? ReviewContact.Author : null, b.Runs.Contact(writer, reviewer));
        Assert.Equal(independent ? ReviewContact.Lead : null, b.Runs.Contact("lead", reviewer));
        Assert.Equal(independent ? ReviewContact.Lead : null, b.Runs.Refusal("lead", "send_message", reviewer));
        Assert.Equal(ReviewContact.Reviewers, b.Runs.Refusal(earlier, "send_message", reviewer));
        // From the reviewer outwards nothing is closed, and nobody outside the run is concerned.
        Assert.Null(b.Runs.Contact(reviewer, "lead"));
        Assert.Null(b.Runs.Contact("someone", reviewer));
        // And nobody prompts, answers for or stops it by another way while it reads: LlamaTree gives it its work.
        foreach (var tool in new[] { "send_prompt", "answer_prompt", "interrupt_session", "stop_session", "close_session" })
            Assert.Contains("engineering run", b.Runs.Refusal("lead", tool, reviewer));
        Assert.Null(b.Runs.Refusal("lead", "send_prompt", writer));   // the run is over: its other sessions are nobody's any more

        // Its review in: nothing is kept apart any more, and the session is as any other.
        await b.OkAsync(reviewer, "engineering_submit", Verdict(reviewing, "combined-1", EngineeringScheduler.Clean, "Nothing to fix."));
        await b.UntilAsync(() => b.Run.TaskOf(task.Id)!.Status == WorkStatus.Accepted && b.Dispatch.Idle, "the review of the combined result to be recorded");
        Assert.Null(b.Runs.Contact(earlier, reviewer));
        Assert.Null(b.Runs.Contact("lead", reviewer));
        Assert.Null(b.Runs.Contact(writer, reviewer));
        Assert.Null(b.Runs.Refusal("lead", "send_prompt", reviewer));
        Assert.Equal(landed.Id, b.Run.Landings[^1].Id);
    }

    [Fact]
    public async Task A_clean_review_for_a_branch_that_is_still_where_it_was_counts_once_LlamaTree_has_read_the_branch_after_it_came_in_and_the_record_is_of_the_run_as_it_is_after_that_look()
    {
        // Of a real .NET project whose tests are seen to load the candidate's build: the only run whose landing can be called verified, so that the look is seen to be what it waits for.
        var (b, landed, task, reviewing, shown) = await UnderReviewAsync(strict: true);
        await using var _ = b;
        await b.OkAsync(reviewing.SessionId!, "engineering_submit", Verdict(reviewing, "combined-1", EngineeringScheduler.Clean, "Nothing to fix."));
        // Nobody asks: the look is LlamaTree's own, made because the review came in.
        await b.UntilAsync(() => b.Run.Landings[^1].Label == ResultLabel.Verified && b.Dispatch.Idle, "the review to count");
        var now = b.Run.Landings[^1];
        Assert.Equal((CombinedReviewState.Valid, true, reviewing.AttemptId, null, null), (now.Combined, now.Reviewed, now.Confirmed, now.MovedTo, now.Unread));
        // In between it was in and not yet counted, and said so; it was valid only after the look.
        Assert.Contains(shown, s => s.Combined == EngineeringCombined.Unconfirmed && s.Label == null && s.Reviewed != true);
        Assert.Equal(CombinedReviewState.Valid, shown.Last().Combined);
        await b.AgreeAsync("the review in and the branch seen where it was", RunStatus.Verified, landing: EngineeringBoard.Take(landed.Commit!));

        // The record written when the branch has moved since: the run as it is after the look made for it, not as it was before.
        b.Repo.Commit(("moved-again.txt", "1\n"));
        var record = await b.Runs.RecordAsync(b.RunId, b.Repo.Root, DateTime.UtcNow);
        var last = record["landings"]!.AsArray()[^1]!;
        Assert.Equal((CombinedReviewState.Invalidated, null, false), (last["combinedReview"]!.GetValue<string>(), last["label"]?.GetValue<string>(), last["current"]!.GetValue<bool>()));

        // A run kept before the look was noted: its review, in for a branch nobody has seen since, isn't counted until one look finds the branch where it was.
        var older = b.Run.Copy();
        var before = older.Landings[^1];
        (before.MovedTo, before.Confirmed) = (null, null);
        EngineeringCombined.Sync(older);
        Assert.Equal((EngineeringCombined.Unconfirmed, null, false), (before.Combined, before.Label, before.Reviewed));
    }

    // ---------------------------------------------------------------- two looks at the branch at once (review 3)

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Of_two_looks_at_the_branch_the_one_that_read_it_later_is_what_stands_whether_it_was_asked_for_while_the_earlier_was_under_way_or_after_it(bool whileUnderWay)
    {
        // Two looks used to read the branch at once, and this held each after its read and let them end in either
        // order. Since review 4 a look reads the branch and says what it found in one turn, so a second can't read
        // while the first is at it: what is told apart now is whether the second was asked for while the first was
        // under way, or after it.
        var (b, landed, _, _, _) = await UnderReviewAsync();
        await using var __ = b;
        await b.AgreeAsync("checked against the branch as it is", RunStatus.Verified, landing: EngineeringBoard.Take(landed.Commit!));
        Assert.Equal(landed.Id, b.Runs.Sight(b.RunId).Current);

        // The first look reads the branch where it was checked and is then held with what it read; the branch moves; the second reads it moved.
        var first = b.Barrier();
        var looks = 0;
        b.Runs.Where = async (folder, ct) =>
        {
            var n = Interlocked.Increment(ref looks);
            var where = await EngineeringLandings.WhereAsync(folder, ct);
            if (n == 1) await first.HoldAsync();
            return where;
        };
        var earlier = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        await first.ReachedAsync();
        b.Repo.Commit(("moved-again.txt", "1\n"));
        Task later;
        if (whileUnderWay)
        {
            later = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
            await Task.WhenAny(later, Task.Delay(TimeSpan.FromSeconds(1)));
            Assert.Equal((1, false), (looks, later.IsCompleted));   // it waits its turn, and has read nothing
            first.Open();
            await earlier;
        }
        else
        {
            first.Open();
            await earlier;
            later = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        }
        await later;

        // Nobody has looked since (a third look would put it right, and hide what the two left): the branch has moved, and that is what stands.
        Assert.Equal(2, looks);
        var sight = b.Runs.Sight(b.RunId);
        Assert.Null(sight.Current);
        Assert.Contains("Your branch has moved", sight.Unseen);
        var offer = EngineeringBoard.Offer(b.Run, sight)!;
        Assert.Equal((false, null), (offer.Current, offer.Commit));
        Assert.Contains("Your branch has moved", offer.Withheld);
        Assert.Null(b.Runs.PageOf(b.Run)["take"]?["command"]);
        Assert.Equal((b.Head(), CombinedReviewState.Invalidated), (b.Run.Landings[^1].MovedTo, b.Run.Landings[^1].Combined));
    }

    // ---------------------------------------------------------------- a look that began first and reads the branch last (review 4)

    [Theory]
    [InlineData("moved")]
    [InlineData("unreadable")]
    public async Task What_stands_of_the_branch_is_what_the_look_that_read_it_last_found_though_that_look_began_first(string what)
    {
        var (b, landed, _, _, _) = await UnderReviewAsync();
        await using var __ = b;
        await b.AgreeAsync("checked against the branch as it is", RunStatus.Verified, landing: EngineeringBoard.Take(landed.Commit!));
        Assert.Equal(landed.Id, b.Runs.Sight(b.RunId).Current);

        // The first look is held after it has begun and before it has read anything; whatever is read, by whichever look, is noted in the order it was read.
        var first = b.Barrier();
        var looks = 0;
        var read = new System.Collections.Concurrent.ConcurrentQueue<string?>();
        b.Runs.Where = async (folder, ct) =>
        {
            if (Interlocked.Increment(ref looks) == 1)
            {
                await first.HoldAsync();
                if (what == "unreadable")
                {
                    read.Enqueue(null);
                    throw new IOException("git couldn't be started");
                }
            }
            var where = await EngineeringLandings.WhereAsync(folder, ct);
            read.Enqueue(where.Tip);
            return where;
        };
        // The first look is the one a record is written after: what that record offers is what its own look found.
        var earlier = b.Runs.RecordAsync(b.RunId, b.Repo.Root, DateTime.UtcNow);
        await first.ReachedAsync();
        // A second look begins meanwhile. It waits for the first, or (were two to read at once) reads the branch where it was checked: it is given the time to.
        var later = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        await Task.WhenAny(later, Task.Delay(TimeSpan.FromSeconds(1.5)));
        if (what == "moved") b.Repo.Commit(("moved-again.txt", "1\n"));
        first.Open();
        var record = await earlier;
        await later;

        Assert.Equal(2, looks);
        var sight = b.Runs.Sight(b.RunId);
        if (what == "moved")
        {
            // Every read after the branch moved found it moved, and the first look's own record offers nothing: never the command for the branch as it was.
            Assert.Equal(b.Head(), read.Last());
            Assert.Null(record["result"]!["take"]);
            Assert.Contains("Your branch has moved", record["result"]!["takeWithheld"]!.GetValue<string>());
            Assert.Null(sight.Current);
            Assert.Contains("Your branch has moved", sight.Unseen);
            Assert.Null(b.Runs.PageOf(b.Run)["take"]?["command"]);
            Assert.Equal((b.Head(), CombinedReviewState.Invalidated), (b.Run.Landings[^1].MovedTo, b.Run.Landings[^1].Combined));
        }
        else
        {
            // What stands is what was read last, whichever look read it: a read that failed last leaves nothing offered, one that found the branch where it was offers it.
            Assert.Equal(read.Last() == null ? (null, true) : (landed.Id, false), (sight.Current, sight.Unseen?.Contains("couldn't read your branch") == true));
            // And a read that fails after that takes back what was offered, with why.
            b.Runs.Where = (_, _) => throw new IOException("git couldn't be started");
            await b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
            sight = b.Runs.Sight(b.RunId);
            Assert.Null(sight.Current);
            Assert.Contains("couldn't read your branch just now (git couldn't be started)", sight.Unseen);
            Assert.Null(EngineeringBoard.Offer(b.Run, sight)!.Commit);
        }
    }

    // ---------------------------------------------------------------- the branch and its commit are read as one, within a time (closing review)

    /// <summary>
    /// The folder is on another branch at T, and main has moved on to U. Between Git's commands the person switches
    /// to main. A look never gives "main at T", which was true at no moment: it gives a branch with that branch's own
    /// commit, here main at U once the switch is seen and the branch read again.
    /// </summary>
    [Fact]
    public async Task A_look_at_the_branch_never_pairs_one_branchs_name_with_another_branchs_commit_when_the_folder_is_switched_between_gits_commands()
    {
        using var repo = new TempRepo();
        var main = repo.Git("symbolic-ref", "--short", "HEAD").Trim();
        repo.Write("a.txt", "1\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "T");
        var t = repo.Git("rev-parse", "HEAD").Trim();
        repo.Write("a.txt", "2\n");
        repo.Git("commit", "-q", "-am", "U");
        var u = repo.Git("rev-parse", "HEAD").Trim();
        repo.Git("branch", "other", t);
        repo.Git("checkout", "-q", "other");

        var switched = 0;
        var where = await EngineeringLandings.LookAsync(repo.Root, default, () =>
        {
            if (Interlocked.Increment(ref switched) == 1) repo.Git("checkout", "-q", main);
            return Task.CompletedTask;
        });
        Assert.NotEqual((t, main), (where.Tip, where.Branch));   // main was never at T while it was looked at
        Assert.Equal((u, main), (where.Tip, where.Branch));
        Assert.Equal(2, switched);   // read again after the switch was seen, and it held still that time

        // A folder that is switched every time it is read can't be read: said, with nothing given.
        var flip = 0;
        var ex = await Assert.ThrowsAsync<IOException>(() => EngineeringLandings.LookAsync(repo.Root, default, () =>
        {
            repo.Git("checkout", "-q", Interlocked.Increment(ref flip) % 2 == 1 ? "other" : main);
            return Task.CompletedTask;
        }));
        Assert.Contains("changed while it was being read", ex.Message);
        Assert.Equal(EngineeringLandings.Reads, flip);
        // A folder that is no repository: Git says so, which is not "no branch and no commit yet"; where only the two are asked for, neither is given.
        using var plain = new TempFolder();
        await Assert.ThrowsAsync<IOException>(() => EngineeringLandings.LookAsync(plain.Path));
        Assert.Equal((null, null), await EngineeringLandings.WhereAsync(plain.Path));

        // Left alone: the branch and its commit, and with no branch checked out the commit alone.
        repo.Git("checkout", "-q", "other");
        Assert.Equal((t, "other"), await EngineeringLandings.LookAsync(repo.Root));
        repo.Git("checkout", "-q", "--detach", u);
        Assert.Equal((u, null), await EngineeringLandings.LookAsync(repo.Root));

        // Git given no time to answer: not read, and said so.
        var late = await Assert.ThrowsAsync<TimeoutException>(() => EngineeringLandings.LookAsync(repo.Root, default, null, TimeSpan.Zero));
        Assert.Contains("without finishing", late.Message);
        Assert.Equal((null, null), await EngineeringLandings.WhereAsync(repo.Root, default, TimeSpan.Zero));
    }

    /// <summary>
    /// A read of the branch that never comes back (a Git that hangs). The look gives up after its time: nothing is
    /// offered, with why, and the next look, the status and the record aren't left waiting behind it.
    /// </summary>
    [Fact]
    public async Task A_look_whose_read_of_the_branch_hangs_gives_up_after_its_time_offers_nothing_and_lets_the_next_look_through()
    {
        var (b, landed, _, _, _) = await UnderReviewAsync();
        await using var __ = b;
        Assert.Equal(landed.Id, b.Runs.Sight(b.RunId).Current);
        var never = new TaskCompletionSource<(string? Tip, string? Branch)>();
        var stopped = new TaskCompletionSource();
        b.Runs.Where = (_, ct) =>
        {
            ct.Register(() => stopped.TrySetResult());   // what was started for the read is told to stop
            return never.Task;
        };
        b.Runs.LookWithin = TimeSpan.FromMilliseconds(300);
        var hung = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        try { Assert.Same(hung, await Task.WhenAny(hung, Task.Delay(TimeSpan.FromSeconds(30)))); }
        finally { if (!hung.IsCompleted) never.TrySetResult((null, null)); }   // a look that would wait for ever isn't left behind by a failing test
        await hung;
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var sight = b.Runs.Sight(b.RunId);
        Assert.Null(sight.Current);
        Assert.Contains("couldn't read your branch just now", sight.Unseen);
        Assert.Contains("didn't answer within", sight.Unseen);
        Assert.Null(EngineeringBoard.Offer(b.Run, sight)!.Commit);
        Assert.Null(b.Runs.PageOf(b.Run)["take"]?["command"]);

        // The turn was given back: a look that can read finds the branch where it was checked, and offers it again.
        b.Runs.Where = EngineeringLandings.WhereAsync;
        b.Runs.LookWithin = TimeSpan.FromSeconds(60);
        var next = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        Assert.Same(next, await Task.WhenAny(next, Task.Delay(TimeSpan.FromSeconds(60))));
        await next;
        Assert.Equal(landed.Id, b.Runs.Sight(b.RunId).Current);
    }

    [Fact]
    public async Task While_one_look_at_the_branch_is_reading_it_another_waits_and_reads_it_as_it_is_after_that()
    {
        var (b, landed, _, _, _) = await UnderReviewAsync();
        await using var __ = b;
        Assert.Equal(landed.Id, b.Runs.Sight(b.RunId).Current);
        var first = b.Barrier();
        var looks = 0;
        b.Runs.Where = async (folder, ct) =>
        {
            if (Interlocked.Increment(ref looks) == 1) await first.HoldAsync();
            return await EngineeringLandings.WhereAsync(folder, ct);
        };
        var earlier = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        await first.ReachedAsync();
        var later = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        await Task.WhenAny(later, Task.Delay(TimeSpan.FromSeconds(1)));
        // Beginning a look and reading the branch are one step for a run: the second hasn't read anything while the first is at it.
        Assert.Equal((1, false), (looks, later.IsCompleted));
        first.Open();
        await earlier;
        await later;
        Assert.Equal((2, landed.Id), (looks, b.Runs.Sight(b.RunId).Current));
    }

    /// <summary>
    /// A look that waits its turn behind another has its time too: the time a look has in all, waiting included. When
    /// that runs out before its turn comes it is a look that couldn't read the branch, as one whose read hangs is:
    /// nothing is offered, with why, and whoever asked isn't left waiting behind the look that has the turn.
    /// </summary>
    [Fact]
    public async Task A_look_that_waits_its_turn_behind_another_gives_up_after_its_time_as_one_that_couldnt_read_the_branch_and_offers_nothing()
    {
        var (b, landed, _, _, _) = await UnderReviewAsync();
        await using var __ = b;
        Assert.Equal(landed.Id, b.Runs.Sight(b.RunId).Current);
        // The first look has its turn and a minute for it, and is held at its read. The second is asked for with less time than that.
        var first = b.Barrier();
        var looks = 0;
        b.Runs.Where = async (folder, ct) =>
        {
            if (Interlocked.Increment(ref looks) == 1) await first.HoldAsync();
            return await EngineeringLandings.WhereAsync(folder, ct);
        };
        var earlier = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        await first.ReachedAsync();
        b.Runs.LookWithin = TimeSpan.FromMilliseconds(300);
        var later = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        try { Assert.Same(later, await Task.WhenAny(later, Task.Delay(TimeSpan.FromSeconds(30)))); }
        finally { if (!later.IsCompleted) first.Open(); }   // a look that would wait for ever isn't left behind by a failing test
        await later;
        // It never had its turn and read nothing; the first is still at its read.
        Assert.Equal((1, false), (looks, earlier.IsCompleted));
        var sight = b.Runs.Sight(b.RunId);
        Assert.Null(sight.Current);
        Assert.Contains("couldn't read your branch just now", sight.Unseen);
        Assert.Contains("was still under way after", sight.Unseen);
        Assert.Null(EngineeringBoard.Offer(b.Run, sight)!.Commit);
        Assert.Null(b.Runs.PageOf(b.Run)["take"]?["command"]);

        // The first look ends having read the branch where it was checked. A later look has said since that it couldn't
        // look, so what the first read is not put back as what stands: nothing is offered until a look that reads it.
        first.Open();
        await earlier;
        Assert.Null(b.Runs.Sight(b.RunId).Current);
        // The turn is free: the next look reads the branch, finds it where it was checked, and offers it again.
        b.Runs.LookWithin = TimeSpan.FromSeconds(60);
        var next = b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        Assert.Same(next, await Task.WhenAny(next, Task.Delay(TimeSpan.FromSeconds(60))));
        await next;
        Assert.Equal((2, landed.Id), (looks, b.Runs.Sight(b.RunId).Current));
    }

    // ---------------------------------------------------------------- the budget while a review of what would land is under way (closing review)

    [Fact]
    public async Task A_time_budget_reached_while_a_review_of_what_would_land_is_under_way_stops_that_review_when_the_clock_is_next_looked_at_and_the_runs_result_stands()
    {
        var clock = new EngineeringBudgetTests.Clock(new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc));
        // Nobody is anywhere near their own time: only the run's budget can stop anything here. The run is over within
        // it, and a reviewer has what would land.
        var (b, landed, task, reviewing, _) = await UnderReviewAsync(limits: new EngineeringLimits { BudgetMinutes = 30, TaskMinutes = 600, LaunchMinutes = 600 }, clock: clock);
        await using var __ = b;
        Assert.Equal((RunStatus.Verified, null), (EngineeringScheduler.Status(b.Run), RunBudget.Stopped(b.Run)));

        // The reviewer reads on and says nothing. Within the budget, the clock's look changes nothing and saves nothing.
        clock.At = clock.At.AddMinutes(29);
        var version = b.Run.Version;
        await b.Runs.TickAsync();
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal((version, null), (b.Run.Version, RunBudget.Stopped(b.Run)));

        // Past it, still with nothing said by anyone: the next look notes the stop, and the review in hand is stopped as any work in hand is.
        clock.At = clock.At.AddMinutes(2);
        await b.Runs.TickAsync();
        await b.UntilAsync(() => b.Run.TaskOf(task.Id)!.Status == WorkStatus.Interrupted && b.Dispatch.Idle, "the review of what would land to be stopped");
        var stop = RunBudget.Stopped(b.Run)!;
        Assert.Equal((RunBudget.Minutes, clock.At), (stop.Kind, stop.At));
        Assert.Equal(reviewing.AttemptId, Assert.Single(stop.Recoverable).AttemptId);
        Assert.Contains(reviewing.SessionId!, b.Sessions.Stopped);
        Assert.StartsWith("The run reached its budget, so this was stopped: not a failure.", b.Run.TaskOf(task.Id)!.Note);
        // The run has its result, which is there to take as before; only the review of what would land waits for the budget.
        var stopped = await b.AgreeAsync("at its time budget with a review of what would land stopped", RunStatus.Verified, landing: EngineeringBoard.Take(landed.Commit!));
        Assert.All(stopped.All, t => Assert.Contains("time budget is 30 minutes by the clock from when it began, and 31 have gone by.", t));
        Assert.All(stopped.All, t => Assert.Contains("Its session was stopped, and the review is made afresh when the run goes on.", t));   // (an apostrophe before it is escaped in the JSON of three of them)
        Assert.NotEqual(true, b.Run.Landings[^1].Reviewed);

        // Raised by the person for that stop, the review is given out again and made afresh.
        var raised = await b.Coordinator.SendAsync(new RaiseBudget(null, 600, new BudgetBinding(b.RunId, stop.Id)));
        Assert.True(raised.Ok, raised.Message);
        var (_, again) = await ReviewingAsync(b, landed);
        Assert.NotEqual(reviewing.AttemptId, again.AttemptId);
    }

    // ---------------------------------------------------------------- the branch moves before any review of what was combined was asked for (review 4)

    [Theory]
    [InlineData("moved", false)]
    [InlineData("moved", true)]
    [InlineData("unreadable", false)]
    [InlineData("unreadable", true)]
    public async Task A_review_of_what_was_combined_is_refused_once_that_is_no_longer_what_is_offered_though_none_was_ever_asked_for_and_the_movement_is_kept(string what, bool byTheLead)
    {
        var (b, _) = await OverAsync();
        await using var __ = b;
        b.Repo.Commit(("moved.txt", "1\n"));
        var landed = await LandedAsync(b);
        await b.AgreeAsync("checked against a branch that moved", RunStatus.Verified, landing: EngineeringBoard.Take(landed.Commit!));
        // The control: it can be asked for as things are.
        Assert.Null(EngineeringCombined.WhyNot(b.Run, sight: b.Runs.Sight(b.RunId)));

        if (what == "moved") b.Repo.Commit(("moved-again.txt", "1\n"));
        else b.Runs.Where = (_, _) => throw new IOException("git couldn't be started");
        var why = byTheLead ? (await b.CallAsync("lead", "engineering_review_landing", new { })) is (true, var said) ? said : null
            : (await Assert.ThrowsAsync<ArgumentException>(() => b.Runs.ReviewLandingAsync(b.RunId, b.Repo.Root))).Message;

        Assert.NotNull(why);
        Assert.Contains(what == "moved" ? "moved" : "couldn't read your branch", why);
        Assert.DoesNotContain(b.Run.Tasks, t => t.Kind == TaskKind.CombinedReview);
        // What was seen of the branch is kept with the run, with no review to keep it for: its record says where the branch is, not where it was checked.
        if (what == "moved")
        {
            Assert.Equal(b.Head(), b.Run.Landings[^1].MovedTo);
            Assert.Equal(b.Head(), b.Runs.RecordOf(b.Run, DateTime.UtcNow)["target"]!["branchWasAt"]!.GetValue<string>());
        }
        else Assert.Equal("git couldn't be started", b.Run.Landings[^1].Unread);
        Assert.Null(EngineeringBoard.Offer(b.Run, b.Runs.Sight(b.RunId))!.Commit);
    }

    [Fact]
    public async Task Nobody_is_told_the_branch_moved_while_the_command_for_the_branch_as_it_was_is_still_offered()
    {
        var (b, landed, _, _, _) = await UnderReviewAsync();
        await using var __ = b;
        Assert.Equal(landed.Id, b.Runs.Sight(b.RunId).Current);
        // Everything anyone is told of the run from here on, as it would be shown at that moment: what the run says of the branch, and what is offered with it.
        var told = new System.Collections.Concurrent.ConcurrentQueue<(string? MovedTo, string? Offered)>();
        b.Runs.Changed += r => told.Enqueue((r.Landings[^1].MovedTo, EngineeringBoard.Offer(r, b.Runs.Sight(r.RunId))?.Commit));

        b.Repo.Commit(("moved-again.txt", "1\n"));
        await b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);

        Assert.Contains(told, t => t.MovedTo == b.Head());   // the control: it was told
        Assert.DoesNotContain(told, t => t.MovedTo != null && t.Offered != null);
    }

    // ---------------------------------------------------------------- a stopped run that has goes at landing (review 2)

    [Fact]
    public async Task A_stopped_run_that_has_goes_at_landing_and_a_review_of_what_would_land_offers_no_command_to_take_anything_anywhere_where_the_same_run_not_stopped_offers_one()
    {
        var (b, landed, task, reviewing, _) = await UnderReviewAsync();
        await using var __ = b;
        await b.OkAsync(reviewing.SessionId!, "engineering_submit", Verdict(reviewing, "combined-1", EngineeringScheduler.Clean, "Nothing to fix."));
        // Counted, which is all that offering it needs: what it is called (not verified here, the check being a script) changes nothing of what there is to take.
        await b.UntilAsync(() => b.Run.Landings[^1] is { Combined: CombinedReviewState.Valid, Reviewed: true } && b.Dispatch.Idle, "the review to count");
        var take = EngineeringBoard.Take(landed.Commit!);

        // Every place a command could be: the page, the lead's tool, the record (as data and as text) and the Run panel, each read for the run with what is known of it here.
        (string Where, string Text)[] Places(EngineeringRun run) =>
        [
            ("the page", b.Runs.PageOf(run).ToJsonString()), ("the lead's tool", EngineeringTools.View(run, "lead", b.Runs.Sight(run.RunId)).ToJsonString()),
            ("the record", b.Runs.RecordOf(run, DateTime.UtcNow).ToJsonString()), ("the record's text", EngineeringRecord.Text(b.Runs.RecordOf(run, DateTime.UtcNow))),
            ("the Run panel", b.Runs.PanelOf(run).ToJsonString()),
        ];

        // The control: the run as it is, over with its result, the branch seen where it was. One command, the same in every place.
        await b.AgreeAsync("live, reviewed for the branch", RunStatus.Verified, landing: take);
        Assert.All(Places(b.Run), p => Assert.True(p.Text.Contains(take), p.Where + " should offer " + take));

        // The same run with everything it has (two goes' worth of history, the review of what would land, what is known
        // of the branch here), but stopped. No normal route leads here: stopping is refused once a run has its result.
        var refused = await b.Coordinator.SendAsync(new Cancel());
        Assert.Equal((false, RunPhase.Active), (refused.Ok, b.Run.Phase));
        var stopped = b.Run.Copy();
        stopped.Phase = RunPhase.Cancelled;
        Assert.Equal(RunStatus.Cancelled, EngineeringScheduler.Status(stopped));
        Assert.Equal((1, CombinedReviewState.Valid, true), (stopped.Tasks.Count(t => t.Kind == TaskKind.CombinedReview), stopped.Landings[^1].Combined, stopped.Landings[^1].Takeable));
        Assert.Null(EngineeringBoard.Offer(stopped, b.Runs.Sight(stopped.RunId)));
        foreach (var (where, text) in Places(stopped))
        {
            Assert.False(text.Contains("git merge"), where + " offers a command for a stopped run: " + text[Math.Max(0, text.IndexOf("git merge", StringComparison.Ordinal) - 200)..]);
        }
        var page = b.Runs.PageOf(stopped);
        Assert.Null(page["take"]);
        var record = b.Runs.RecordOf(stopped, DateTime.UtcNow);
        Assert.Null(record["result"]);
        // The record still says what was looked at, as history: each go is there, none is current and none has a command.
        Assert.Equal(stopped.Landings.Count, record["landings"]!.AsArray().Count);
        Assert.All(record["landings"]!.AsArray(), l => Assert.Equal((false, null), (l!["current"]!.GetValue<bool>(), l["take"]?.GetValue<string>())));
        var view = EngineeringTools.View(stopped, "lead", b.Runs.Sight(stopped.RunId));
        Assert.Equal((null, null), (view["take"]?.ToJsonString(), view["landing"]?.ToJsonString()));
    }
}
