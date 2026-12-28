using System.Collections.Concurrent;
using LlamaTree.Relay;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// A run carried out: the scheduler's decisions turned into worktrees, sessions, recorded results, a combined candidate
/// and checks, with real Git and real commands and only the agents played by the test. Also the boundary round it:
/// which sessions a run has, what its tools refuse, and that a run and a workflow can't have the same session.
/// </summary>
public class EngineeringDispatchTests
{
    /// <summary>The workers' sessions: nothing runs, the test does what an agent would.</summary>
    internal sealed class Sessions : IWorkerSessions
    {
        public EngineeringCoordinator Coordinator = null!;
        public readonly ConcurrentQueue<(string Id, string Name, string Command, string Brief, string Directory, SessionWork Work, bool BoundFirst)> Started = new();
        public readonly ConcurrentQueue<string> Stopped = new();
        public Func<string, string?> Refuse = _ => null;
        private int n;

        public async Task<string> StartAsync(string lead, string name, string command, string brief, string directory, SessionWork work, Func<string, Task> bound)
        {
            if (Refuse(name) is { } why) throw new ControlException(why);
            var id = "s" + Interlocked.Increment(ref n);
            await bound(id);
            // By the time it starts, the run already has it down as this attempt's worker.
            var run = Coordinator.Run;
            Started.Enqueue((id, name, command, brief, directory, work, run.Worker(run.Attempt(work.Attempt)?.WorkerId)?.SessionId == id));
            return id;
        }

        public void Stop(string lead, string session) => Stopped.Enqueue(session);

        /// <summary>
        /// What a session is found to have been started with, given the command it was started with: that command,
        /// as a real session answers, unless a test says otherwise (another command, or null for one that can't be read).
        /// </summary>
        public Func<string, string?> Ran = command => command;
        public string? CommandOf(string session) => Started.FirstOrDefault(s => s.Id == session) is { Id: not null } s ? Ran(Restarts.TryGetValue(session, out var again) ? again.Command : s.Command) : null;

        /// <summary>
        /// A session started again in the window, with whatever command it has by then (the person can edit it): the
        /// same session, another process. A test that has no way of telling one start from the next sets <see cref="Stamps"/> false.
        /// </summary>
        public readonly ConcurrentDictionary<string, (string Command, int Start)> Restarts = new();
        public bool Stamps = true;
        public void Restart(string session, string command) => Restarts.AddOrUpdate(session, _ => (command, 2), (_, was) => (command, was.Start + 1));
        public SessionStart? StartOf(string session) => CommandOf(session) is { } command ? new SessionStart(command, Stamps ? "start " + (Restarts.TryGetValue(session, out var again) ? again.Start : 1) : null) : null;

        /// <summary>What a session's agent says its conversation has used, when a test gives it one.</summary>
        public Func<string, LlamaTree.Sessions.TokenUse?> UsedBy = _ => null;
        public LlamaTree.Sessions.TokenUse? Used(string session) => UsedBy(session);
        /// <summary>The conversation each session's agent says it is in; none unless a test gives one.</summary>
        public Func<string, string?> ConversationOf = _ => null;
        public SessionRead Read(string session) => new(UsedBy(session), ConversationOf(session));

        public readonly ConcurrentQueue<(string Session, string Text)> Prompted = new();
        public bool Running(string session) => Started.Any(s => s.Id == session) && !Stopped.Contains(session);
        public void Prompt(string session, string text) => Prompted.Enqueue((session, text));
    }

    internal sealed class Fixture : IAsyncDisposable
    {
        public readonly TempRepo Repo = new();
        public readonly TempFolder Data = new();
        public readonly Sessions Sessions = new();
        public readonly EngineeringCoordinator Coordinator;
        public readonly EngineeringDispatch Dispatch;
        public readonly string Base;

        public readonly EngineeringStore Store;

