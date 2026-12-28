using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;

namespace LlamaTree.Tests;

/// <summary>
/// Handing work in, as a worker's agent does it through the run's tool, with real Git and a real run kept on disk: the
/// folder is frozen as a commit the run keeps, the worker is told exactly which, and only that commit and tree become
/// the task's result, once the worker has confirmed them. What is written to the folder at any other moment is never
/// part of a result that was promised before it. Also which paths a task may change, compared exactly as Git names them.
/// </summary>
public class EngineeringSubmissionTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    /// <summary>Snapshots as LlamaTree takes them, each held at a barrier the test opens, or made to fail.</summary>
    private sealed class Gate : ITeamChanges
    {
        private readonly TeamSnapshots real = new();
        /// <summary>Waited for before a folder's snapshot is taken.</summary>
        public Func<string, Task>? Before;
        /// <summary>Whether a folder's snapshot can't be made.</summary>
        public Func<string, bool> Fails = _ => false;
        public readonly ConcurrentQueue<string> Taken = new();

        public async Task<string?> SnapshotAsync(string directory)
        {
            if (Before is { } hold) await hold(directory);
            if (Fails(directory)) return null;
            Taken.Enqueue(directory);
            return await real.SnapshotAsync(directory);
        }

        public Task<string?> HeadAsync(string directory) => real.HeadAsync(directory);
        public Task<string> SummaryAsync(string directory, string from, string to) => real.SummaryAsync(directory, from, to);
    }

    /// <summary>A place where something is held until the test lets it go: never a wait for time to pass.</summary>
    private sealed class Barrier
    {
        private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously), open = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Called by what is held: says it has got here, and goes on once the barrier is opened.</summary>
        public async Task HoldAsync()
        {
            reached.TrySetResult();
            await open.Task;
        }

        /// <summary>Once something is held here.</summary>
        public Task ReachedAsync() => reached.Task.WaitAsync(Patience);
        public void Open() => open.TrySetResult();
    }

    /// <summary>A run of one profile, kept on disk, with its tools called as an agent calls them and only the agents played.</summary>
    private sealed class Bench : IAsyncDisposable
    {
        public readonly TempRepo Repo = new();
        public readonly TempFolder Data = new();
        public readonly EngineeringDispatchTests.Sessions Sessions = new();
        public readonly Gate Changes = new();
        public EngineeringRuns Runs = null!;
        public PanelMcp Mcp = null!;
        public EngineeringDispatch Dispatch = null!;
        public string RunId = "";
        /// <summary>Done to each dispatcher as it is made, before it follows the run.</summary>
        public Action<EngineeringDispatch>? Each;
        private int calls;

        private readonly List<Barrier> barriers = [];

        /// <summary>A barrier of this bench's: opened when the bench is done with, whatever became of the test.</summary>
        public Barrier Barrier()
        {
            var made = new Barrier();
            barriers.Add(made);
            return made;
        }

        /// <param name="each">Done to each dispatcher as it is made.</param>
        /// <param name="reviewer">Whether someone reviews the combined result.</param>
        public static async Task<Bench> StartAsync(EngineeringLimits? limits = null, Func<Bench, Action<EngineeringDispatch>>? each = null, bool reviewer = false)
        {
            var b = new Bench();
            b.Each = each?.Invoke(b);
            b.Repo.Commit(("a.txt", "4\n"), ("b.txt", "4\n"));
            File.WriteAllText(b.Data.File(EngineeringFeature.FileName), """{ "preview": true }""");
            b.Open();
            b.RunId = (await b.Runs.StartAsync("lead", b.Repo.Root, new EngineeringStart("Raise a and b.",
                [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }, .. reviewer ? [new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true }] : Array.Empty<EngineeringRole>()], [], limits))).RunId;
            return b;
        }

        private void Open()
        {
            Runs = new EngineeringRuns(Data.Path, null, c =>
            {
                Sessions.Coordinator = c;
                Dispatch = new EngineeringDispatch(c, Sessions, new GitWorkspaces(), Changes, new CheckRunner(Runs.Store));
                Each?.Invoke(Dispatch);
                Dispatch.Attach();
            });
            Mcp = new PanelMcp(new PanelStore(Data.File("panels.json")), engineering: Runs);
        }

        /// <summary>LlamaTree closes as it is, and starts again: the run is read back as it was last saved.</summary>
        public async Task ReopenAsync()
        {
            await Coordinator.DisposeAsync();
            Open();
            Assert.Empty(await Runs.OpenAsync());
        }

        public EngineeringCoordinator Coordinator => Runs.Of(RunId)!;
        public EngineeringRun Run => Coordinator.Run;
        public EngineeringTask Task(string key) => Run.Tasks.Single(t => t.Key == key);
        public EngineeringAttempt Attempt(string key) => Run.Attempt(Task(key).CurrentAttemptId)!;

        public async Task UntilAsync(Func<bool> so, string what)
        {
            for (var until = DateTime.UtcNow.Add(Patience); !so(); await System.Threading.Tasks.Task.Delay(20))
                if (DateTime.UtcNow > until)
                    throw new TimeoutException($"Waited for: {what}. Tasks: {string.Join(", ", Run.Tasks.Select(t => $"{t.Kind}/{t.Key}={t.Status} {t.Note}"))}");
        }

        /// <summary>A tool call from <paramref name="session"/>: whether it was refused, and what it answered.</summary>
        public async Task<(bool Refused, string Text)> CallAsync(string session, string tool, object args)
        {
            var message = new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref calls), ["method"] = "tools/call",
                ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonSerializer.SerializeToNode(args) },
            };
            var reply = (await Mcp.HandleAsync(session, JsonDocument.Parse(message.ToJsonString()).RootElement, default))!;
            return (reply["result"]!["isError"]!.GetValue<bool>(), reply["result"]!["content"]![0]!["text"]!.GetValue<string>());
        }

        public async Task<JsonNode> OkAsync(string session, string tool, object args)
        {
            var (refused, text) = await CallAsync(session, tool, args);
            Assert.False(refused, text);
            return JsonNode.Parse(text)!;
        }

        /// <summary>The lead's plan: a task for each key, which may change the paths given. Each writer's session is started, in a folder of its own.</summary>
        public async Task PlanAsync(params (string Key, string[] Scopes)[] tasks)
        {
            await OkAsync("lead", "engineering_plan", new
            {
                requestId = "plan-1", expectedPlanRevision = 0,
                tasks = tasks.Select(t => new { key = t.Key, title = "Change " + t.Key, allowedRoleIds = new[] { "writer" }, writeScopes = t.Scopes, acceptance = new[] { t.Key + " is raised" } }).ToArray(),
            });
            await UntilAsync(() => tasks.All(t => Attempt(t.Key) is { SessionId: not null, Worktree: not null }) && Dispatch.Idle, "the writers' sessions");
        }

        /// <summary>What a worker sends to hand in: the first call, with nothing waited for unless <paramref name="wait"/> says.</summary>
        public object HandIn(string key, string request = "h1", int wait = 0)
        {
            var a = Attempt(key);
            return new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Raised it.", waitSeconds = wait };
        }

        /// <summary>The first call again, waited for until the folder is frozen: the provisional receipt, with what was frozen and the token for it.</summary>
        public async Task<JsonNode> FrozenAsync(string key, string request = "h1")
        {
            var receipt = await OkAsync(Attempt(key).SessionId!, "engineering_submit", HandIn(key, request, wait: 50));
            Assert.Equal((false, "frozen"), (receipt["recorded"]!.GetValue<bool>(), receipt["state"]!.GetValue<string>()));
            return receipt;
        }

        /// <summary>What a worker sends to confirm what was frozen: the same ids, and the token.</summary>
        public object Confirm(string key, string token, string request = "h1") => Confirm(Attempt(key), token, request);

        public static object Confirm(EngineeringAttempt a, string token, string request = "h1")
        {
            return new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, captureToken = token };
        }

        public string Show(string commit, string file) => Repo.Git("show", $"{commit}:{file}").Trim();
        public string TreeOf(string commit) => Repo.Git("rev-parse", commit + "^{tree}").Trim();
        public int Snapshots(string folder) => Changes.Taken.Count(f => f == folder);

        /// <summary>Whether the run keeps a commit for the attempt, and which.</summary>
        public string? Pinned(string attemptId)
        {
            var at = Repo.Git("for-each-ref", "--format=%(objectname)", CandidateBuilder.RefOf(RunId, attemptId)).Trim();
            return at.Length > 0 ? at : null;
        }

        public string[] Files(string commit) => Repo.Git("ls-tree", "-r", "--name-only", commit).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        public async ValueTask DisposeAsync()
        {
            Changes.Before = null;
            foreach (var barrier in barriers) barrier.Open();
            await UntilAsync(() => Dispatch.Idle, "the run to come to rest");
            await Coordinator.DisposeAsync();
            foreach (var worktree in Directory.EnumerateDirectories(Path.GetDirectoryName(Repo.Root)!, Path.GetFileName(Repo.Root) + "-eng-*"))
                try { FileSystemFixtures.DeleteTree(worktree); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Repo.Dispose();
            Data.Dispose();
        }
    }

    // ---------------------------------------------------------------- one call is not a result

    [Fact]
    public async Task One_call_to_hand_in_records_no_result_and_what_is_written_while_that_call_is_reading_the_folder_is_never_taken_unseen()
    {
        var kept = new Barrier[1];
        await using var b = await Bench.StartAsync(each: bench =>
        {
            kept[0] = bench.Barrier();
            return d => d.BeforeFrozenKept = (_, _) => kept[0].HoldAsync();
        });
        await b.PlanAsync(("a", ["a.txt", "late.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");

        // The folder is read inside the worker's own call, before it answers. The call is held at the moment before the
        // folder is read, and something more is written meanwhile: the worker has been told nothing yet.
        var held = b.Barrier();
        b.Changes.Before = folder => folder == a.Worktree ? held.HoldAsync() : Task.CompletedTask;
        var calling = b.OkAsync(a.SessionId!, "engineering_submit", b.HandIn("a"));
        await held.ReachedAsync();
        Assert.False(calling.IsCompleted);   // no answer before the folder was read
        Assert.NotEqual(AttemptStatus.Submitted, b.Attempt("a").Status);   // and nothing is handed in before it either
        Assert.StartsWith("not_submitted:", (await b.CallAsync(a.SessionId!, "engineering_submit", b.Confirm("a", "0123456789abcdef0123456789abcdef"))).Text);
        File.WriteAllText(Path.Combine(a.Worktree!, "late.txt"), "written while the call was reading the folder\n");
        held.Open();
        // The call answers once the folder was read and the hand-in noted; what was read is still being checked and kept (held there).
        var first = await calling;
        await kept[0].ReachedAsync();
        Assert.Equal(1, b.Snapshots(a.Worktree!));

        // What the worker holds so far promises nothing: no commit is named, and it says that nothing is recorded.
        Assert.Equal((false, "capturePending"), (first["recorded"]!.GetValue<bool>(), first["state"]!.GetValue<string>()));
        Assert.Null(first["frozenCommit"]);
        Assert.Null(first["captureToken"]);
        Assert.Contains("PROVISIONAL", first["next"]!.GetValue<string>());
        // Nor can it be confirmed yet, whatever is sent as a token.
        Assert.StartsWith("capture_pending:", (await b.CallAsync(a.SessionId!, "engineering_submit", b.Confirm("a", "0123456789abcdef0123456789abcdef"))).Text);
        // Meanwhile the folder and its worker are this hand-in's: nothing else is given to either.
        Assert.Equal((AttemptStatus.Submitted, a.AttemptId, 1), (b.Attempt("a").Status, b.Run.ActiveOf(a.WorkerId)?.AttemptId, EngineeringScheduler.Active(b.Run)));
        var board = await b.OkAsync("lead", "engineering_status", new { });
        Assert.Contains("capture pending", board["tasks"]![0]!["handIn"]!.GetValue<string>());
        Assert.Equal("capturePending", (await b.OkAsync(a.SessionId!, "engineering_status", new { }))["task"]!["handIn"]!["state"]!.GetValue<string>());

        kept[0].Open();
        await b.UntilAsync(() => b.Dispatch.Idle, "the capture to be done");

        // Nothing is the task's result on the strength of that one call: nobody has seen, let alone confirmed, what was frozen.
        var now = b.Attempt("a");
        Assert.True(now.Status == AttemptStatus.Submitted && now.OutputCommit == null && b.Task("a").OutputCommit == null,
            $"One call to engineering_submit recorded {now.OutputCommit} as the task's result ({now.Status}), holding {string.Join(", ", now.OutputCommit == null ? [] : b.Files(now.OutputCommit))}.");
        Assert.Equal(WorkStatus.Pending, b.Run.Tasks.Single(t => t.Kind == TaskKind.Integration).Status);   // and nothing is built on it

        // The receipt it is then given names exactly what was frozen. The late file was written while the first call was
        // still under way, before it answered, so it may be in what that call read, and here it is: the worker is told
        // so by name, not left to find out. (What is written after the call answered is never in it: see below.)
        var receipt = await b.FrozenAsync("a");
        Assert.Equal(1, b.Snapshots(a.Worktree!));   // read once, inside the first call, and never since
        var frozen = receipt["frozenCommit"]!.GetValue<string>();
        Assert.Equal((b.Pinned(a.AttemptId), b.TreeOf(frozen)), (frozen, receipt["frozenTree"]!.GetValue<string>()));
        Assert.Equal(["a.txt", "late.txt"], receipt["changed"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.Contains("PROVISIONAL", receipt["next"]!.GetValue<string>());
        Assert.Equal(AttemptStatus.Submitted, b.Attempt("a").Status);
        // A token for the folder as the worker may have thought it was (a.txt alone) confirms nothing.
        var imagined = EngineeringScheduler.CaptureToken(new EngineeringAttempt { AttemptId = a.AttemptId, HandoffId = a.HandoffId, FrozenCommit = frozen, FrozenTree = b.TreeOf(b.Run.BaseCommit) })!;
        Assert.StartsWith("wrong_token:", (await b.CallAsync(a.SessionId!, "engineering_submit", b.Confirm("a", imagined))).Text);
        Assert.Null(b.Attempt("a").OutputCommit);

        // Confirmed with the token for what the receipt named, that and nothing else is the result.
        var done = await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>()));
        Assert.Equal((true, frozen, receipt["frozenTree"]!.GetValue<string>()), (done["recorded"]!.GetValue<bool>(), done["outputCommit"]!.GetValue<string>(), done["outputTree"]!.GetValue<string>()));
        Assert.Equal((AttemptStatus.Accepted, frozen), (b.Attempt("a").Status, b.Task("a").OutputCommit));
    }

    [Fact]
    public async Task What_is_written_once_the_folder_is_frozen_is_not_in_the_confirmed_result_and_is_kept_for_the_person()
    {
        var kept = new Barrier[1];
        await using var b = await Bench.StartAsync(each: bench =>
        {
            kept[0] = bench.Barrier();
            return d => d.BeforeFrozenKept = (_, _) => kept[0].HoldAsync();
        });
        await b.PlanAsync(("a", ["a.txt", "late.txt"]));   // the late file is one the task may change: only when it was written keeps it out
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");

        // Handed in: the folder is read and the commit kept, and the capture is held there, still pending for the run.
        var first = await b.OkAsync(a.SessionId!, "engineering_submit", b.HandIn("a"));
        await kept[0].ReachedAsync();
        Assert.Equal("capturePending", first["state"]!.GetValue<string>());
        Assert.True(AttemptStatus.CapturePending(b.Attempt("a")));
        var pinned = b.Pinned(a.AttemptId)!;
        File.WriteAllText(Path.Combine(a.Worktree!, "late.txt"), "written while the capture was pending\n");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "9\n");
        kept[0].Open();

        // The receipt is for the folder as it was frozen: a.txt as handed in, and no late file.
        var receipt = await b.FrozenAsync("a");
        Assert.Equal((pinned, b.TreeOf(pinned)), (receipt["frozenCommit"]!.GetValue<string>(), receipt["frozenTree"]!.GetValue<string>()));
        Assert.Equal(["a.txt"], receipt["changed"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.Equal(1, receipt["changedCount"]!.GetValue<int>());
        Assert.Equal(1, b.Snapshots(a.Worktree!));
        Assert.Contains("frozen as commit " + pinned, (await b.OkAsync("lead", "engineering_status", new { }))["tasks"]![0]!["handIn"]!.GetValue<string>());

        // Confirmed, the result is that commit and tree: the answer names both, and says what the folder holds beyond them.
        var done = await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>()));
        Assert.Equal((true, "recorded", pinned, b.TreeOf(pinned)), (done["recorded"]!.GetValue<bool>(), done["state"]!.GetValue<string>(), done["outputCommit"]!.GetValue<string>(), done["outputTree"]!.GetValue<string>()));
        Assert.Equal(["a.txt", "late.txt"], done["writtenSinceFrozen"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.Contains("not part of your result", done["next"]!.GetValue<string>());
        var recorded = b.Attempt("a");
        Assert.Equal((AttemptStatus.Accepted, pinned, b.TreeOf(pinned), pinned), (recorded.Status, recorded.OutputCommit, recorded.OutputTree, b.Task("a").OutputCommit));
        Assert.Equal(["a.txt", "b.txt"], b.Files(pinned));
        Assert.Equal("5", b.Show(pinned, "a.txt"));
        Assert.Empty(b.Sessions.Stopped);   // a writer's session is kept for a next task, as before

        // What was written late is lost to nobody: it is in the folder still, and kept as a commit before the folder goes.
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.True((await b.Coordinator.SendAsync(new Cancel())).Ok);
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var changes = new TeamSnapshots();
        var left = (await EngineeringCleanup.PreviewAsync(b.Run, changes)).Single(l => l.AttemptId == a.AttemptId);
        Assert.Contains("never handed in", left.Note);
        Assert.True(Assert.Single(await EngineeringCleanup.RemoveAsync(b.Run, [a.AttemptId], true, changes)).Ok);
        var late = (await CandidateBuilder.RetainedAsync(b.Repo.Root, b.RunId, EngineeringCleanup.LeftName(a.AttemptId)))!;
        Assert.Equal(("written while the capture was pending", "9"), (b.Show(late, "late.txt"), b.Show(late, "a.txt")));
        Assert.Equal(pinned, b.Pinned(a.AttemptId));   // and what was recorded is as it was
    }

    [Fact]
    public async Task A_hand_in_with_nothing_written_since_is_frozen_within_the_first_call_and_recorded_by_the_second()
    {
        await using var b = await Bench.StartAsync(new EngineeringLimits { KeepSessions = false });
        await b.PlanAsync(("a", ["a.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");

        // The first call waits for the folder to be frozen, and its answer is the receipt.
        var receipt = await b.OkAsync(a.SessionId!, "engineering_submit", b.HandIn("a", wait: 50));
        Assert.Equal((false, "frozen", b.Pinned(a.AttemptId)), (receipt["recorded"]!.GetValue<bool>(), receipt["state"]!.GetValue<string>(), receipt["frozenCommit"]!.GetValue<string>()));
        Assert.Equal(a.StartCommit, b.Repo.Git("rev-parse", receipt["frozenCommit"]!.GetValue<string>() + "^").Trim());   // it builds on where the task started
        var status = await b.OkAsync(a.SessionId!, "engineering_status", new { });
        Assert.Equal(receipt["captureToken"]!.GetValue<string>(), status["task"]!["handIn"]!["captureToken"]!.GetValue<string>());
        Assert.Contains("Not recorded yet", status["next"]!.GetValue<string>());
        // The token is its worker's alone: the lead sees that the hand-in is frozen and as which commit, and no more.
        var board = (await b.OkAsync("lead", "engineering_status", new { })).ToJsonString();
        Assert.Contains("frozen as commit " + receipt["frozenCommit"]!.GetValue<string>(), board);
        Assert.DoesNotContain(receipt["captureToken"]!.GetValue<string>(), board);
        Assert.Contains($"{b.Run.Limits.LaunchMinutes} minutes", receipt["next"]!.GetValue<string>());
        // Its session isn't kept for a next task here, and still it isn't stopped yet: it has to confirm first.
        Assert.Empty(b.Sessions.Stopped);

        var done = await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>()));
        Assert.Equal((true, receipt["frozenCommit"]!.GetValue<string>(), receipt["frozenTree"]!.GetValue<string>()), (done["recorded"]!.GetValue<bool>(), done["outputCommit"]!.GetValue<string>(), done["outputTree"]!.GetValue<string>()));
        Assert.Empty(done["writtenSinceFrozen"]!.AsArray());
        Assert.DoesNotContain("has changed since", done["next"]!.GetValue<string>());
        Assert.Equal("5", b.Show(b.Attempt("a").OutputCommit!, "a.txt"));
        await b.UntilAsync(() => b.Sessions.Stopped.Contains(a.SessionId!), "its session to be stopped, now that its result is recorded");

        // Either call sent again is answered as before, and changes nothing; the lead sees a task that is done.
        var version = b.Run.Attempt(a.AttemptId)!.OutputCommit;
        Assert.Equal(done["outputCommit"]!.GetValue<string>(), (await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>())))["outputCommit"]!.GetValue<string>());
        Assert.Equal((true, version), ((await b.OkAsync(a.SessionId!, "engineering_submit", b.HandIn("a", wait: 50)))["recorded"]!.GetValue<bool>(), b.Attempt("a").OutputCommit));
        Assert.StartsWith("already_submitted:", (await b.CallAsync(a.SessionId!, "engineering_submit", b.HandIn("a", "another"))).Text);
        Assert.Equal("accepted", (await b.OkAsync("lead", "engineering_status", new { }))["tasks"]![0]!["status"]!.GetValue<string>());
    }

    // ---------------------------------------------------------------- sent twice

    [Fact]
    public async Task A_hand_in_sent_again_is_offered_what_was_frozen_the_first_time_and_the_folder_is_never_read_again()
    {
        var kept = new Barrier[1];
        await using var b = await Bench.StartAsync(each: bench =>
        {
            kept[0] = bench.Barrier();
            return d => d.BeforeFrozenKept = (_, _) => kept[0].HoldAsync();
        });
        await b.PlanAsync(("a", ["a.txt", "late.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");

        // Sent twice while what was read of the folder is still to be frozen (the answer was lost, say): one hand-in, read once.
        var held = kept[0];
        var one = await b.OkAsync(a.SessionId!, "engineering_submit", b.HandIn("a"));
        await held.ReachedAsync();
        var same = await b.OkAsync(a.SessionId!, "engineering_submit", b.HandIn("a"));
        var other = await b.OkAsync(a.SessionId!, "engineering_submit", b.HandIn("a", "h2"));
        Assert.Equal(one.ToJsonString(), same.ToJsonString());
        Assert.Equal("capturePending", other["state"]!.GetValue<string>());
        Assert.Single(b.Run.Operations, o => o.Kind == EngineeringOperation.Capture);
        held.Open();
        var receipt = await b.FrozenAsync("a");
        var frozen = receipt["frozenCommit"]!.GetValue<string>();
        Assert.Equal(["a.txt"], receipt["changed"]!.AsArray().Select(f => f!.GetValue<string>()));

        // Then the folder changes, and the hand-in is sent again, under the old id and under a new one, with other words.
        File.WriteAllText(Path.Combine(a.Worktree!, "late.txt"), "written after the folder was frozen\n");
        var again = await b.FrozenAsync("a");
        var anew = await b.OkAsync(a.SessionId!, "engineering_submit", new { requestId = "h3", taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Raised it, and wrote a note.", waitSeconds = 50 });
        foreach (var offered in new[] { again, anew })
        {
            // The commit frozen the first time, and the token for it: never the folder as it has become.
            Assert.Equal((false, frozen, receipt["captureToken"]!.GetValue<string>()), (offered["recorded"]!.GetValue<bool>(), offered["frozenCommit"]!.GetValue<string>(), offered["captureToken"]!.GetValue<string>()));
            Assert.Equal(["a.txt"], offered["changed"]!.AsArray().Select(f => f!.GetValue<string>()));
        }
        Assert.Equal((1, frozen, "Raised it."), (b.Snapshots(a.Worktree!), b.Pinned(a.AttemptId), b.Attempt("a").Summary));
        Assert.Single(b.Run.Operations, o => o.Kind == EngineeringOperation.Capture);

        var done = await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", anew["captureToken"]!.GetValue<string>(), "h3"));
        Assert.Equal(frozen, done["outputCommit"]!.GetValue<string>());
        Assert.Equal(["a.txt", "b.txt"], b.Files(b.Attempt("a").OutputCommit!));
        Assert.Equal(["late.txt"], done["writtenSinceFrozen"]!.AsArray().Select(f => f!.GetValue<string>()));
    }

    // ---------------------------------------------------------------- what is frozen is the folder as it was during the first call

    [Fact]
    public async Task What_is_frozen_is_the_folder_as_it_was_read_inside_the_first_call_and_a_change_to_the_same_file_after_its_answer_is_never_taken()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(("a", ["a.txt"]));
        var a = b.Attempt("a");
        var file = Path.Combine(a.Worktree!, "a.txt");
        File.WriteAllText(file, "5\n");

        // A reading of the folder made outside the worker's own call is held until the test lets it go: inside the call, it isn't.
        var (inCall, later) = (new AsyncLocal<bool>(), b.Barrier());
        b.Changes.Before = folder => folder == a.Worktree && !inCall.Value ? later.HoldAsync() : Task.CompletedTask;
        async Task<JsonNode> FirstAsync()
        {
            inCall.Value = true;
            return await b.OkAsync(a.SessionId!, "engineering_submit", b.HandIn("a"));
        }
        var first = await FirstAsync();
        Assert.False(first["recorded"]!.GetValue<bool>());

        // The call has answered. The worker then changes the same file once more: no new name appears anywhere for it.
        File.WriteAllText(file, "6\n");
        later.Open();

        var receipt = await b.FrozenAsync("a");
        var frozen = receipt["frozenCommit"]!.GetValue<string>();
        Assert.True(b.Show(frozen, "a.txt") == "5",
            $"The first call to hand in answered while a.txt held 5; what was frozen for it holds {b.Show(frozen, "a.txt")}, which was written after that answer. The receipt lists only {receipt["changed"]!.ToJsonString()}, so nothing shows it.");
        Assert.Equal(1, b.Snapshots(a.Worktree!));
        Assert.Contains("during your first call", receipt["next"]!.GetValue<string>());
        // Wherever the worker is shown the token, it is shown what the token is for.
        var status = (await b.OkAsync(a.SessionId!, "engineering_status", new { }))["task"]!["handIn"]!;
        Assert.Equal((receipt["captureToken"]!.GetValue<string>(), "[\"a.txt\"]", 1), (status["captureToken"]!.GetValue<string>(), status["changed"]!.ToJsonString(), status["changedCount"]!.GetValue<int>()));

        // Confirmed, the result is what was read in the call, and the worker is told its folder has moved on in that very file.
        var done = await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>()));
        Assert.Equal((true, frozen, "5"), (done["recorded"]!.GetValue<bool>(), done["outputCommit"]!.GetValue<string>(), b.Show(b.Task("a").OutputCommit!, "a.txt")));
        Assert.Equal(["a.txt"], done["writtenSinceFrozen"]!.AsArray().Select(f => f!.GetValue<string>()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_hand_in_noted_with_nothing_read_in_its_call_is_never_frozen_from_the_folder_as_it_is_after_LlamaTree_reopens(bool sessionThere)
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(("a", ["a.txt"]));
        var a = b.Attempt("a");
        var file = Path.Combine(a.Worktree!, "a.txt");
        File.WriteAllText(file, "5\n");

        // As an earlier LlamaTree could leave it when it closed: the hand-in noted, and the folder still to be read.
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        await b.Coordinator.DisposeAsync();
        var kept = b.Runs.Store.Load().Runs.Single();
        Assert.True(new EngineeringScheduler().Apply(kept, new SubmitResult("h1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "Raised it."), DateTime.UtcNow).Ok);
        b.Runs.Store.Save(kept);
        // And the folder changes before LlamaTree is back.
        File.WriteAllText(file, "6\n");
        if (!sessionThere) b.Sessions.Stop("lead", a.SessionId!);
        await b.ReopenAsync();
        await b.UntilAsync(() => b.Dispatch.Idle && !AttemptStatus.CapturePending(b.Attempt("a")), "the hand-in to be settled");

        // Nothing is frozen from the folder as it is now, and nothing of it was read.
        var now = b.Run.Attempt(a.AttemptId)!;
        Assert.True(now.FrozenCommit == null && b.Pinned(a.AttemptId) == null && b.Snapshots(a.Worktree!) == 0,
            $"After reopening, the hand-in was frozen as {now.FrozenCommit ?? b.Pinned(a.AttemptId)}, which holds a.txt = {((now.FrozenCommit ?? b.Pinned(a.AttemptId)) is { } c ? b.Show(c, "a.txt") : "?")}: the folder as it was read after LlamaTree came back, not as it was at the call that handed it in.");
        Assert.Contains("can't be certain", b.Task("a").Note);
        if (!sessionThere)
        {
            // Nobody is there to hand in again: the task is held for the person, with the folder kept.
            Assert.Equal((AttemptStatus.Interrupted, WorkStatus.Interrupted), (now.Status, b.Task("a").Status));
            Assert.Contains(a.Worktree!, b.Task("a").Note);
            return;
        }
        // Its worker is at work again, is told so where it works, and hands in again: under the same id, which is free again.
        Assert.Equal((AttemptStatus.Running, WorkStatus.Running, null), (now.Status, b.Task("a").Status, now.Summary));
        Assert.Contains(b.Sessions.Prompted, p => p.Session == a.SessionId && p.Text.Contains("hand in again", StringComparison.OrdinalIgnoreCase) && p.Text.Contains(a.AttemptId));
        var receipt = await b.FrozenAsync("a", "h1");
        Assert.Equal(("6", 1), (b.Show(receipt["frozenCommit"]!.GetValue<string>(), "a.txt"), b.Snapshots(a.Worktree!)));   // the folder as it is at this call
        var done = await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>()));
        Assert.Equal((true, receipt["frozenCommit"]!.GetValue<string>()), (done["recorded"]!.GetValue<bool>(), b.Task("a").OutputCommit));
    }

    // ---------------------------------------------------------------- LlamaTree closed in between

    [Fact]
    public async Task A_commit_kept_before_LlamaTree_closed_is_what_is_offered_and_recorded_after_it_reopens_whatever_the_folder_holds_by_then()
    {
        var kept = new Barrier[1];
        await using var b = await Bench.StartAsync(each: bench =>
        {
            kept[0] = bench.Barrier();
            return d => d.BeforeFrozenKept = (_, _) => kept[0].HoldAsync();
        });
        await b.PlanAsync(("a", ["a.txt", "late.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");

        // The commit is kept under the run's ref, and LlamaTree closes before the run was told of it.
        await b.OkAsync(a.SessionId!, "engineering_submit", b.HandIn("a"));
        await kept[0].ReachedAsync();
        var pinned = b.Pinned(a.AttemptId)!;
        Assert.Null(b.Attempt("a").FrozenCommit);
        b.Each = null;
        await b.ReopenAsync();
        kept[0].Open();   // what was under way before finds the run closed, and changes nothing
        File.WriteAllText(Path.Combine(a.Worktree!, "late.txt"), "written while LlamaTree was closed\n");

        // Reopened, the hand-in stands, and the same call sent again is given the commit that was kept: the folder isn't read anew.
        var receipt = await b.FrozenAsync("a");
        Assert.Equal((pinned, 1), (receipt["frozenCommit"]!.GetValue<string>(), b.Snapshots(a.Worktree!)));
        Assert.Equal(["a.txt"], receipt["changed"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.Equal((AttemptStatus.Submitted, WorkStatus.Submitted), (b.Attempt("a").Status, b.Task("a").Status));

        // And closed once more, now with the frozen commit noted: the token given before still confirms it, and only it.
        await b.ReopenAsync();
        Assert.True(AttemptStatus.Frozen(b.Attempt("a")));
        Assert.NotNull(b.Attempt("a").Deadline);   // its worker has its time to confirm from the reopening
        Assert.DoesNotContain(b.Run.Operations, o => o.State == EngineeringOperation.PendingState && o.AttemptId == a.AttemptId);
        var done = await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>()));
        Assert.Equal((true, pinned, b.TreeOf(pinned)), (done["recorded"]!.GetValue<bool>(), done["outputCommit"]!.GetValue<string>(), done["outputTree"]!.GetValue<string>()));
        Assert.Equal(["a.txt", "b.txt"], b.Files(b.Attempt("a").OutputCommit!));
        Assert.Equal("5", b.Show(pinned, "a.txt"));
        Assert.Equal(["late.txt"], done["writtenSinceFrozen"]!.AsArray().Select(f => f!.GetValue<string>()));
        // Closed and opened a third time, the result is as it was recorded, and the confirmation sent again is answered the same.
        await b.ReopenAsync();
        Assert.Equal((AttemptStatus.Accepted, pinned), (b.Attempt("a").Status, b.Attempt("a").OutputCommit));
        Assert.Equal(pinned, (await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>())))["outputCommit"]!.GetValue<string>());
    }

    // ---------------------------------------------------------------- an attempt that is over

    [Fact]
    public async Task What_was_frozen_for_an_attempt_that_is_over_is_never_recorded_and_stays_kept_to_look_at()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(("a", ["a.txt", "late.txt"]), ("b", ["b.txt"]));
        var (a, other) = (b.Attempt("a"), b.Attempt("b"));
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");
        File.WriteAllText(Path.Combine(other.Worktree!, "b.txt"), "5\n");
        var receipt = await b.FrozenAsync("a");
        var theirs = await b.FrozenAsync("b");
        var (token, frozen) = (receipt["captureToken"]!.GetValue<string>(), receipt["frozenCommit"]!.GetValue<string>());

        // The plan is given again without a: its attempt is over, though its folder was frozen and its token is right.
        await b.OkAsync("lead", "engineering_plan", new
        {
            requestId = "plan-2", expectedPlanRevision = 1,
            tasks = new[] { new { key = "b", title = "Change b", allowedRoleIds = new[] { "writer" }, writeScopes = new[] { "b.txt" }, acceptance = new[] { "b is raised" } } },
        });
        File.WriteAllText(Path.Combine(a.Worktree!, "late.txt"), "written after the task was taken back\n");
        var refused = await b.CallAsync(a.SessionId!, "engineering_submit", Bench.Confirm(a, token));
        Assert.True(refused.Refused);
        Assert.StartsWith("superseded:", refused.Text);
        Assert.Equal((AttemptStatus.Revoked, null), (b.Run.Attempt(a.AttemptId)!.Status, b.Run.Attempt(a.AttemptId)!.OutputCommit));
        Assert.StartsWith("superseded:", (await b.CallAsync(a.SessionId!, "engineering_submit", new { requestId = "h9", taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Again." })).Text);
        Assert.Equal(frozen, b.Pinned(a.AttemptId));   // kept, and nobody's result

        // The task the plan kept is confirmed as ever: the refusal was about the attempt, not about confirming.
        var done = await b.OkAsync(other.SessionId!, "engineering_submit", b.Confirm("b", theirs["captureToken"]!.GetValue<string>()));
        Assert.Equal((true, theirs["frozenCommit"]!.GetValue<string>()), (done["recorded"]!.GetValue<bool>(), b.Task("b").OutputCommit));

        // The run is stopped: a frozen hand-in nobody confirmed is no result either, and all that was written is kept for the person.
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.True((await b.Coordinator.SendAsync(new Cancel())).Ok);
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        // A run that was stopped has no hold on its sessions, and takes nothing more from them.
        Assert.StartsWith("not_in_run:", (await b.CallAsync(a.SessionId!, "engineering_submit", Bench.Confirm(a, token))).Text);
        Assert.Equal("cancelled", (await b.Coordinator.SendAsync(new ConfirmResult("late", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, token))).Code);
        Assert.DoesNotContain(b.Run.Tasks, t => t.OutputCommit == frozen);
        var changes = new TeamSnapshots();
        Assert.Contains("never handed in", (await EngineeringCleanup.PreviewAsync(b.Run, changes)).Single(l => l.AttemptId == a.AttemptId).Note);
        Assert.True(Assert.Single(await EngineeringCleanup.RemoveAsync(b.Run, [a.AttemptId], true, changes)).Ok);
        var left = (await CandidateBuilder.RetainedAsync(b.Repo.Root, b.RunId, EngineeringCleanup.LeftName(a.AttemptId)))!;
        Assert.Equal(("5", "written after the task was taken back"), (b.Show(left, "a.txt"), b.Show(left, "late.txt")));
    }

    [Fact]
    public async Task A_run_stopped_while_a_folder_is_being_frozen_records_nothing_of_it()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(("a", ["a.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");
        // The folder is read inside the worker's call, which is held at the moment before; the run is stopped meanwhile.
        var held = b.Barrier();
        b.Changes.Before = folder => folder == a.Worktree ? held.HoldAsync() : Task.CompletedTask;
        var calling = b.CallAsync(a.SessionId!, "engineering_submit", b.HandIn("a"));
        await held.ReachedAsync();

        Assert.True((await b.Coordinator.SendAsync(new Cancel())).Ok);
        held.Open();
        var answered = await calling;
        Assert.True(answered.Refused && answered.Text.StartsWith("cancelled:", StringComparison.Ordinal), answered.Text);   // told so, in the same call
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");

        var now = b.Run.Attempt(a.AttemptId)!;
        Assert.Equal((AttemptStatus.Revoked, null, null), (now.Status, now.FrozenCommit, now.OutputCommit));
        // A run that was stopped has no hold on its sessions, and takes nothing more from them, by the tool or beneath it.
        Assert.StartsWith("not_in_run:", (await b.CallAsync(a.SessionId!, "engineering_submit", new { requestId = "h2", taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Again." })).Text);
        Assert.Equal("cancelled", (await b.Coordinator.SendAsync(new SubmitResult("h3", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "Again."))).Code);
        Assert.Equal("5", File.ReadAllText(Path.Combine(a.Worktree!, "a.txt")).Trim());   // the folder is as the worker left it
    }

    [Fact]
    public async Task A_frozen_hand_in_nobody_confirms_in_time_is_held_for_the_person_with_the_commit_kept()
    {
        await using var b = await Bench.StartAsync(new EngineeringLimits { LaunchMinutes = 0 });   // no time at all to confirm in
        await b.PlanAsync(("a", ["a.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");
        var receipt = await b.FrozenAsync("a");

        Assert.True((await b.Coordinator.SendAsync(new Tick())).Ok);
        await b.UntilAsync(() => b.Task("a").Status == WorkStatus.Interrupted && b.Dispatch.Idle, "the task to be held for the person");

        Assert.Contains("didn't confirm", b.Task("a").Note);
        Assert.Contains(receipt["frozenCommit"]!.GetValue<string>()[..12], b.Task("a").Note);
        Assert.Contains(a.SessionId!, b.Sessions.Stopped);
        Assert.StartsWith("superseded:", (await b.CallAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>()))).Text);
        Assert.Equal((null, receipt["frozenCommit"]!.GetValue<string>()), (b.Task("a").OutputCommit, b.Pinned(a.AttemptId)));
    }

    // ---------------------------------------------------------------- a capture that isn't certain

    [Fact]
    public async Task A_folder_that_cant_be_read_or_a_commit_that_cant_be_kept_is_refused_in_words_and_never_taken_for_a_capture()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(("a", ["a.txt"]), ("b", ["b.txt"]));
        var (a, other) = (b.Attempt("a"), b.Attempt("b"));
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");
        File.WriteAllText(Path.Combine(other.Worktree!, "b.txt"), "5\n");

        // a's folder can't be read.
        b.Changes.Fails = folder => folder == a.Worktree;
        var unread = await b.CallAsync(a.SessionId!, "engineering_submit", b.HandIn("a", wait: 50));
        Assert.True(unread.Refused);
        Assert.StartsWith("capture_refused:", unread.Text);
        Assert.Contains("couldn't be read", unread.Text);
        Assert.Contains("nothing is recorded", unread.Text);
        Assert.Equal((AttemptStatus.Failed, null, null, null), (b.Run.Attempt(a.AttemptId)!.Status, b.Run.Attempt(a.AttemptId)!.FrozenCommit, b.Task("a").OutputCommit, b.Pinned(a.AttemptId)));
        // Asked again, it is told the same, and nothing is read in its place.
        Assert.StartsWith("capture_refused:", (await b.CallAsync(a.SessionId!, "engineering_submit", b.HandIn("a", wait: 50))).Text);
        Assert.StartsWith("superseded:", (await b.CallAsync(a.SessionId!, "engineering_submit", b.HandIn("a", "h2"))).Text);

        // b's folder is read, and the commit can't be kept: a ref of the run's stands where this attempt's would go.
        b.Repo.Git("update-ref", CandidateBuilder.RefOf(b.RunId, other.AttemptId) + "/in-the-way", b.Run.BaseCommit);
        var unkept = await b.CallAsync(other.SessionId!, "engineering_submit", b.HandIn("b", wait: 50));
        Assert.StartsWith("capture_refused:", unkept.Text);
        Assert.Contains("couldn't be kept", unkept.Text);
        Assert.Equal((AttemptStatus.Failed, null, null), (b.Run.Attempt(other.AttemptId)!.Status, b.Run.Attempt(other.AttemptId)!.FrozenCommit, b.Task("b").OutputCommit));
        Assert.Equal("5", File.ReadAllText(Path.Combine(other.Worktree!, "b.txt")).Trim());   // the folder is left as it is
        Assert.Equal(WorkStatus.Pending, b.Run.Tasks.Single(t => t.Kind == TaskKind.Integration).Status);
    }

    [Fact]
    public async Task A_frozen_commit_the_run_no_longer_keeps_is_not_confirmed_until_it_is_kept_again()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(("a", ["a.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");
        var receipt = await b.FrozenAsync("a");
        var (token, frozen, name) = (receipt["captureToken"]!.GetValue<string>(), receipt["frozenCommit"]!.GetValue<string>(), CandidateBuilder.RefOf(b.RunId, a.AttemptId));

        // The ref is gone, or points at something else: what would be recorded isn't what the run keeps.
        b.Repo.Git("update-ref", "-d", name);
        Assert.StartsWith("capture_uncertain:", (await b.CallAsync(a.SessionId!, "engineering_submit", b.Confirm("a", token))).Text);
        b.Repo.Git("update-ref", name, b.Run.BaseCommit);
        var moved = await b.CallAsync(a.SessionId!, "engineering_submit", b.Confirm("a", token));
        Assert.StartsWith("capture_uncertain:", moved.Text);
        Assert.Contains("nothing was", moved.Text);
        Assert.Equal((AttemptStatus.Submitted, null), (b.Attempt("a").Status, b.Attempt("a").OutputCommit));

        // Kept again as it was frozen, the same confirmation is taken.
        b.Repo.Git("update-ref", name, frozen);
        var done = await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", token));
        Assert.Equal((true, frozen), (done["recorded"]!.GetValue<bool>(), b.Task("a").OutputCommit));
    }

    // ---------------------------------------------------------------- a review

    [Fact]
    public async Task A_review_is_still_handed_in_with_one_call_and_its_folder_is_still_compared_with_what_it_was_given()
    {
        await using var b = await Bench.StartAsync(reviewer: true);
        await b.PlanAsync(("a", ["a.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");
        var receipt = await b.FrozenAsync("a");
        await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>()));
        EngineeringTask Review() => b.Run.Tasks.Single(t => t.Kind == TaskKind.Review);
        await b.UntilAsync(() => b.Run.Attempt(Review().CurrentAttemptId) is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the reviewer's session");
        var review = b.Run.Attempt(Review().CurrentAttemptId)!;
        object Verdict(string request) => new { requestId = request, taskId = review.TaskId, attemptId = review.AttemptId, handoffId = review.HandoffId, summary = "Read it all.", verdict = "clean" };

        // There is nothing frozen to confirm for a review.
        Assert.StartsWith("no_capture:", (await b.CallAsync(review.SessionId!, "engineering_submit", new { requestId = "r0", taskId = review.TaskId, attemptId = review.AttemptId, handoffId = review.HandoffId, captureToken = "0123456789abcdef0123456789abcdef" })).Text);

        var handed = await b.OkAsync(review.SessionId!, "engineering_submit", Verdict("r1"));
        Assert.Null(handed["recorded"]);
        Assert.Null(handed["captureToken"]);
        await b.UntilAsync(() => Review().Status == WorkStatus.Accepted, "the review to be recorded");
        var counted = b.Run.Attempt(Review().CurrentAttemptId)!;
        Assert.Equal((EngineeringScheduler.Clean, true, null, null), (counted.Verdict, counted.FolderUnchanged, counted.FrozenCommit, counted.OutputCommit));
        Assert.Contains(review.SessionId!, b.Sessions.Stopped);
        Assert.StartsWith("already_submitted:", (await b.CallAsync(review.SessionId!, "engineering_submit", Verdict("r2"))).Text);
    }

    // ---------------------------------------------------------------- what is to be mended is given whole, and a confirmation takes no id of the caller's

    [Fact]
    public async Task What_a_reviewer_found_reaches_whoever_mends_it_whole_to_its_last_word_through_the_brief_read_a_page_at_a_time()
    {
        await using var b = await Bench.StartAsync(reviewer: true);
        await b.PlanAsync(("a", ["a.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");
        await b.OkAsync(a.SessionId!, "engineering_submit", b.Confirm("a", (await b.FrozenAsync("a"))["captureToken"]!.GetValue<string>()));
        EngineeringTask Review() => b.Run.Tasks.Single(t => t.Kind == TaskKind.Review);
        await b.UntilAsync(() => b.Run.Attempt(Review().CurrentAttemptId) is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the reviewer's session");
        var review = b.Run.Attempt(Review().CurrentAttemptId)!;

        // As long a finding as the tool takes, and what matters most is said last.
        const string last = "AND-LAST-OF-ALL: a.txt must end at 6, not 5.";
        var finding = string.Join(' ', Enumerable.Range(0, 2000).Select(i => "point" + i))[..(EngineeringTools.MaxSummary - last.Length - 1)] + " " + last;
        Assert.Equal(EngineeringTools.MaxSummary, finding.Length);
        await b.OkAsync(review.SessionId!, "engineering_submit", new { requestId = "r1", taskId = review.TaskId, attemptId = review.AttemptId, handoffId = review.HandoffId, summary = finding, verdict = "findings" });

        // LlamaTree makes the mending task by itself, and gives it to a writer.
        await b.UntilAsync(() => b.Run.Tasks.SingleOrDefault(t => t.Kind == TaskKind.Fix) is { } f && b.Run.Attempt(f.CurrentAttemptId) is { SessionId: not null, Worktree: not null } && b.Dispatch.Idle, "the mending task's session");
        var fix = b.Run.Tasks.Single(t => t.Kind == TaskKind.Fix);
        var mending = b.Run.Attempt(fix.CurrentAttemptId)!;

        // Read as its worker reads it: page after page of the one brief.
        var (whole, version, pages) = ("", (string?)null, 0);
        for (int? cursor = 0; cursor != null; pages++)
        {
            Assert.True(pages < 20);
            var page = await b.OkAsync(mending.SessionId!, "engineering_brief", version == null ? new { } : new { cursor, briefVersion = version });
            Assert.InRange(page["text"]!.GetValue<string>().Length, 1, EngineeringTools.PageSize);
            version = page["briefVersion"]!.GetValue<string>();
            whole += page["text"]!.GetValue<string>();
            cursor = page["nextCursor"]?.GetValue<int>();
        }
        Assert.True(whole.Contains(last), $"The brief of the mending task, read whole ({whole.Length} characters in {pages} pages), doesn't hold the end of what the reviewer found ({finding.Length} characters): it was cut off at \"…{whole[Math.Max(0, whole.IndexOf("point1 ", StringComparison.Ordinal))..].Split('\n')[0][^40..]}\".");
        Assert.Contains(finding, whole);
        Assert.True(pages > 1, $"{pages} page");
        // The first prompt is short and says where the whole is; the short text given first still names the reviewer's finding.
        Assert.Contains("What Reviewer found is dealt with: point0 point1", whole);
    }

    [Fact]
    public async Task Confirming_a_hand_in_takes_no_request_id_but_its_own_whatever_other_ids_the_worker_uses()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(("a", ["a.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");

        // The worker asks something first, under an id of its own choosing that happens to read like its later hand-in's.
        var asked = await b.OkAsync(a.SessionId!, "engineering_question", new { requestId = "h1/confirm", attemptId = a.AttemptId, text = "Is 5 high enough?" });
        Assert.True((await b.Coordinator.SendAsync(new AnswerQuestion(asked["questionId"]!.GetValue<string>(), "Yes."))).Ok);

        // It hands in as "h1", and confirms under the same id, as the tool says it may.
        var receipt = await b.FrozenAsync("a", "h1");
        var (refused, text) = await b.CallAsync(a.SessionId!, "engineering_submit", b.Confirm("a", receipt["captureToken"]!.GetValue<string>(), "h1"));
        Assert.False(refused, "Confirming the hand-in \"h1\" was refused, because the worker had used the id \"h1/confirm\" for a question of its own: " + text);
        var done = JsonNode.Parse(text)!;
        Assert.Equal((true, receipt["frozenCommit"]!.GetValue<string>()), (done["recorded"]!.GetValue<bool>(), done["outputCommit"]!.GetValue<string>()));
        Assert.Equal(AttemptStatus.Accepted, b.Attempt("a").Status);

        // Each sent again is still answered as it was: the confirmation as recorded, the first call as the hand-in, the question as that question.
        Assert.True((await b.OkAsync(a.SessionId!, "engineering_submit", Bench.Confirm(a, receipt["captureToken"]!.GetValue<string>(), "h1")))["recorded"]!.GetValue<bool>());
        Assert.Equal(asked["questionId"]!.GetValue<string>(), (await b.OkAsync(a.SessionId!, "engineering_question", new { requestId = "h1/confirm", attemptId = a.AttemptId, text = "Is 5 high enough?" }))["questionId"]!.GetValue<string>());
        // And an id is still one request's: the confirmation's id with another token is refused as used.
        Assert.StartsWith("request_reused:", (await b.CallAsync(a.SessionId!, "engineering_submit", Bench.Confirm(a, "0123456789abcdef0123456789abcdef", "h1"))).Text);
    }

    // ---------------------------------------------------------------- what the sessions used

    [Fact]
    public async Task What_a_session_used_is_read_after_its_folder_is_frozen_and_not_before()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(("a", ["a.txt"]));
        var a = b.Attempt("a");
        File.WriteAllText(Path.Combine(a.Worktree!, "a.txt"), "5\n");

        // Each time the writer's transcript is read from here on: whether its folder was already kept as a commit.
        var frozenFirst = new ConcurrentQueue<bool>();
        b.Sessions.UsedBy = id =>
        {
            if (id != a.SessionId) return null;
            frozenFirst.Enqueue(b.Pinned(a.AttemptId) != null);
            return new(1_000, 0, 100);
        };
        await b.OkAsync(a.SessionId!, "engineering_submit", b.HandIn("a"));

        await b.UntilAsync(() => b.Run.Ledger.Any(u => u.Session == a.SessionId && u.Used != null) && b.Dispatch.Idle, "what the writer used to be recorded");
        Assert.NotEmpty(frozenFirst);
        Assert.All(frozenFirst, frozen => Assert.True(frozen, "The writer's transcript was read while its hand-in was still waiting to be frozen."));
    }

    // ---------------------------------------------------------------- which paths a task may change

    private static readonly DateTime T0 = new(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc);

    private static EngineeringRun Planned(EngineeringScheduler s, params (string Key, string[] Scopes)[] tasks)
    {
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base",
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }],
            Checks = [new CheckProfile { Id = "rule", Name = "Rule" }],
        };
        var planned = s.Apply(run, new SubmitPlan("p1", 0, Plan(tasks)), T0);
        Assert.True(planned.Ok, planned.Message);
        return run;
    }

    private static PlanProposal Plan(params (string Key, string[] Scopes)[] tasks) => new()
    {
        Tasks = [.. tasks.Select(t => new PlannedTask { Key = t.Key, Title = "Change " + t.Key, AllowedRoleIds = ["writer"], WriteScopes = [.. t.Scopes], Acceptance = [t.Key + " is done"] })],
    };

    [Fact]
    public void A_hand_in_is_frozen_once_becomes_the_result_only_by_its_own_token_and_waits_for_nobody_for_good()
    {
        var s = new EngineeringScheduler();
        var run = Planned(s, ("a", ["a.txt"]));
        var (task, a) = (run.Tasks.Single(t => t.Key == "a"), run.Attempts.Single(x => x.WorkerId != EngineeringScheduler.Host));
        var minutes = run.Limits.LaunchMinutes;
        EngineeringResult Do(EngineeringCommand c, DateTime? at = null) => s.Apply(run, c, at ?? T0);
        ConfirmResult With(string request, string token) => new(request, a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, token);

        // Nothing to confirm before it has handed in, nor before its folder is frozen.
        Assert.Equal("not_submitted", Do(With("c0", "anything")).Code);
        Assert.True(Do(new SubmitResult("s1", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done")).Ok);
        Assert.True(AttemptStatus.CapturePending(a));
        Assert.Null(EngineeringScheduler.CaptureToken(a));
        Assert.Equal("capture_pending", Do(With("c0", "anything")).Code);
        Assert.Contains("not yet recorded", task.Note);

        // Frozen, with the step that froze it done in the same change: not its result yet, and its worker has its time to confirm.
        var step = run.Operations.Single(o => o.Kind == EngineeringOperation.Capture);
        Assert.True(Do(new Finish(step.OperationId, new Freeze(a.AttemptId, "commit-1", "tree-1"))).Ok);
        Assert.Equal((EngineeringOperation.Done, "commit-1", "tree-1", AttemptStatus.Submitted, WorkStatus.Submitted), (step.State, a.FrozenCommit, a.FrozenTree, a.Status, task.Status));
        Assert.Equal((T0.AddMinutes(minutes), null, null), (a.Deadline, a.OutputCommit, task.OutputCommit));
        Assert.True(AttemptStatus.Frozen(a));
        Assert.Contains("isn't its result yet", task.Note);
        // Frozen once: the same again changes nothing, and another commit is never put in its place or recorded for it.
        Assert.True(Do(new Freeze(a.AttemptId, "commit-1", "tree-1")).Ok);
        Assert.Equal("already_frozen", Do(new Freeze(a.AttemptId, "commit-2", "tree-2")).Code);
        Assert.Equal(EngineeringScheduler.ConfirmRequired, Do(new Capture(a.AttemptId, "commit-2")).Code);
        Assert.Equal(("commit-1", "tree-1", AttemptStatus.Submitted), (a.FrozenCommit, a.FrozenTree, a.Status));

        // The token stands for this attempt, this commit and this tree, and for nothing else.
        var token = EngineeringScheduler.CaptureToken(a)!;
        EngineeringAttempt Like(Action<EngineeringAttempt> but)
        {
            var other = new EngineeringAttempt { AttemptId = a.AttemptId, HandoffId = a.HandoffId, FrozenCommit = a.FrozenCommit, FrozenTree = a.FrozenTree };
            but(other);
            return other;
        }
        Assert.Equal(token, EngineeringScheduler.CaptureToken(Like(_ => { })));
        foreach (var other in new[] { Like(x => x.FrozenCommit = "commit-2"), Like(x => x.FrozenTree = "tree-2"), Like(x => x.AttemptId = "another"), Like(x => x.HandoffId = "another") })
        {
            Assert.NotEqual(token, EngineeringScheduler.CaptureToken(other));
            Assert.Equal("wrong_token", Do(With("c0", EngineeringScheduler.CaptureToken(other)!)).Code);
        }
        Assert.Equal("wrong_token", Do(With("c0", "")).Code);
        Assert.Equal("wrong_handoff", Do(new ConfirmResult("c0", a.WorkerId, a.TaskId, a.AttemptId, "guessed", token)).Code);
        Assert.Equal("not_owner", Do(new ConfirmResult("c0", "someone-else", a.TaskId, a.AttemptId, a.HandoffId, token)).Code);
        Assert.Equal("wrong_task", Do(new ConfirmResult("c0", a.WorkerId, "another-task", a.AttemptId, a.HandoffId, token)).Code);
        Assert.Equal((AttemptStatus.Submitted, null), (a.Status, a.OutputCommit));   // none of that recorded anything

        // Not confirmed in its time: looked into, once, like any attempt past its time.
        Assert.True(Do(new Tick(), T0.AddMinutes(minutes + 1)).Ok);
        Assert.True(a.Overdue);
        Assert.Single(run.Operations, o => o.Kind == EngineeringOperation.Reconcile && o.AttemptId == a.AttemptId);

        // LlamaTree reopens: a frozen hand-in is as it was, and its worker has its time again from then.
        var later = T0.AddHours(3);
        Assert.True(Do(new Restarted(), later).Ok);
        Assert.Equal((AttemptStatus.Submitted, WorkStatus.Submitted, "commit-1", later.AddMinutes(minutes), false), (a.Status, task.Status, a.FrozenCommit, a.Deadline, a.Overdue));

        // Confirmed: that commit and tree are the result.
        Assert.True(Do(With("c1", token), later).Ok);
        Assert.Equal((AttemptStatus.Accepted, "commit-1", "tree-1", "commit-1", WorkStatus.Accepted, null, null), (a.Status, a.OutputCommit, a.OutputTree, task.OutputCommit, task.Status, a.Deadline, task.Note));
        // Confirmed again, by the same request or another: answered as done. With another token: refused.
        Assert.True(Do(With("c1", token), later).Ok);
        Assert.True(Do(With("c2", token), later).Ok);
        Assert.Equal("already_submitted", Do(With("c3", EngineeringScheduler.CaptureToken(Like(x => x.FrozenTree = "tree-2"))!), later).Code);
        Assert.Equal(("commit-1", "tree-1"), (a.OutputCommit, a.OutputTree));
    }

    [Fact]
    public void After_a_restart_a_hand_in_still_to_be_frozen_with_nothing_noted_to_do_for_it_fails_and_one_stopped_is_never_confirmed()
    {
        var s = new EngineeringScheduler();
        var run = Planned(s, ("a", ["a.txt"]), ("b", ["b.txt"]));
        var (a, b) = (run.Attempt(run.Tasks.Single(t => t.Key == "a").CurrentAttemptId)!, run.Attempt(run.Tasks.Single(t => t.Key == "b").CurrentAttemptId)!);
        foreach (var x in new[] { a, b }) Assert.True(s.Apply(run, new SubmitResult("s-" + x.AttemptId, x.WorkerId, x.TaskId, x.AttemptId, x.HandoffId, "done"), T0).Ok);
        // b is frozen. a's steps are marked done with nothing kept of its hand-in, as an earlier build could leave a run.
        Assert.True(s.Apply(run, new Finish(run.Operations.Single(o => o.Kind == EngineeringOperation.Capture && o.AttemptId == b.AttemptId).OperationId, new Freeze(b.AttemptId, "commit-b", "tree-b")), T0).Ok);
        foreach (var op in run.Operations.Where(o => o.AttemptId == a.AttemptId || o.AttemptId == b.AttemptId)) op.State = EngineeringOperation.Done;

        Assert.True(s.Apply(run, new Restarted(), T0.AddHours(1)).Ok);

        // The one that waits on LlamaTree with nothing to move it fails, for the person; the frozen one waits for its worker.
        Assert.Equal((AttemptStatus.Failed, WorkStatus.Failed), (a.Status, run.TaskOf(a.TaskId)!.Status));
        Assert.Equal((AttemptStatus.Submitted, WorkStatus.Submitted), (b.Status, run.TaskOf(b.TaskId)!.Status));

        // The run is stopped: the right token confirms nothing any more.
        var token = EngineeringScheduler.CaptureToken(b)!;
        Assert.True(s.Apply(run, new Cancel(), T0.AddHours(1)).Ok);
        Assert.Equal("cancelled", s.Apply(run, new ConfirmResult("c1", b.WorkerId, b.TaskId, b.AttemptId, b.HandoffId, token), T0.AddHours(1)).Code);
        Assert.Equal((AttemptStatus.Revoked, null), (b.Status, b.OutputCommit));
    }

    [Fact]
    public void Someone_who_writes_is_told_that_handing_in_takes_two_calls_and_a_reviewer_is_not()
    {
        var s = new EngineeringScheduler();
        var run = Planned(s, ("a", ["a.txt"]));
        var (task, a) = (run.Tasks.Single(t => t.Key == "a"), run.Attempts.Single(x => x.WorkerId != EngineeringScheduler.Host));
        foreach (var keep in new[] { true, false })
        {
            run.Limits.KeepSessions = keep;
            var brief = EngineeringPrompts.Brief(run, task, a);
            Assert.Contains("two calls", brief);
            Assert.Contains("captureToken", brief);
            Assert.Contains("provisional receipt", brief);
            Assert.Contains("not part of your result", brief);
            Assert.Equal(keep, brief.Contains("Your session stays"));
            Assert.InRange(brief.Length, 200, LlamaTree.Relay.SessionControl.MaxPrompt);
        }
        var review = new EngineeringTask { Id = "r", Kind = TaskKind.Review, Title = "Review of the candidate" };
        var told = EngineeringPrompts.Brief(run, review, new EngineeringAttempt { AttemptId = "ra", TaskId = "r", HandoffId = "rh" });
        Assert.Contains("verdict", told);
        Assert.DoesNotContain("captureToken", told);
    }

    [Fact]
    public void Scopes_that_differ_only_by_case_are_two_scopes_and_the_tasks_that_have_them_still_dont_run_at_once()
    {
        var s = new EngineeringScheduler();
        var run = Planned(s, ("lower", ["src/", "Src/", "src/"]), ("upper", ["SRC/Rule.cs"]));

        // Each is kept as it was written, once: what may be changed is said by exact Git paths.
        Assert.Equal(["src/", "Src/"], run.Tasks.Single(t => t.Key == "lower").WriteScopes);
        Assert.Equal(["SRC/Rule.cs", "Src/", "src/"], EngineeringDispatch.Scopes(run));

        // Whether two tasks may run at once is another question, answered the careful way: on a file system that
        // doesn't tell case apart they would write the same files.
        Assert.True(PlanValidator.Overlap(["src/"], ["Src/"]));
        Assert.True(PlanValidator.Overlap(["src/Rule.cs"], ["SRC/"]));
        Assert.False(PlanValidator.Overlap(["src/"], ["docs/"]));   // and two that can't meet do run together
        Assert.Equal((WorkStatus.Reserved, WorkStatus.Ready), (run.Tasks.Single(t => t.Key == "lower").Status, run.Tasks.Single(t => t.Key == "upper").Status));
        Assert.Contains("may change the same files", run.Tasks.Single(t => t.Key == "upper").Note);
    }

    [Fact]
    public void A_plan_given_again_with_a_scope_in_another_case_is_a_changed_task_and_not_the_one_it_was()
    {
        var s = new EngineeringScheduler();
        var run = Planned(s, ("a", ["src/"]));
        var was = run.Tasks.Single(t => t.Key == "a").Id;

        // The very same plan changes nothing.
        Assert.Equal("same_plan", s.Apply(run, new SubmitPlan("p2", 1, Plan(("a", ["src/"]))), T0).Code);

        // With Src/ for src/ the task may change other paths: it is another task, and whoever had the old one is stopped.
        var changed = s.Apply(run, new SubmitPlan("p3", 1, Plan(("a", ["Src/"]))), T0);
        Assert.True(changed.Ok, changed.Message);
        var now = run.Tasks.Single(t => t.Key == "a");
        Assert.NotEqual(was, now.Id);
        Assert.Equal(["Src/"], now.WriteScopes);
    }

    [Fact]
    public void A_mending_may_write_under_each_scope_of_the_plan_as_it_was_written()
    {
        var ids = 0;
        var s = new EngineeringScheduler(() => "id" + ++ids);
        var run = Planned(s, ("lower", ["src/"]), ("upper", ["Src/"]), ("again", ["src/"]));
        // Each piece in turn (they can't run at once), then the pieces combined, then the checks, which fail.
        for (var guard = 0; run.Tasks.Any(t => t.Kind == TaskKind.Implementation && t.Status != WorkStatus.Accepted); guard++)
        {
            Assert.True(guard < 10);
            foreach (var a in run.Attempts.Where(a => a.Status == AttemptStatus.Reserved && a.WorkerId != EngineeringScheduler.Host).ToList())
            {
                Assert.True(s.Apply(run, new SubmitResult("s-" + a.AttemptId, a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "done"), T0).Ok);
                Assert.True(WriterHandIn.Record(s, run, a.AttemptId, "commit-" + a.AttemptId, T0).Ok);
            }
        }
        var combining = run.Attempts.Single(a => run.TaskOf(a.TaskId)!.Kind == TaskKind.Integration);
        Assert.True(s.Apply(run, new Capture(combining.AttemptId, "candidate"), T0).Ok);
        var checks = run.Attempts.Single(a => run.TaskOf(a.TaskId)!.Kind == TaskKind.Verification);
        var failed = s.Apply(run, new RecordChecks(checks.AttemptId,
            [new EngineeringEvidence { EvidenceId = "e1", RunId = run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "rule", ProfileVersion = 1, CandidateCommit = "candidate", PlanRevision = 1, Outcome = CheckOutcome.Failed, Note = "1 test failed." }]), T0);
        Assert.True(failed.Ok, failed.Message);
        // Before anyone mends it, LlamaTree looks for the tasks the failure comes from. Here that comes to nothing
        // (it couldn't be run), so nobody is named and the whole candidate is mended, as it was before there was a search.
        var search = run.Operations.Single(o => o.Kind == EngineeringOperation.Diagnose);
        Assert.DoesNotContain(run.Tasks, t => t.Kind == TaskKind.Fix);
        Assert.True(s.Apply(run, new Finish(search.OperationId, null), T0).Ok);
        Assert.Equal(EngineeringDiagnosis.NotHad, Assert.Single(run.Diagnoses).State);

        var fix = run.Tasks.Single(t => t.Kind == TaskKind.Fix);
        Assert.Null(fix.OfferFirst);
        Assert.Equal(["src/", "Src/"], fix.WriteScopes);
    }
}