        /// <param name="files">More files for the starting commit.</param>
        /// <param name="checks">The run's checks, in place of the rule that a + b is 10 or less.</param>
        /// <param name="save">How the run is saved, in place of the store's own way: for a save that fails.</param>
        public Fixture(IWorkspaces? workspaces = null, EngineeringLimits? limits = null, bool choose = false, (string, string)[]? files = null, CheckProfile? checks = null,
            Func<EngineeringStore, EngineeringRun, Task>? save = null, bool attach = true)
        {
            Repo.Commit([("a.txt", "4\n"), ("b.txt", "4\n"), ("lib.py", "def total(a, b):\n    return a + b\n"),
                ("rule.cmd", "@echo off\r\nset /p A=<a.txt\r\nset /p B=<b.txt\r\nset /a S=A+B\r\necho sum %S%\r\nif %S% GTR 10 exit /b 1\r\n"),
                ("rule.sh", "S=$(( $(cat a.txt) + $(cat b.txt) ))\necho \"sum $S\"\n[ \"$S\" -le 10 ] || exit 1\n"), .. files ?? []]);
            Base = Repo.Git("rev-parse", "HEAD").Trim();
            var store = Store = new EngineeringStore(Data.Path);
            var run = new EngineeringRun
            {
                RunId = "run1", LeadSessionId = "lead", RepoIdentity = Repo.Root, BaseCommit = Base, Goal = "Raise a and b, keeping a + b at 10 or less.",
                AutoAssign = !choose,
                Limits = limits ?? new EngineeringLimits { FixRounds = 0 },   // nothing is sent back to be mended unless a test is about that
                Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }],
                Checks = [checks ?? new CheckProfile
                {
                    Id = "rule", Name = "Rule",
                    Steps = [OperatingSystem.IsWindows() ? new CheckStep { Executable = "cmd", Arguments = ["/d", "/c", ".\\rule.cmd"] } : new CheckStep { Executable = "sh", Arguments = ["rule.sh"] }],
                }],
            };
            Coordinator = new EngineeringCoordinator(run, new EngineeringScheduler(), save: save == null ? store.SaveAsync : r => save(store, r));
            Sessions.Coordinator = Coordinator;
            Dispatch = new EngineeringDispatch(Coordinator, Sessions, workspaces ?? new GitWorkspaces(), new TeamSnapshots(), new CheckRunner(store));
            if (attach) Dispatch.Attach();
        }

        public EngineeringRun Run => Coordinator.Run;
        public EngineeringTask Task(string key) => Run.Tasks.Single(t => t.Key == key);
        public EngineeringTask Kind(string kind) => Run.Tasks.Last(t => t.Kind == kind);
        public EngineeringAttempt Attempt(EngineeringTask t) => Run.Attempt(Run.TaskOf(t.Id)!.CurrentAttemptId)!;

        public Task<EngineeringResult> PlanAsync(params (string Key, string Scope)[] tasks) => Coordinator.SendAsync(new SubmitPlan("p1", 0, new PlanProposal
        {
            Tasks = [.. tasks.Select(t => new PlannedTask { Key = t.Key, Title = "Change " + t.Key, AllowedRoleIds = ["writer"], WriteScopes = [t.Scope], Acceptance = [t.Key + " is raised"] })],
        }));

        /// <summary>Waits for something the run does by itself. No fixed sleeps: it's looked at until it's so, or a minute is up.</summary>
        public async Task UntilAsync(Func<bool> so, string what)
        {
            for (var until = DateTime.UtcNow.AddMinutes(1); !so(); await System.Threading.Tasks.Task.Delay(20))
                if (DateTime.UtcNow > until)
                    throw new TimeoutException($"Waited a minute for: {what}. Tasks: {string.Join(", ", Run.Tasks.Select(t => $"{t.Kind}/{t.Key}={t.Status} {t.Note}"))}");
        }

        /// <summary>
        /// The worker with a task hands in, as its agent would through the run's tool. A review is one step. Work that
        /// changes files is two: handed in, and then, once LlamaTree has frozen the folder, confirmed with the token
        /// for exactly what was frozen. A hand-in that is refused when it is frozen is left refused, with why on its task.
        /// </summary>
        public async Task HandInAsync(EngineeringTask task, string? verdict = null)
        {
            var a = Attempt(task);
            // Through what carries out the run's work, as the tool sends it: the folder of someone who writes is read inside this call.
            var r = await Dispatch.HandInAsync(new SubmitResult(Guid.NewGuid().ToString("N"), a.WorkerId, task.Id, a.AttemptId, a.HandoffId, "Done.", verdict));
            Assert.True(r.Ok, r.Message);
            if (task.Kind == TaskKind.Review) return;
            await UntilAsync(() => !AttemptStatus.CapturePending(Run.Attempt(a.AttemptId)!), "the folder that was handed in to be frozen");
            if (Run.Attempt(a.AttemptId) is not { } frozen || !AttemptStatus.Frozen(frozen)) return;
            var confirmed = await Coordinator.SendAsync(new ConfirmResult(Guid.NewGuid().ToString("N"), a.WorkerId, task.Id, a.AttemptId, a.HandoffId, EngineeringScheduler.CaptureToken(frozen)!));
            Assert.True(confirmed.Ok, confirmed.Message);
        }

        public async ValueTask DisposeAsync()
        {
            await UntilAsync(() => Dispatch.Idle, "the run to come to rest");
            await Coordinator.DisposeAsync();
            // Every worktree made beside the repository, noted in the run or not.
            foreach (var worktree in Directory.EnumerateDirectories(Path.GetDirectoryName(Repo.Root)!, Path.GetFileName(Repo.Root) + "-eng-*"))
                try { FileSystemFixtures.DeleteTree(worktree); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Repo.Dispose();
            Data.Dispose();
        }
    }

    [Fact]
    public async Task A_run_goes_from_plan_to_a_verified_candidate_with_only_the_agents_played()
    {
        await using var f = new Fixture();
        f.Repo.Write("notes.txt", "the lead's own, not committed\n");
        var before = f.Repo.Snapshot();
        // The lead's conversation was there before the run, and had used this much by the time it began.
        f.Sessions.UsedBy = id => id == "lead" ? new(90_000, 80_000, 900) : null;
        Assert.True((await f.PlanAsync(("a", "a.txt"), ("b", "b.txt"))).Ok);

        // Two writers, each started in a worktree of its own at the run's starting commit, on a branch named by the run.
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "both writers' sessions");
        foreach (var s in f.Sessions.Started)
        {
            Assert.True(s.BoundFirst, "the session was the attempt's before it started");
            Assert.Equal(("codex", "run1"), (s.Command, s.Work.Run));
            Assert.NotEqual(f.Repo.Root, s.Directory);
            Assert.Equal(f.Base, new TempRepoAt(s.Directory).Head());
            Assert.Contains($"attemptId {s.Work.Attempt}", s.Brief);
            Assert.Contains("engineering_submit", s.Brief);
        }
        Assert.Equal(2, f.Repo.Git("for-each-ref", "--format=%(refname)", "refs/heads/team").Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(b => b.Contains("/eng-run1-")));
        var (a, b) = (f.Attempt(f.Task("a")), f.Attempt(f.Task("b")));
        Assert.Equal((f.Base, f.Base), (a.StartCommit, b.StartCommit));
        Assert.Contains(f.Sessions.Started, s => s.Directory == a.Worktree && s.Work.Attempt == a.AttemptId);

        // Each does its work in its own folder, without committing, and hands in.
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");
        File.WriteAllText(Path.Combine(b.Worktree!, "b.txt"), "5\n");
        await f.HandInAsync(f.Task("a"));
        await f.HandInAsync(f.Task("b"));

        // From there the app goes on by itself: both recorded, combined, checked, and a reviewer started on the candidate.
        await f.UntilAsync(() => f.Sessions.Started.Count == 3 && f.Kind(TaskKind.Verification).Status == WorkStatus.Accepted, "the checks to pass and the reviewer to start");
        var candidate = f.Kind(TaskKind.Integration).OutputCommit!;
        Assert.Equal(("5", "5"), (f.Repo.Git("show", candidate + ":a.txt").Trim(), f.Repo.Git("show", candidate + ":b.txt").Trim()));
        var evidence = Assert.Single(f.Run.Evidence);
        Assert.Equal((CheckOutcome.Passed, candidate), (evidence.Outcome, evidence.CandidateCommit));
        var review = f.Sessions.Started.Last();
        // The reviewer's session is started so that it can't change files, and is told so.
        Assert.Equal(("claude --disallowedTools Edit,Write,NotebookEdit", candidate), (review.Command, new TempRepoAt(review.Directory).Head()));
        Assert.Contains("change no files", review.Brief);
        Assert.Contains("started so that it can't change files", review.Brief);
        Assert.NotNull(f.Attempt(f.Kind(TaskKind.Review)).Guard);
        // A writer that has handed in keeps its session: the run may have another task for it.
        Assert.Empty(f.Sessions.Stopped);
        Assert.Equal(RunStatus.Verifying, EngineeringScheduler.Status(f.Run));

        // From here each session's agent says what it has used: the writers (Codex) do, the reviewer's doesn't.
        f.Sessions.UsedBy = id => id == "lead" ? new(95_000, 84_000, 1_000) : f.Sessions.Started.Any(s => s.Id == id && s.Command == "codex") ? new(2_000, 1_500, 300) : null;
        await f.HandInAsync(f.Kind(TaskKind.Review), "clean");
        await f.UntilAsync(() => EngineeringScheduler.Status(f.Run) == RunStatus.Verified, "the run to be verified");
        Assert.True(f.Attempt(f.Kind(TaskKind.Review)).FolderUnchanged);   // counted because its folder was as it was given
        // What the run used is in its numbers: both writers from their first word, the lead from the run's start, the reviewer named as missing.
        await f.UntilAsync(() => f.Run.Ledger.Count(u => u.Used != null) == 3 && f.Run.Ledger.Sum(u => u.Used?.Sent ?? 0) == 9_000 && f.Run.Ledger.Count == 4, "what the sessions used to be recorded");
        // The reviewer's agent doesn't say: its session is kept as one that took part, with nothing counted, which is unknown and not none.
        Assert.Null(f.Run.Ledger.Single(u => u.Role == "Reviewer").Used);
        var tokens = EngineeringBoard.Summary(f.Run, DateTime.UtcNow)["tokens"]!;
        Assert.Equal((9_000L, 7_000L, 700L, 1), (tokens["sent"]!.GetValue<long>(), tokens["cached"]!.GetValue<long>(), tokens["written"]!.GetValue<long>(), tokens["notCounted"]!.GetValue<int>()));
        Assert.Equal(RunStatus.Verified, EngineeringScheduler.Status(f.Run));   // recording numbers changed nothing about the result
        // Each go at the checks is kept with what it was for: the starting commit as it is, and the candidate's own, which names its evidence.
        // Nothing else had anything they share, so each waited for nothing: 0, which is known.
        Assert.Equal((CheckPurpose.Candidate, 0L), (evidence.Purpose, evidence.WaitedMs));
        Assert.Equal((CheckPurpose.Baseline, 0L), (f.Run.Preflight!.Checks[0].Purpose, f.Run.Preflight.Checks[0].WaitedMs));
        Assert.Equal(evidence.EvidenceId, Assert.Single(f.Run.CheckGoes, g => g.Purpose == CheckPurpose.Candidate).EvidenceId);
        Assert.Contains(f.Run.CheckGoes, g => g.Purpose == CheckPurpose.Baseline && g.Commit == f.Run.BaseCommit);
        Assert.All(f.Run.CheckGoes, g => Assert.True(g.Purpose is CheckPurpose.Baseline or CheckPurpose.Candidate or CheckPurpose.Probe && g.WaitedMs == 0, g.ToString()));
        var numbers = EngineeringBoard.Summary(f.Run, DateTime.UtcNow);
        Assert.Equal((1, f.Run.CheckGoes.Count, 0.0), (numbers["checkRuns"]!.GetValue<int>(), numbers["checkGoes"]!.GetValue<int>(), numbers["waits"]!["forSomethingShared"]!.GetValue<double>()));
        // Three sessions (two writers and a reviewer), a go each; every go says when its task was ready for it and when it was over.
        Assert.Equal((3, 3), (numbers["sessions"]!.GetValue<int>(), numbers["attempts"]!.GetValue<int>()));
        Assert.All(f.Run.Attempts, a => Assert.True(a.ReadyAt <= a.ReservedAt && a.EndedAt >= a.ReservedAt, $"{a.AttemptId}: ready {a.ReadyAt}, reserved {a.ReservedAt}, ended {a.EndedAt}"));
        Assert.DoesNotContain(numbers["cannotTell"]!.AsArray(), c => c!.GetValue<string>().Contains("stood ready") || c.GetValue<string>().Contains("(diagnostic)"));
        // Over: nobody's session is left running.
        await f.UntilAsync(() => f.Sessions.Stopped.Distinct().Count() == 3, "every session to be stopped");

        // Everything the run made is kept from Git's cleanup under its own refs, and the lead's folder never moved.
        Assert.Equal(candidate, await CandidateBuilder.RetainedAsync(f.Repo.Root, "run1", f.Attempt(f.Kind(TaskKind.Integration)).AttemptId));
        Assert.Equal(f.Task("a").OutputCommit, await CandidateBuilder.RetainedAsync(f.Repo.Root, "run1", a.AttemptId));
        Assert.Equal(before, f.Repo.Snapshot());
        Assert.Equal(f.Base, f.Repo.Git("rev-parse", "main").Trim());
    }

    /// <summary>A folder that's a worktree, to ask what it's on.</summary>
    private sealed class TempRepoAt(string folder)
    {
        public string Head()
        {
            var psi = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var arg in new[] { "rev-parse", "HEAD" }) psi.ArgumentList.Add(arg);
            using var p = System.Diagnostics.Process.Start(psi)!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return text.Trim();
        }
    }

    [Fact]
    public async Task Pieces_that_pass_alone_and_break_the_rule_together_end_with_a_failed_check_not_a_verified_run()
    {
        await using var f = new Fixture();
        Assert.True((await f.PlanAsync(("a", "a.txt"), ("b", "b.txt"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "both writers' sessions");
        File.WriteAllText(Path.Combine(f.Attempt(f.Task("a")).Worktree!, "a.txt"), "6\n");
        File.WriteAllText(Path.Combine(f.Attempt(f.Task("b")).Worktree!, "b.txt"), "6\n");
        await f.HandInAsync(f.Task("a"));
        await f.HandInAsync(f.Task("b"));

        await f.UntilAsync(() => f.Kind(TaskKind.Verification).Status == WorkStatus.Failed, "the checks to fail");

        // Git combined them without complaint; the app's own check is what caught it.
        Assert.Equal(WorkStatus.Accepted, f.Kind(TaskKind.Integration).Status);
        Assert.Contains("failed (exit code 1)", f.Kind(TaskKind.Verification).Note);
        Assert.Contains("so the change broke it", f.Kind(TaskKind.Verification).Note);
        Assert.Equal(CheckOutcome.Failed, Assert.Single(f.Run.Evidence).Outcome);
        await f.UntilAsync(() => f.Sessions.Started.Count == 3, "the reviewer");
        await f.HandInAsync(f.Kind(TaskKind.Review), "clean");
        await f.UntilAsync(() => f.Kind(TaskKind.Review).Status == WorkStatus.Accepted, "the review to be recorded");
        Assert.Equal(RunStatus.NeedsDecision, EngineeringScheduler.Status(f.Run));   // a clean review doesn't outvote it
    }

    [Fact]
    public async Task The_checks_are_tried_on_the_starting_commit_while_the_work_is_under_way_and_said_not_to_notice_broken_code_when_they_dont()
    {
        await using var f = new Fixture();
        // One task may change a source file. The run's check only adds up two text files: it can't notice that file broken.
        Assert.True((await f.PlanAsync(("a", "a.txt"), ("lib", "lib.py"))).Ok);

        await f.UntilAsync(() => f.Run.Preflight != null, "the checks to be tried on the starting commit");
        var tried = Assert.Single(f.Run.Preflight!.Checks);
        Assert.Equal((CheckOutcome.Passed, "lib.py", false), (tried.Outcome, tried.Broke, tried.Noticed));
        var said = EngineeringBoard.Preflight(f.Run).ToList();
        Assert.Contains(said, p => p.Tone == "success" && p.Text.Contains("pass on the commit the run started from"));
        Assert.Contains(said, p => p.Tone == "danger" && p.Text.Contains("lib.py broken on purpose") && p.Text.Contains("still passed"));
        Assert.Contains("Look at this.", EngineeringBoard.Panel(f.Run).ToJsonString());
        // All of it in copies: the lead's folder and branch are as they were, and the work goes on meanwhile.
        Assert.Equal((f.Base, ""), (f.Repo.Git("rev-parse", "HEAD").Trim(), f.Repo.Git("status", "--porcelain").Trim()));
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "both writers' sessions");
    }

    [Fact]
    public async Task A_review_whose_reviewer_changed_what_it_was_reviewing_isnt_counted()
    {
        await using var f = new Fixture();
        Assert.True((await f.PlanAsync(("a", "a.txt"), ("b", "b.txt"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "both writers' sessions");
        File.WriteAllText(Path.Combine(f.Attempt(f.Task("a")).Worktree!, "a.txt"), "5\n");
        File.WriteAllText(Path.Combine(f.Attempt(f.Task("b")).Worktree!, "b.txt"), "5\n");
        await f.HandInAsync(f.Task("a"));
        await f.HandInAsync(f.Task("b"));
        await f.UntilAsync(() => f.Sessions.Started.Count == 3 && f.Kind(TaskKind.Verification).Status == WorkStatus.Accepted, "the checks to pass and the reviewer to start");

        // The reviewer "fixes" something while it reads, and adds a file, whatever it was told and however it was started.
        var folder = f.Sessions.Started.Last().Directory;
        File.WriteAllText(Path.Combine(folder, "a.txt"), "6\n");
        File.WriteAllText(Path.Combine(folder, "notes-from-review.txt"), "looked fine\n");
        await f.HandInAsync(f.Kind(TaskKind.Review), "clean");

        await f.UntilAsync(() => f.Kind(TaskKind.Review).Status != WorkStatus.Submitted && f.Dispatch.Idle, "the review to be settled");
        var review = f.Kind(TaskKind.Review);
        Assert.Equal(WorkStatus.Failed, review.Status);
        Assert.Contains("changed what it was reviewing", review.Note);
        Assert.Contains("a.txt", review.Note);
        Assert.Contains("notes-from-review.txt", review.Note);
        Assert.NotEqual(RunStatus.Verified, EngineeringScheduler.Status(f.Run));   // a "clean" from it verifies nothing
        Assert.Equal("retry", EngineeringBoard.Again(f.Run, review));              // and the person can have it reviewed again
    }

    [Fact]
    public async Task A_failed_check_is_mended_from_the_candidate_and_what_is_verified_is_the_mended_one()
    {
        await using var f = new Fixture(limits: new EngineeringLimits { FixRounds = 1, KeepSessions = false });   // each mending in a session of its own here
        Assert.True((await f.PlanAsync(("a", "a.txt"), ("b", "b.txt"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "both writers' sessions");
        File.WriteAllText(Path.Combine(f.Attempt(f.Task("a")).Worktree!, "a.txt"), "6\n");
        File.WriteAllText(Path.Combine(f.Attempt(f.Task("b")).Worktree!, "b.txt"), "6\n");
        await f.HandInAsync(f.Task("a"));
        await f.HandInAsync(f.Task("b"));
        await f.UntilAsync(() => f.Sessions.Started.Count == 3 && f.Kind(TaskKind.Verification).Status == WorkStatus.Failed, "the checks to fail and the reviewer to start");
        var first = f.Kind(TaskKind.Integration).OutputCommit!;
        await f.HandInAsync(f.Kind(TaskKind.Review), "clean");

        // Someone who writes is started in a worktree holding the candidate exactly, and told what failed and what the checks are.
        await f.UntilAsync(() => f.Sessions.Started.Count == 4, "a session to mend it");
        var fix = f.Kind(TaskKind.Fix);
        var mending = f.Attempt(fix);
        Assert.Equal((first, "6", "6"), (mending.StartCommit, File.ReadAllText(Path.Combine(mending.Worktree!, "a.txt")).Trim(), File.ReadAllText(Path.Combine(mending.Worktree!, "b.txt")).Trim()));
        var brief = f.Sessions.Started.Last().Brief;
        Assert.Contains("mend the run's combined result", brief);
        Assert.Contains("failed (exit code 1)", brief);
        Assert.Contains("rule", brief);
        Assert.Contains("You may change files only under: a.txt, b.txt.", brief);   // where the plan's tasks could write, and no further

        // Mended by reaching outside that, it's refused like any other task's result, with the work kept; given out again, it's done within.
        File.WriteAllText(Path.Combine(mending.Worktree!, "rule.cmd"), "@exit /b 0\r\n");
        File.WriteAllText(Path.Combine(mending.Worktree!, "rule.sh"), "exit 0\n");
        await f.HandInAsync(fix);
        await f.UntilAsync(() => f.Kind(TaskKind.Fix).Status == WorkStatus.Failed, "the mending to be refused");
        Assert.Contains("rule.", f.Kind(TaskKind.Fix).Note);
        Assert.True(File.Exists(Path.Combine(mending.Worktree!, "rule.cmd")));
        Assert.Equal(WorkStatus.Pending, f.Kind(TaskKind.Verification).Status);   // nothing is checked until it's mended properly
        Assert.True((await f.Coordinator.SendAsync(new Retry(fix.Id, DecisionBinding.Of(f.Coordinator.Run, f.Coordinator.Run.TaskOf(fix.Id)!)))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 5, "another session to mend it");
        fix = f.Kind(TaskKind.Fix);
        mending = f.Attempt(fix);
        Assert.Equal(first, mending.StartCommit);

        File.WriteAllText(Path.Combine(mending.Worktree!, "a.txt"), "4\n");
        await f.HandInAsync(fix);
        await f.UntilAsync(() => f.Sessions.Started.Count == 6 && f.Kind(TaskKind.Verification).Status == WorkStatus.Accepted, "the checks to pass on the mended candidate and its review to start");
        await f.HandInAsync(f.Kind(TaskKind.Review), "clean");
        await f.UntilAsync(() => EngineeringScheduler.Status(f.Run) == RunStatus.Verified, "the run to be verified");

        // What is verified is the mended candidate: built on the first, kept in the repository, and what the passing checks ran on.
        var candidate = f.Run.CandidateTask()!.OutputCommit!;
        Assert.NotEqual(first, candidate);
        Assert.Equal(first, f.Repo.Git("rev-parse", candidate + "^").Trim());
        Assert.Equal(("4", "6"), (f.Repo.Git("show", candidate + ":a.txt").Trim(), f.Repo.Git("show", candidate + ":b.txt").Trim()));
        Assert.Equal([(first, CheckOutcome.Failed), (candidate, CheckOutcome.Passed)], f.Run.Evidence.Select(e => (e.CandidateCommit, e.Outcome)));
        Assert.Equal("4", File.ReadAllText(Path.Combine(f.Repo.Root, "a.txt")).Trim());   // the person's own folder is as it was
    }

    [Fact]
    public async Task A_worker_past_its_time_is_stopped_and_its_task_held_for_the_person()
    {
        await using var f = new Fixture(limits: new EngineeringLimits { TaskMinutes = 0, FixRounds = 0 });
        Assert.True((await f.PlanAsync(("a", "a.txt"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        var late = f.Attempt(f.Task("a"));
        File.WriteAllText(Path.Combine(late.Worktree!, "a.txt"), "5\n");

        // The clock is looked at: it's past its time.
        Assert.True((await f.Coordinator.SendAsync(new Tick())).Ok);
        await f.UntilAsync(() => f.Task("a").Status == WorkStatus.Interrupted, "the task to be held");
        Assert.Contains("s1", f.Sessions.Stopped);
        Assert.Contains("wasn't handed in within 0 minutes", f.Task("a").Note);
        Assert.Contains(late.Worktree!, f.Task("a").Note);
        Assert.Equal("5", File.ReadAllText(Path.Combine(late.Worktree!, "a.txt")).Trim());   // what it did is still there
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");
        Assert.Single(f.Sessions.Started);   // nobody else is given it by itself

        // It can hand nothing in any more; the person gives the task out again, and someone starts afresh.
        Assert.Equal("superseded", (await f.Coordinator.SendAsync(new SubmitResult("late", late.WorkerId, late.TaskId, late.AttemptId, late.HandoffId, "Done."))).Code);
        Assert.True((await f.Coordinator.SendAsync(new Release(f.Task("a").Id, DecisionBinding.Of(f.Coordinator.Run, f.Task("a"))))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "a new session for it");
        Assert.NotEqual(late.AttemptId, f.Attempt(f.Task("a")).AttemptId);
    }

    [Fact]
    public async Task A_result_outside_what_the_task_may_change_is_refused_with_the_work_kept()
    {
        await using var f = new Fixture();
        Assert.True((await f.PlanAsync(("a", "a.txt"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        var attempt = f.Attempt(f.Task("a"));
        File.WriteAllText(Path.Combine(attempt.Worktree!, "a.txt"), "5\n");
        File.WriteAllText(Path.Combine(attempt.Worktree!, "b.txt"), "1\n");   // not its to change

        await f.HandInAsync(f.Task("a"));
        await f.UntilAsync(() => f.Task("a").Status == WorkStatus.Failed, "the result to be refused");

        Assert.Contains("1 file outside what the task may change (a.txt): b.txt", f.Task("a").Note);
        Assert.Contains(attempt.Worktree!, f.Task("a").Note);
        Assert.Equal("1", File.ReadAllText(Path.Combine(attempt.Worktree!, "b.txt")).Trim());              // the folder is as the worker left it
        Assert.NotNull(await CandidateBuilder.RetainedAsync(f.Repo.Root, "run1", attempt.AttemptId));       // and what it made is kept to look at
        Assert.Equal(WorkStatus.Pending, f.Kind(TaskKind.Integration).Status);                              // nothing was built on it
    }

    [Fact]
    public async Task A_session_that_cant_be_started_fails_its_task_with_the_reason()
    {
        await using var f = new Fixture();
        f.Sessions.Refuse = _ => "A rule in LlamaTree's Permissions stops this session starting sessions.";

        Assert.True((await f.PlanAsync(("a", "a.txt"))).Ok);
        await f.UntilAsync(() => f.Task("a").Status == WorkStatus.Failed && f.Dispatch.Idle, "the start to fail");

        Assert.Equal("Its session couldn't be started: A rule in LlamaTree's Permissions stops this session starting sessions.", f.Task("a").Note);
        Assert.Empty(f.Sessions.Started);
        Assert.Null(f.Run.Workers.Single().SessionId);
        Assert.DoesNotContain(f.Run.Operations, o => o.State == EngineeringOperation.PendingState);
    }

    /// <summary>Makes the worktree, and stops the run while doing it.</summary>
    private sealed class StoppedMeanwhile : IWorkspaces
    {
        public Func<Task> During = () => Task.CompletedTask;

        public async Task<string> ProvisionAsync(string repo, string runId, string attemptId, string commit)
        {
            var folder = await new GitWorkspaces().ProvisionAsync(repo, runId, attemptId, commit);
            await During();
            return folder;
        }
    }

    [Fact]
    public async Task A_run_stopped_while_a_workers_folder_was_being_made_starts_no_session_in_it()
    {
        var workspaces = new StoppedMeanwhile();
        await using var f = new Fixture(workspaces);
        workspaces.During = async () => Assert.True((await f.Coordinator.SendAsync(new Cancel())).Ok);

        Assert.True((await f.PlanAsync(("a", "a.txt"))).Ok);
        await f.UntilAsync(() => f.Run.Phase == RunPhase.Cancelled && f.Dispatch.Idle, "the stop to settle");

        Assert.Empty(f.Sessions.Started);
        Assert.Null(f.Run.Workers.Single().SessionId);
        Assert.Equal(AttemptStatus.Revoked, f.Run.Attempts.Single().Status);
    }

    // ---------------------------------------------------------------- the boundary round a run

    [Fact]
    public void Nobody_drives_a_runs_worker_by_another_way_and_nobody_in_a_run_starts_sessions()
    {
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", Phase = RunPhase.Active,
            Workers = [new EngineeringWorker { Id = "w1", RoleId = "writer", SessionId = "s1" }, new EngineeringWorker { Id = "w2", RoleId = "writer" }],
            Tasks = [new EngineeringTask { Id = "t1", Status = WorkStatus.Running }],
        };
        (string, string)[] sessions = [("lead", "Lead"), ("s1", "Writer: Change a"), ("other", "Someone else"), ("helper", "Helper")];
        string? Refusal(string caller, string tool, string? target) => EngineeringPolicy.Refusal(caller, tool, target, [run], sessions);

        // The lead, by id or by name, and anyone else too.
        foreach (var tool in new[] { "send_prompt", "interrupt_session", "stop_session", "close_session" })
        {
            Assert.Contains("LlamaTree gives it its work", Refusal("lead", tool, "s1"));
            Assert.Contains("LlamaTree gives it its work", Refusal("lead", tool, "writer: change a"));
            Assert.Contains("LlamaTree gives it its work", Refusal("other", tool, "s1"));
            Assert.Null(Refusal("lead", tool, "helper"));   // a session that isn't in the run is as it always was
        }
        Assert.Contains("the person's to decide", Refusal("lead", "answer_prompt", "s1"));
        // Messages, and reading what a worker is doing, stay open.
        foreach (var tool in new[] { "send_message", "read_messages", "get_session", "wait_for_session", "list_sessions" })
            Assert.Null(Refusal("lead", tool, "s1"));

        Assert.Contains("put work that needs doing in the plan", Refusal("lead", "start_session", null));
        Assert.Contains("doesn't start sessions of its own", Refusal("s1", "start_session", null));
        Assert.Null(Refusal("other", "start_session", null));

        // A run that was stopped has no hold on anyone.
        run.Phase = RunPhase.Cancelled;
        Assert.Null(Refusal("lead", "send_prompt", "s1"));
        Assert.Null(Refusal("lead", "start_session", null));
    }

    [Fact]
    public async Task A_run_is_started_only_with_the_preview_on_by_a_session_in_no_other_team_and_is_held_after_a_restart()
    {
        using var repo = new TempRepo();
        using var data = new TempFolder();
        repo.Commit(("a.txt", "4\n"));
        var teams = new TeamStore(null);
        teams.Add(new Team { Lead = "workflow-lead", Members = [new TeamMember { Role = "lead", Lead = true, Session = "workflow-lead" }] });
        var start = new EngineeringStart("Raise a.", [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true }], []);
        var attached = new List<string>();
        var runs = new EngineeringRuns(data.Path, teams, c => attached.Add(c.Run.RunId));

        // Off unless the profile says otherwise.
        Assert.Contains("preview that's off", (await Assert.ThrowsAsync<ArgumentException>(() => runs.StartAsync("lead", repo.Root, start))).Message);
        File.WriteAllText(data.File(EngineeringFeature.FileName), """{ "preview": true }""");

        Assert.Contains("running a workflow", (await Assert.ThrowsAsync<ArgumentException>(() => runs.StartAsync("workflow-lead", repo.Root, start))).Message);
        Assert.Contains("isn't in a Git repository", (await Assert.ThrowsAsync<ArgumentException>(() => runs.StartAsync("lead", data.Path, start))).Message);
        Assert.Contains("someone who writes", (await Assert.ThrowsAsync<ArgumentException>(() => runs.StartAsync("lead", repo.Root, start with { Roles = [] }))).Message);
        Assert.Contains("an AI agent LlamaTree can start", (await Assert.ThrowsAsync<ArgumentException>(() =>
            runs.StartAsync("lead", repo.Root, start with { Roles = [new EngineeringRole { Id = "writer", Command = "powershell", Writes = true }] }))).Message);
        Assert.Empty(runs.All);

        var run = await runs.StartAsync("lead", repo.Root, start);
        Assert.Equal((repo.Git("rev-parse", "HEAD").Trim(), RunPhase.Planning, "lead"), (run.BaseCommit, run.Phase, run.LeadSessionId));
        Assert.Equal([run.RunId], attached);
        Assert.Equal(run.RunId, runs.RunOf("lead")?.RunId);
        // One team at a time, either way round.
        Assert.Contains("leading an engineering run already", (await Assert.ThrowsAsync<ArgumentException>(() => runs.StartAsync("lead", repo.Root, start))).Message);
        Assert.Contains("leading an engineering run", runs.WhyNotWorkflow("lead"));
        Assert.Null(runs.WhyNotWorkflow("someone-else"));
        Assert.Contains("put work that needs doing in the plan", runs.Refusal("lead", "start_session", null));

        // LlamaTree closes with a task given out, and opens again: the run is there, and its worker's start is held.
        var plan = new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Change a", AllowedRoleIds = ["writer"], Acceptance = ["a is raised"] }] };
        Assert.True((await runs.Of(run.RunId)!.SendAsync(new SubmitPlan("p1", 0, plan))).Ok);
        var reopened = new EngineeringRuns(data.Path, teams);
        Assert.Empty(reopened.All);                        // nobody is in a run until they've been read
        Assert.Empty(await reopened.OpenAsync());
        var again = Assert.Single(reopened.All);
        Assert.Equal((run.RunId, WorkStatus.Interrupted), (again.RunId, again.Tasks[0].Status));
        Assert.DoesNotContain(again.Operations, o => o.State == EngineeringOperation.PendingState);
        Assert.Contains("leading an engineering run", reopened.WhyNotWorkflow("lead"));
    }

    [Fact]
    public async Task A_changed_plan_stops_whoever_was_at_work_on_what_it_dropped_and_keeps_their_folder()
    {
        await using var f = new Fixture();
        Assert.True((await f.PlanAsync(("a", "a.txt"), ("b", "b.txt"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "both writers' sessions");
        var (atA, atB) = (f.Attempt(f.Task("a")), f.Attempt(f.Task("b")));
        var session = f.Run.Worker(atB.WorkerId)!.SessionId!;
        File.WriteAllText(Path.Combine(atB.Worktree!, "b.txt"), "9\n");

        // The plan again, with a exactly as it was and b left out.
        var changed = await f.Coordinator.SendAsync(new SubmitPlan("p2", 1, new PlanProposal
        {
            Tasks = [new PlannedTask { Key = "a", Title = "Change a", AllowedRoleIds = ["writer"], WriteScopes = ["a.txt"], Acceptance = ["a is raised"] }],
        }));
        Assert.True(changed.Ok, changed.Message);

        await f.UntilAsync(() => f.Sessions.Stopped.Contains(session), "b's session to be stopped");
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");
        Assert.Equal("9", File.ReadAllText(Path.Combine(atB.Worktree!, "b.txt")).Trim());   // what it did is still there
        // a goes on as it was: the same go, the same session, nothing started again.
        Assert.Equal((atA.AttemptId, AttemptStatus.Running), (f.Attempt(f.Task("a")).AttemptId, f.Attempt(f.Task("a")).Status));
        Assert.Equal(2, f.Sessions.Started.Count);
        Assert.DoesNotContain(f.Run.Worker(atA.WorkerId)!.SessionId!, f.Sessions.Stopped);

        // And the run ends on a alone.
        File.WriteAllText(Path.Combine(atA.Worktree!, "a.txt"), "5\n");
        await f.HandInAsync(f.Task("a"));
        await f.UntilAsync(() => f.Sessions.Started.Count == 3 && f.Kind(TaskKind.Verification).Status == WorkStatus.Accepted, "the checks to pass and the reviewer to start");
        await f.HandInAsync(f.Kind(TaskKind.Review), "clean");
        await f.UntilAsync(() => EngineeringScheduler.Status(f.Run) == RunStatus.Verified, "the run to be verified");
        Assert.Equal(("5", "4"), (f.Repo.Git("show", f.Run.CandidateTask()!.OutputCommit + ":a.txt").Trim(), f.Repo.Git("show", f.Run.CandidateTask()!.OutputCommit + ":b.txt").Trim()));
    }

    [Fact]
    public async Task What_a_finished_run_left_is_removed_only_when_picked_and_work_never_handed_in_is_kept_first()
    {
        await using var f = new Fixture();
        var changes = new TeamSnapshots();
        Assert.True((await f.PlanAsync(("a", "a.txt"), ("b", "b.txt"))).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "both writers' sessions");
        var (a, b) = (f.Attempt(f.Task("a")).AttemptId, f.Attempt(f.Task("b")).AttemptId);
        var (folderA, folderB) = (f.Run.Attempt(a)!.Worktree!, f.Run.Attempt(b)!.Worktree!);
        File.WriteAllText(Path.Combine(folderA, "a.txt"), "5\n");
        await f.HandInAsync(f.Task("a"));
        await f.UntilAsync(() => f.Task("a").Status == WorkStatus.Accepted, "a to be recorded");
        File.WriteAllText(Path.Combine(folderB, "b.txt"), "5\n");   // written, never handed in

        // While the run is under way nothing is offered for removal.
        Assert.Empty(await EngineeringCleanup.PreviewAsync(f.Run, changes));
        Assert.Empty(await EngineeringCleanup.RemoveAsync(f.Run, [a, b], true, changes));
        Assert.True((await f.Coordinator.SendAsync(new Cancel())).Ok);
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");

        var left = await EngineeringCleanup.PreviewAsync(f.Run, changes);
        Assert.Equal(2, left.Count);
        Assert.All(left, l => Assert.True(l.Removable, l.Note));
        Assert.Null(left.Single(l => l.AttemptId == a).Note);
        Assert.Contains("never handed in", left.Single(l => l.AttemptId == b).Note);

        // Only what's picked goes: a's folder and its branch. Its result is still in the repository.
        var first = Assert.Single(await EngineeringCleanup.RemoveAsync(f.Run, [a], false, changes));
        Assert.True(first.Ok, first.Message);
        Assert.False(Directory.Exists(folderA));
        Assert.True(Directory.Exists(folderB));
        Assert.DoesNotContain(EngineeringCleanup.BranchOf(f.Run.RunId, a), f.Repo.Git("branch", "--list"));
        Assert.Contains(EngineeringCleanup.BranchOf(f.Run.RunId, b), f.Repo.Git("branch", "--list"));
        Assert.Equal("5", f.Repo.Git("show", f.Run.Attempt(a)!.OutputCommit + ":a.txt").Trim());

        // A folder someone has since put on a branch of their own isn't the run's to remove.
        f.Repo.Git("-C", folderB, "checkout", "-q", "-b", "mine");
        var theirs = Assert.Single(await EngineeringCleanup.PreviewAsync(f.Run, changes));
        Assert.False(theirs.Removable);
        Assert.Contains("another branch", theirs.Note);
        Assert.False(Assert.Single(await EngineeringCleanup.RemoveAsync(f.Run, [b], true, changes)).Ok);
        Assert.True(Directory.Exists(folderB));
        f.Repo.Git("-C", folderB, "checkout", "-q", EngineeringCleanup.BranchOf(f.Run.RunId, b));
        f.Repo.Git("branch", "-q", "-D", "mine");

        // Files Git ignores are kept nowhere, so a folder with any goes only when that has been seen.
        File.AppendAllText(Path.Combine(f.Repo.Root, ".git", "info", "exclude"), "\n*.log\n");
        File.WriteAllText(Path.Combine(folderB, "build.log"), "x");
        var held = Assert.Single(await EngineeringCleanup.RemoveAsync(f.Run, [b], false, changes));
        Assert.False(held.Ok);
        Assert.Contains("Git ignores", held.Message);
        Assert.True(Directory.Exists(folderB));

        // Seen and agreed: it goes, and what was written in it and never handed in is kept as a commit first.
        var second = Assert.Single(await EngineeringCleanup.RemoveAsync(f.Run, [b], true, changes));
        Assert.True(second.Ok, second.Message);
        Assert.False(Directory.Exists(folderB));
        var kept = await CandidateBuilder.RetainedAsync(f.Repo.Root, f.Run.RunId, EngineeringCleanup.LeftName(b));
        Assert.NotNull(kept);
        Assert.Equal("5", f.Repo.Git("show", kept + ":b.txt").Trim());
        Assert.Empty(await EngineeringCleanup.PreviewAsync(f.Run, changes));
        // The person's own folder and branch are as they were.
        Assert.Equal(("4", "4", "main"), (File.ReadAllText(Path.Combine(f.Repo.Root, "a.txt")).Trim(), File.ReadAllText(Path.Combine(f.Repo.Root, "b.txt")).Trim(), f.Repo.Git("branch", "--show-current").Trim()));
    }

    private static Task<EngineeringResult> ChainAsync(Fixture f) => f.Coordinator.SendAsync(new SubmitPlan("p1", 0, new PlanProposal
    {
        Tasks =
        [
            new PlannedTask { Key = "a", Title = "Change a", AllowedRoleIds = ["writer"], WriteScopes = ["a.txt"], Acceptance = ["a is raised"] },
            new PlannedTask { Key = "b", Title = "Change b", AllowedRoleIds = ["writer"], WriteScopes = ["b.txt"], Acceptance = ["b is raised"], DependsOn = ["a"] },
        ],
    }));

    [Fact]
    public async Task A_writer_keeps_its_session_and_takes_its_next_task_in_the_same_folder()
    {
        await using var f = new Fixture();
        Assert.True((await ChainAsync(f)).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        var first = f.Attempt(f.Task("a"));
        var (session, folder) = (f.Sessions.Started.Single().Id, first.Worktree!);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "5\n");
        await f.HandInAsync(f.Task("a"));

        // b follows a: given to the same session, where it is, with nothing started and nothing stopped.
        await f.UntilAsync(() => f.Sessions.Prompted.Count == 1, "the next task to be given to the session there is");
        var second = f.Attempt(f.Task("b"));
        var (to, brief) = f.Sessions.Prompted.Single();
        Assert.Equal((session, folder, session), (to, second.Worktree, second.SessionId));
        Assert.Single(f.Sessions.Started);
        Assert.Empty(f.Sessions.Stopped);
        Assert.Contains("Your next task", brief);
        Assert.Contains($"attemptId {second.AttemptId}", brief);
        // Its folder is at the commit b starts from, which has a's work, on a branch of b's own, with nothing else in it.
        var at = new TempRepoAt(folder);
        Assert.Equal(second.StartCommit, at.Head());
        Assert.Equal("5", File.ReadAllText(Path.Combine(folder, "a.txt")).Trim());
        Assert.Equal(EngineeringCleanup.BranchOf("run1", second.AttemptId), f.Repo.Git("-C", folder, "branch", "--show-current").Trim());
        Assert.Equal("", f.Repo.Git("-C", folder, "status", "--porcelain").Trim());
        // The tools know the session by its new task, and not by the one it handed in.
        Assert.Equal(second.AttemptId, f.Run.ActiveIn(session)?.AttemptId);

        File.WriteAllText(Path.Combine(folder, "b.txt"), "5\n");
        await f.HandInAsync(f.Task("b"));
        await f.UntilAsync(() => f.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && f.Sessions.Started.Count == 2, "the checks to pass and the reviewer to start");
        await f.HandInAsync(f.Kind(TaskKind.Review), "clean");
        await f.UntilAsync(() => EngineeringScheduler.Status(f.Run) == RunStatus.Verified && f.Sessions.Stopped.Contains(session), "the run to be verified and the kept session stopped");
        await f.UntilAsync(() => f.Dispatch.Idle, "the run to come to rest");

        // Cleared up after: the folder is the last task's to remove, and of the first only the branch is left.
        var changes = new TeamSnapshots();
        var left = await EngineeringCleanup.PreviewAsync(f.Run, changes);
        Assert.Contains(left, l => l.AttemptId == first.AttemptId && l.Note.Contains("went on to a later task"));
        var done = await EngineeringCleanup.RemoveAsync(f.Run, [.. left.Select(l => l.AttemptId)], withIgnored: true, changes);
        Assert.All(done, d => Assert.True(d.Ok, d.Message));
        Assert.False(Directory.Exists(folder));
        Assert.Empty(await EngineeringCleanup.PreviewAsync(f.Run, changes));
    }

    [Fact]
    public async Task What_a_kept_session_wrote_after_handing_in_is_kept_as_a_commit_and_not_carried_into_its_next_task()
    {
        await using var f = new Fixture();
        Assert.True((await ChainAsync(f)).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        var first = f.Attempt(f.Task("a"));
        File.WriteAllText(Path.Combine(first.Worktree!, "a.txt"), "5\n");
        // Hand-in and the next task are held apart here, so that something can be written between them.
        Assert.True((await f.Coordinator.SendAsync(new Pause())).Ok);
        await f.HandInAsync(f.Task("a"));
        await f.UntilAsync(() => f.Task("a").Status == WorkStatus.Accepted, "a to be recorded");
        File.WriteAllText(Path.Combine(first.Worktree!, "late.txt"), "written after handing in\n");
        Assert.True((await f.Coordinator.SendAsync(new Resume())).Ok);

        await f.UntilAsync(() => f.Sessions.Prompted.Count == 1, "the next task to be given");
        Assert.False(File.Exists(Path.Combine(first.Worktree!, "late.txt")));
        var kept = await CandidateBuilder.RetainedAsync(f.Repo.Root, "run1", EngineeringCleanup.LeftName(first.AttemptId));
        Assert.NotNull(kept);
        Assert.Equal("written after handing in", f.Repo.Git("show", kept + ":late.txt").Trim());
        Assert.True((await f.Coordinator.SendAsync(new Cancel())).Ok);
    }

    [Fact]
    public async Task Where_workers_choose_a_free_one_is_told_of_a_ready_task_and_takes_it_in_its_own_session()
    {
        await using var f = new Fixture(choose: true);
        Assert.True((await ChainAsync(f)).Ok);
        // Nobody has a session yet, so the first task is given out as ever.
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        var first = f.Attempt(f.Task("a"));
        var session = f.Sessions.Started.Single().Id;
        File.WriteAllText(Path.Combine(first.Worktree!, "a.txt"), "5\n");
        await f.HandInAsync(f.Task("a"));

        // b is ready and isn't given out: the free worker is told, once, and asked to take it.
        await f.UntilAsync(() => f.Sessions.Prompted.Count == 1, "the free worker to be told");
        var b = f.Task("b");
        Assert.Equal(WorkStatus.Ready, b.Status);
        Assert.Contains("engineering_claim", f.Sessions.Prompted.Single().Text);
        Assert.Contains(b.Id, f.Sessions.Prompted.Single().Text);

        Assert.True((await f.Coordinator.SendAsync(new ClaimTask("c1", first.WorkerId, b.Id, b.TaskVersion))).Ok);
        await f.UntilAsync(() => f.Sessions.Prompted.Count == 2, "the task it took to be given to it");
        Assert.Equal((session, session), (f.Sessions.Prompted.Last().Session, f.Attempt(f.Task("b")).SessionId));
        Assert.Contains("Your next task", f.Sessions.Prompted.Last().Text);
        Assert.Single(f.Sessions.Started);
        Assert.True((await f.Coordinator.SendAsync(new Cancel())).Ok);
    }

    [Fact]
    public async Task Where_workers_choose_a_task_whose_free_worker_is_gone_is_given_out_after_all()
    {
        await using var f = new Fixture(choose: true);
        Assert.True((await ChainAsync(f)).Ok);
        await f.UntilAsync(() => f.Sessions.Started.Count == 1, "the writer's session");
        var first = f.Attempt(f.Task("a"));
        File.WriteAllText(Path.Combine(first.Worktree!, "a.txt"), "5\n");
        // Its session ends the moment it has handed in (closed by the person, say).
        f.Sessions.Stopped.Enqueue(f.Sessions.Started.Single().Id);
        await f.HandInAsync(f.Task("a"));

        await f.UntilAsync(() => f.Sessions.Started.Count == 2, "a new session for b");
        Assert.Empty(f.Sessions.Prompted);
        Assert.NotEqual(first.Worktree, f.Attempt(f.Task("b")).Worktree);
        Assert.True((await f.Coordinator.SendAsync(new Cancel())).Ok);
    }
}
