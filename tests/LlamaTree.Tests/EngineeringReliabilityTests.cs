using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Panels;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;
using Fixture = LlamaTree.Tests.EngineeringVerificationTests.Fixture;

namespace LlamaTree.Tests;

/// <summary>
/// One run taken through everything that can go wrong with it in turn, with the real pieces joined up: the runs of a
/// profile kept on disk, the rules, what carries out the run's work, real Git in a folder of the test's own, a real
/// check command, and the tools as the lead's and the workers' agents call them. Only the agents are played. After
/// each step the run is read four ways (the run itself, the window's page, what the lead's tool answers, and the
/// record) and the four must say the same, and say what <see cref="ResultDecision"/> says; the lead's Run panel is
/// held to the same. Beside it, the same run with nothing going wrong, and that run with nobody asked to review.
/// Where two things must happen in an order a barrier holds one back; nothing here waits for time to pass.
/// </summary>
public class EngineeringReliabilityTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    /// <summary>A place where something is held until the test lets it go: never a wait for time to pass.</summary>
    internal sealed class Barrier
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

    // ---------------------------------------------------------------- the project the run works on

    /// <summary>A JUnit report of three tests, the third failed or not.</summary>
    internal static string Junit(bool cFails)
    {
        static string Case(string name, bool failed) => $"<testcase name=\"{name}\" classname=\"suite\">{(failed ? "<failure/>" : "")}</testcase>";
        return $"<testsuites><testsuite name=\"suite\" tests=\"3\">{Case("A", false)}{Case("B", false)}{Case("C", cFails)}</testsuite></testsuites>\n";
    }

    /// <summary>
    /// The starting commit. Its check is a command that hides how its tests ended: it writes a JUnit report and ends
    /// with 0 whatever the report says. The report lists a failed test when a.flag and b.flag are both there (each
    /// alone is fine: the pieces pass apart and fail together). With lib.py not code its tests still run and one of
    /// them fails: it writes the report that lists the failure and ends badly. So it is the tests themselves that come
    /// out differently with the source broken in a copy, which is what shows that they read the copy they are given
    /// (a command that only stopped before any test would show that it builds the copy, and nothing of its tests).
    /// </summary>
    internal static (string, string)[] Project =>
    [
        ("lib.py", "x = 1\n"), ("c.txt", "1\n"), ("report.junit.src", Junit(cFails: false)), ("bad.junit.src", Junit(cFails: true)),
        .. Fixture.Script("wrapper",
            "set R=report\nif exist a.flag if exist b.flag set R=bad\nset E=0\nfindstr /c:\"@@@\" lib.py >nul && (echo lib.py: error: not code& set R=bad& set E=1)\nif not exist out mkdir out\ntype !R!.junit.src > out\\report.junit\necho wrote it\nexit /b !E!",
            "R=report; if [ -f a.flag ] && [ -f b.flag ]; then R=bad; fi\nE=0; if grep -q '@@@' lib.py; then echo 'lib.py: error: not code'; R=bad; E=1; fi\nmkdir -p out && cat $R.junit.src > out/report.junit && echo wrote it\nexit $E"),
    ];

    /// <summary>The run's checks: one required step, judged by the report it writes.</summary>
    internal static CheckProfile Checks()
    {
        var plain = Fixture.Step("wrapper", tests: false);
        return Fixture.Profile(new CheckStep { Executable = plain.Executable, Arguments = [.. plain.Arguments], TimeoutSeconds = 60, Tests = true, Report = TestReports.JUnit, ReportPath = "out/report.junit" });
    }

    // ---------------------------------------------------------------- the run, read four ways

    /// <summary>A run as it was read at one moment, every way it is shown: the run itself, the window's page, what the lead's tool answered, and the record as data and as text.</summary>
    internal sealed record Shown(EngineeringRun Run, ResultDecision Decision, JsonObject Page, JsonNode View, JsonObject Record, string Text)
    {
        /// <summary>Everything that is shown, as text: for what must be, or must not be, anywhere in it.</summary>
        public string[] All => [Page.ToJsonString(), View.ToJsonString(), Record.ToJsonString(), Text];

        /// <summary>What the window is shown a task as, and so sends back with a decision about it.</summary>
        public JsonNode Seen(EngineeringTask task) => Page["tasks"]!.AsArray().Single(t => t!["id"]!.GetValue<string>() == task.Id)!["seen"]!.DeepClone();
    }

    /// <summary>A run of one profile, kept on disk, with its tools called as its agents call them and only the agents played.</summary>
    internal sealed class Bench : IAsyncDisposable
    {
        public readonly TempRepo Repo = new();
        public readonly TempFolder Data = new();
        public readonly EngineeringDispatchTests.Sessions Sessions = new();
        public EngineeringRuns Runs = null!;
        public PanelMcp Mcp = null!;
        public EngineeringDispatch Dispatch = null!;
        public string RunId = "";
        /// <summary>Where a hand-in's commit is held once it is made and before the run is told it is frozen; null holds nothing.</summary>
        public Barrier? Kept;
        /// <summary>Where the person's kept examples are held just before they are applied outside a go at the checks; null holds nothing.</summary>
        public Barrier? Examples;
        /// <summary>Holds a search for where a failure comes from at the moment it is about to be run.</summary>
        public Barrier? Diagnosis;
        /// <summary>Holds a go that was in hand at the run's budget at the moment it is about to be stopped and kept.</summary>
        public Barrier? Budget;
        /// <summary>The clock the runs are held to; null: the system's.</summary>
        public TimeProvider? Clock;
        /// <summary>Which saves of the run fail, as a full disk fails them; null: none.</summary>
        public Func<EngineeringRun, bool>? Refuse;
        /// <summary>Where the copies for the checks and the examples are made; null: the machine's temporary folder.</summary>
        public string? Scratch;
        private readonly List<Barrier> barriers = [];
        private int calls;

        /// <summary>A barrier of this bench's: opened when the bench is done with, whatever became of the test.</summary>
        public Barrier Barrier()
        {
            var made = new Barrier();
            barriers.Add(made);
            return made;
        }

        /// <param name="reviewer">Whether someone is asked to review the result. Without one the run ends when its checks pass, and is never called verified.</param>
        public static async Task<Bench> StartAsync(bool reviewer = true)
        {
            var b = new Bench();
            b.Repo.Commit(Project);
            File.WriteAllText(b.Data.File(EngineeringFeature.FileName), """{ "preview": true }""");
            b.Open();
            b.RunId = (await b.Runs.StartAsync("lead", b.Repo.Root, new EngineeringStart("Change the library, and flag what was changed.",
                [new EngineeringRole { Id = "writer", Title = "Writer", Command = "codex", Writes = true, Max = 2 }, .. reviewer ? new[] { new EngineeringRole { Id = "reviewer", Title = "Reviewer", Command = "claude", Reviews = true } } : []],
                [Checks()], new EngineeringLimits { FixRounds = 0 }, Constraints: ["Keep the report's three tests."], WorkersChoose: true))).RunId;
            return b;
        }

        /// <summary>A run of another project than this file's own: started as <paramref name="start"/> says, from a commit of <paramref name="project"/>.</summary>
        /// <param name="holdExamples">Whether the kept examples are held at <see cref="Examples"/> before they are first applied.</param>
        /// <param name="maxSessions">How many sessions this profile's runs share, as its file says; null: the file doesn't say, and it is the default.</param>
        /// <param name="scratch">A folder of the test's own for the copies the checks and the examples are run in; null: the machine's temporary folder, as for every run.</param>
        public static async Task<Bench> StartAsync(EngineeringStart start, (string, string)[] project, bool holdExamples = false, int? maxSessions = null, TimeProvider? clock = null, string? scratch = null)
        {
            var b = new Bench { Clock = clock, Scratch = scratch };
            b.Repo.Commit(project);
            File.WriteAllText(b.Data.File(EngineeringFeature.FileName), maxSessions is { } shared ? $$"""{ "preview": true, "maxSessions": {{shared}} }""" : """{ "preview": true }""");
            if (holdExamples) b.Examples = b.Barrier();
            b.Open();
            b.RunId = (await b.Runs.StartAsync("lead", b.Repo.Root, start)).RunId;
            return b;
        }

        private async Task SaveAsync(EngineeringRun run)
        {
            if (Refuse?.Invoke(run) == true) throw new IOException("There is not enough space on the disk.");
            await Runs.Store.SaveAsync(run);
        }

        private void Open()
        {
            Runs = new EngineeringRuns(Data.Path, null, c =>
            {
                Sessions.Coordinator = c;
                Dispatch = new EngineeringDispatch(c, Sessions, new GitWorkspaces(), new TeamSnapshots(), new CheckRunner(Runs.Store, temp: Scratch));
                Dispatch.BeforeFrozenKept = (_, _) => Kept?.HoldAsync() ?? System.Threading.Tasks.Task.CompletedTask;
                Dispatch.BeforeExamples = _ => Examples?.HoldAsync() ?? System.Threading.Tasks.Task.CompletedTask;
                Dispatch.BeforeDiagnosis = _ => Diagnosis?.HoldAsync() ?? System.Threading.Tasks.Task.CompletedTask;
                Dispatch.BeforeBudgetKept = _ => Budget?.HoldAsync() ?? System.Threading.Tasks.Task.CompletedTask;
                Dispatch.Attach();
            }, save: SaveAsync, time: Clock);
            Mcp = new PanelMcp(new PanelStore(Data.File("panels-" + Guid.NewGuid().ToString("N")[..8] + ".json")), engineering: Runs);
        }

        /// <summary>LlamaTree closes as it is, and starts again: the run is read back as it was last saved.</summary>
        /// <param name="atRest">False: it closes with something of the app's own still under way (held at a barrier), which is then lost with it.</param>
        public async Task ReopenAsync(bool atRest = true)
        {
            if (atRest) await UntilAsync(() => Dispatch.Idle, "the run to come to rest");
            await Coordinator.DisposeAsync();
            Open();
            Assert.Empty(await Runs.OpenAsync());
        }

        public EngineeringCoordinator Coordinator => Runs.Of(RunId)!;
        public EngineeringRun Run => Coordinator.Run;
        public EngineeringTask Task(string key) => Run.Tasks.Single(t => t.Key == key);
        public EngineeringTask Kind(string kind) => Run.Tasks.Single(t => t.Kind == kind);
        public EngineeringAttempt Attempt(EngineeringTask task) => Run.Attempt(Run.TaskOf(task.Id)!.CurrentAttemptId)!;
        public EngineeringAttempt Attempt(string key) => Attempt(Task(key));
        public string Head() => Repo.Git("rev-parse", "HEAD").Trim();
        public string Show(string commit, string file) => Repo.Git("show", $"{commit}:{file}").Trim();
        public string TreeOf(string commit) => Repo.Git("rev-parse", commit + "^{tree}").Trim();
        public string[] Files(string commit) => Repo.Git("ls-tree", "-r", "--name-only", commit).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        /// <summary>The commit the run keeps for an attempt, if it keeps one.</summary>
        public string? Pinned(string attemptId)
        {
            var at = Repo.Git("for-each-ref", "--format=%(objectname)", CandidateBuilder.RefOf(RunId, attemptId)).Trim();
            return at.Length > 0 ? at : null;
        }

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

        /// <summary>
        /// The lead's plan, given through its tool: a (the library and its flag), b (a file of its own) and c, which
        /// builds on a. LlamaTree gives a and b out and starts their sessions; c waits for whoever is free to take it.
        /// </summary>
        public async Task PlanAsync(string bWrites)
        {
            object Planned(string key, string[] scopes, params string[] after) =>
                new { key, title = "Change " + key, allowedRoleIds = new[] { "writer" }, dependsOn = after, writeScopes = scopes, acceptance = new[] { key + " is done" } };
            await OkAsync("lead", "engineering_plan", new
            {
                requestId = "plan-1", expectedPlanRevision = 0,
                tasks = new[] { Planned("a", ["lib.py", "a.flag"]), Planned("b", [bWrites]), Planned("c", ["c.txt", "late.txt"], "a") },
            });
            await UntilAsync(() => new[] { "a", "b" }.All(k => Attempt(k) is { SessionId: not null, Worktree: not null }) && Dispatch.Idle, "the writers' sessions");
        }

        /// <summary>What a worker sends to hand in: the first call.</summary>
        public static object HandIn(EngineeringAttempt a, string request, int wait) =>
            new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = "Done as asked.", waitSeconds = wait };

        /// <summary>What a worker sends to confirm what was frozen: the same ids, and the token.</summary>
        public static object Confirm(EngineeringAttempt a, string request, string token) =>
            new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, captureToken = token };

        /// <summary>A hand-in with nothing in its way, both steps: the folder frozen, and what was frozen confirmed with its token. The commit recorded.</summary>
        public async Task<string> HandInAsync(EngineeringTask task, string request)
        {
            var a = Attempt(task);
            var receipt = await OkAsync(a.SessionId!, "engineering_submit", HandIn(a, request, wait: 50));
            Assert.Equal((false, "frozen"), (receipt["recorded"]!.GetValue<bool>(), receipt["state"]!.GetValue<string>()));
            var done = await OkAsync(a.SessionId!, "engineering_submit", Confirm(a, request, receipt["captureToken"]!.GetValue<string>()));
            Assert.Equal((true, receipt["frozenCommit"]!.GetValue<string>()), (done["recorded"]!.GetValue<bool>(), done["outputCommit"]!.GetValue<string>()));
            return done["outputCommit"]!.GetValue<string>();
        }

        /// <summary>The reviewer says what it found of the result it was given, in the one call a review is.</summary>
        public async Task ReviewAsync(string verdict, string request)
        {
            var a = Attempt(Kind(TaskKind.Review));
            await OkAsync(a.SessionId!, "engineering_submit", new { requestId = request, taskId = a.TaskId, attemptId = a.AttemptId, handoffId = a.HandoffId, summary = verdict == EngineeringScheduler.Clean ? "Read all of it." : "The flag is set and nothing reads it.", verdict });
            await UntilAsync(() => Kind(TaskKind.Review).Status == WorkStatus.Accepted && Attempt(Kind(TaskKind.Review)).AttemptId == a.AttemptId && Dispatch.Idle, "the review to be recorded");
        }

        /// <summary>The window's message for a decision about a task as it was shown (what <c>engineering.decide</c> is sent), made into its command as the app makes it.</summary>
        public EngineeringCommand Decision(string action, EngineeringTask task, JsonNode seen, string? text = null)
        {
            var msg = new JsonObject { ["run"] = RunId, ["action"] = action, ["task"] = task.Id, ["seen"] = seen.DeepClone() };
            if (text != null) msg["text"] = text;
            return AppHost.EngineeringDecision(JsonDocument.Parse(msg.ToJsonString()).RootElement);
        }

        /// <summary>Checks the result against the person's branch as it is now, as the window's button does, to its end.</summary>
        public Task LandAsync() => Runs.Land(RunId, Repo.Root, new CheckRunner(Runs.Store, temp: Scratch));

        /// <summary>
        /// The one comparison made after every step. The run is read as it is, as the window's page, as the lead's tool
        /// answers and as the record, all of the same version, and the four must agree with each other and with
        /// <see cref="ResultDecision.Of"/> the run: its state, what its result is called and where the run is said to
        /// stand, each task, each review for itself, each go at the checks with every try with a file broken on purpose,
        /// the result, each check against the branch, and what is offered to take it with. The lead's Run panel is read
        /// with them: its headline and its badge are the decision's. Every disagreement is listed, not the first alone.
        /// </summary>
        /// <param name="status">What the run's state must be now (a <see cref="RunStatus"/>).</param>
        /// <param name="landing">The command of the check against the branch that must be the one to take now; null when none must be.</param>
        /// <param name="withheld">Words that must be in the reason nothing is offered; null when nothing may be withheld.</param>
        public async Task<Shown> AgreeAsync(string step, string status, string? landing = null, string? withheld = null)
        {
            EngineeringRun run;
            JsonNode view;
            for (var until = DateTime.UtcNow.Add(Patience); ; await System.Threading.Tasks.Task.Delay(20))
            {
                run = Run;
                var (refused, answer) = await CallAsync("lead", "engineering_status", new { });
                Assert.False(refused, step + ": the lead's engineering_status was refused: " + answer);
                view = JsonNode.Parse(answer)!;
                // All four of one version of the run: read again if it moved on while the lead's tool was answering.
                if (Run.Version == run.Version && view["version"]!.GetValue<int>() == run.Version) break;
                if (DateTime.UtcNow > until) throw new TimeoutException(step + ": the run never came to rest to be read.");
            }
            var (page, record, decision, panel) = (Runs.PageOf(run), Runs.RecordOf(run, DateTime.UtcNow), ResultDecision.Of(run), Runs.PanelOf(run));
            var text = EngineeringRecord.Text(record);
            var headline = panel["items"]![0]!;
            var details = headline["details"]!.GetValue<string>();
            var shown = new Shown(run, decision, page, view, record, text);
            var wrong = new List<string>();
            void Same(string what, string? expected, params (string Where, string? Actual)[] seen)
            {
                foreach (var (where, actual) in seen)
                    if (actual != expected) wrong.Add($"{what}: {where} has {actual ?? "(nothing)"}, expected {expected ?? "(nothing)"}");
            }
            static string? S(JsonNode? node) => node?.GetValue<string>();
            static string Lines(IEnumerable<string> lines) => string.Join("\n", lines);

            // The run's state, and what its result is called: the one decision, carried whole.
            var actual = EngineeringScheduler.Status(run);
            Same("state", status, ("the run", actual));
            // As it is shown, in every place alike: "verified" only for a result that is called verified, and otherwise that the run finished and its result is not.
            var shownAs = actual == RunStatus.Verified && decision.Label != ResultLabel.Verified ? RunStatus.NotVerified : actual;
            Same("state as shown", shownAs, ("the page", S(page["status"])), ("the lead's tool", S(view["status"])), ("the record", S(record["status"])));
            if (decision.Label != ResultLabel.Verified)
                foreach (var (where, said) in new[] { ("the page", S(page["status"])), ("the lead's tool", S(view["status"])), ("the record", S(record["status"])), ("where the run is said to stand", S(page["place"])) })
                    if (said == "verified") wrong.Add($"state as shown: {where} says verified of a result called {decision.Label}");
            Same("decision", decision.ToJson().ToJsonString(), ("the page", page["decision"]?.ToJsonString()), ("the lead's tool", view["decision"]?.ToJsonString()), ("the record", record["decision"]?.ToJsonString()));
            Same("version", run.Version.ToString(), ("the page", page["version"]?.ToJsonString()), ("the lead's tool", view["version"]?.ToJsonString()));
            Same("verified", decision.Label == ResultLabel.Verified ? "true" : "false", ("the record", record["verified"]?.ToJsonString()));
            if (!text.Contains("**Came to:** " + decision.Text + "\n")) wrong.Add($"headline: the record's text doesn't say it came to \"{decision.Text}\"");
            var over = RunStatus.Over(actual);
            if (over && !S(view["next"])!.StartsWith(decision.Text + ". This run is over.", StringComparison.Ordinal)) wrong.Add($"headline: the lead is told \"{S(view["next"])}\", not \"{decision.Text}\"");
            if (over != (view["readOnly"]?.GetValue<bool>() == true)) wrong.Add($"the lead's tool says readOnly {view["readOnly"]?.ToJsonString() ?? "(nothing)"} of a run that is {(over ? "over" : "under way")}");
            Same("over", over ? "true" : "false", ("the page", page["over"]?.ToJsonString()));
            // Where the run is said to stand: by its state while it is under way, and once it is over by what its result
            // is called, in the decision's own words, whichever of them that is. Never "verified" for anything else.
            var place = actual switch
            {
                RunStatus.Planning => "waiting for the lead's plan", RunStatus.Active => "under way", RunStatus.Verifying => "being checked and reviewed",
                RunStatus.WaitingForUser => "waiting for your answer", RunStatus.NeedsDecision when run.BudgetStops.LastOrDefault() is { RaisedAt: null } => "at its budget: waiting for you to decide", RunStatus.NeedsDecision => "waiting for you to decide", RunStatus.Paused => "paused",
                RunStatus.Verified or RunStatus.AcceptedWithException => decision.Text switch
                {
                    "Verified" => "verified", "Not verified: accepted as it is" => "accepted as it is", "No result yet" => "over, with no result",
                    var called => char.ToLowerInvariant(called[0]) + called[1..].Replace(". No review", ", no review"),
                },
                _ => "stopped",
            };
            Same("place", place, ("the page", S(page["place"])), ("the Run panel", S(panel["subtitle"])?.Replace("Engineering run · ", "")));
            var needs = page["needsYou"]!.GetValue<bool>();
            Same("the Run panel's headline", char.ToUpperInvariant(place[0]) + place[1..] + (needs ? ". Open Engineering run › Manage in this session's menu." : "."), ("the Run panel", S(headline["subtitle"])));
            // Its badge: the person's decision while one is waited for, else what the result is called, and green for "Verified" alone.
            var working = run.Tasks.Count(t => t.Status is WorkStatus.Running or WorkStatus.Reserved);
            var badge = needs ? "Your decision (warning)" : decision.Label switch
            {
                ResultLabel.Verified => "Verified (success)",
                ResultLabel.ChecksPassed => decision.Checks == CheckFact.None ? "No checks agreed (info)" : "Checks passed (info)",
                ResultLabel.Accepted => "Accepted as it is (warning)",
                _ => working > 0 ? $"{working} working (info)" : null,
            };
            Same("badge", badge, ("the Run panel", panel["badge"] is { } shownBadge ? $"{S(shownBadge["text"])} ({S(shownBadge["tone"])})" : null));
            if ((needs ? "Your decision (warning)" : null) != (headline["badges"]?[0] is { } first ? $"{S(first["text"])} ({S(first["tone"])})" : null)) wrong.Add("badge: the Run panel's first item " + (needs ? "doesn't say a decision is waited for" : "says a decision is waited for when none is"));
            // What the result is called is in the panel in the decision's words, with each fact for itself, once there is a result and never before.
            var resultSaid = $"**The result**\n\n{decision.Text}.\n\n- Checks: {decision.ChecksText}.\n- Reviews: {decision.ReviewsText}.";
            if (page["take"] != null && !details.Contains(resultSaid)) wrong.Add($"headline: the Run panel doesn't say the result came to \"{decision.Text}\", with checks \"{decision.ChecksText}\" and reviews \"{decision.ReviewsText}\"");
            if (page["take"] == null && details.Contains("**The result**")) wrong.Add("headline: the Run panel speaks of a result where the page has none to take");
            if (over && !S(view["next"])!.Contains($" Checks: {decision.ChecksText}. Reviews: {decision.ReviewsText}.")) wrong.Add("headline: the lead isn't told the checks and the reviews in the decision's words");
            if (!text.Contains($"- **Checks:** {decision.ChecksText}\n- **Reviews:** {decision.ReviewsText}\n")) wrong.Add("headline: the record's text doesn't give the checks and the reviews in the decision's words");

            // Each task: where it stands, what its reviewer said, and what was accepted of it.
            Same("tasks", Lines(run.Tasks.Select(t => $"{t.Id} {t.Kind} {t.Status} {run.Attempt(t.CurrentAttemptId)?.Verdict} {t.Exception}")),
                ("the page", Lines(page["tasks"]!.AsArray().Select(t => $"{S(t!["id"])} {S(t["kind"])} {S(t["status"])} {S(t["verdict"])} {S(t["exception"])}"))),
                ("the lead's tool", Lines(view["tasks"]!.AsArray().Select(t => $"{S(t!["id"])} {S(t["kind"])} {S(t["status"])} {S(t["verdict"])} {S(t["acceptedAsItIsBecause"])}"))));
            Same("accepted as it is", Lines(run.Tasks.Where(t => t.Exception != null).Select(t => $"{t.Title}: {t.Exception} (for {t.ExceptionFor?.Candidate})")),
                ("the record", Lines(record["accepted"]!.AsArray().Select(a => $"{S(a!["what"])}: {S(a["reason"])} (for {S(a["for"]?["candidate"])})"))));
            Same("reviews", Lines(run.Tasks.Where(t => t.Kind == TaskKind.Review).Select(t => $"{t.Status} {run.Attempt(t.CurrentAttemptId)?.Verdict} of {run.Attempt(t.CurrentAttemptId)?.StartCommit}")),
                ("the record", Lines(record["reviews"]!.AsArray().Select(r => $"{S(r!["status"])} {S(r["verdict"])} of {S(r["of"])}"))));
            // Each review for itself: where it stands for the result as it is, worked out here from the run (not in yet;
            // of another commit than the result; clean; found something, which was accepted as it is or wasn't), and
            // the same in the decision every place carries, in the record's own list, and in words wherever it is told.
            var result0 = run.CandidateTask() is { Status: WorkStatus.Accepted } combined ? combined.OutputCommit : null;
            var reviewTasks = run.Tasks.Where(t => t.Kind == TaskKind.Review).ToList();
            string Stands(EngineeringTask t) => run.Attempt(t.CurrentAttemptId) is not { } a || t.Status != WorkStatus.Accepted ? ReviewFact.Pending
                : result0 != null && a.StartCommit != result0 ? ReviewFact.Stale
                // Nothing found, by a session without the guard its role requires: its own state, accepted or not, and never clean.
                : a.Verdict == EngineeringScheduler.Clean && a.Launch is { Missing: true, Required: RoleNeed.ReadOnly } ? (t.Exception != null ? ReviewFact.GuardWaived : ReviewFact.GuardMissing)
                : a.Verdict == EngineeringScheduler.Clean ? ReviewFact.Clean : t.Exception != null ? ReviewFact.Waived : a.Verdict == EngineeringScheduler.Findings ? ReviewFact.Findings : ReviewFact.Pending;
            string? Of(EngineeringTask t) => run.Attempt(t.CurrentAttemptId)?.StartCommit;
            string? Waived(EngineeringTask t) => Stands(t) is ReviewFact.Waived or ReviewFact.GuardWaived ? t.Exception : null;
            if (reviewTasks.Any(t => Stands(t) is ReviewFact.GuardMissing or ReviewFact.GuardWaived) && decision.Label == ResultLabel.Verified) wrong.Add("a review without its required guard: the result is called verified");
            Same("each review", Lines(reviewTasks.Select(t => $"{t.Id} {Stands(t)} of {Of(t)} because {Waived(t)}")),
                ("the decision", Lines(decision.Review.Select(r => $"{r.TaskId} {r.State} of {r.Reviewed} because {r.Reason}"))),
                ("the page", Lines(page["decision"]!["review"]!.AsArray().Select(r => $"{S(r!["task"])} {S(r["state"])} of {S(r["reviewed"])} because {S(r["reason"])}"))),
                ("the lead's tool", Lines(view["decision"]!["review"]!.AsArray().Select(r => $"{S(r!["task"])} {S(r["state"])} of {S(r["reviewed"])} because {S(r["reason"])}"))),
                ("the record", Lines(record["reviews"]!.AsArray().Select((r, i) => $"{reviewTasks.ElementAtOrDefault(i)?.Id} {S(r!["state"])} of {S(r["reviewed"])} because {S(r["waivedBecause"])}"))));
            Same("each review, in words", Lines(reviewTasks.Select(t => ResultDecision.ReviewText(Stands(t)))),
                ("the page", Lines(page["decision"]!["review"]!.AsArray().Select(r => S(r!["stateText"])!))), ("the lead's tool", Lines(view["decision"]!["review"]!.AsArray().Select(r => S(r!["stateText"])!))));
            foreach (var t in reviewTasks)
            {
                var said = ResultDecision.ReviewText(Stands(t)) + (Waived(t) is { } why ? ", because: " + why : "");
                // By name once someone has it. Before that the record's text has no name for it, which
                // The_record_names_the_reviewer_of_a_review_nobody_has_been_given_yet holds it to; here, the words alone.
                var given = run.Attempt(t.CurrentAttemptId) is { } a && run.Workers.Any(w => w.Id == a.WorkerId);
                if (!text.Contains($"{(given ? $"- Reviewer ({run.Roles.First(r => r.Reviews).Command})" : "")}: {said}. ")) wrong.Add($"each review: the record's text doesn't say the review is \"{said}\"");
                if (page["take"] != null && !details.Contains($"\n- Reviewer: {said}.")) wrong.Add($"each review: the Run panel doesn't say the review is \"{said}\"");
                // Its row in the panel, once it is in: done only when clean, and never done for what was found.
                var row = panel["items"]!.AsArray().Single(item => S(item!["key"]) == "Review")!["badges"]![0]!;
                var rowSays = Stands(t) switch { ReviewFact.Clean => "Done (success)", ReviewFact.Findings => "Found something (warning)", ReviewFact.Waived or ReviewFact.GuardWaived => "Accepted as it is (warning)", ReviewFact.GuardMissing => "Required guard missing (warning)", _ => null };
                if (rowSays != null) Same("each review, its row", rowSays, ("the Run panel", $"{S(row["text"])} ({S(row["tone"])})"));
            }
            if (reviewTasks.Count == 0 && !text.Contains("- No review was requested: nobody but its writers has read the result.\n")) wrong.Add("each review: the record's text doesn't say that no review was requested");

            // Each go at the checks: on which commit, what it came to, and whether it was of the result or of a landing.
            static string For(EngineeringEvidence e) => e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) == true ? "landing" : "result";
            Same("checks", Lines(run.Evidence.Select(e => $"{e.EvidenceId} {e.CandidateCommit} {e.Outcome} {For(e)} {e.Note}")),
                ("the page", Lines(page["evidence"]!.AsArray().Select(e => $"{S(e!["id"])} {S(e["candidate"])} {S(e["outcome"])} {S(e["for"])} {S(e["note"])}"))),
                ("the lead's tool", Lines(view["evidence"]!.AsArray().Select(e => $"{S(e!["id"])} {S(e["candidate"])} {S(e["outcome"])} {S(e["for"])} {S(e["note"])}"))),
                ("the record", Lines(record["goes"]!.AsArray().Select(e => $"{S(e!["id"])} {S(e["commit"])} {S(e["outcome"])} {(S(e["for"]) == "the result" ? "result" : "landing")} {S(e["note"])}"))));
            foreach (var (e, i) in run.Evidence.Select((e, i) => (e, i)))
                Same($"steps of the checks' go {e.EvidenceId}", EngineeringBoard.Steps(e)?.ToJsonString(), ("the page", page["evidence"]![i]!["steps"]?.ToJsonString()), ("the lead's tool", view["evidence"]![i]!["steps"]?.ToJsonString()));

            // Every try with a file broken on purpose, each for itself: which file, what the checks came to and the log
            // it is read by, the same on the page and for the lead; in the record, which gives no reference to read by,
            // the digest of that very log. And what each is said to have come to, in the same words everywhere.
            string? Digest(string? reference) => reference != null && Runs.Store.ReadArtifact(run.RunId, reference) is { } printed
                ? "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(printed))) : null;
            static string Tries(JsonNode? of, string log) => Lines((of?["probes"]?.AsArray() ?? []).Select(p => $"{p!["try"]}/{p["of"]} {S(p["file"])} in {S(p["commit"])}: {S(p["outcome"])}, log {S(p[log])}"));
            static string Said(JsonNode? of, string words) => Lines((of?["probes"]?.AsArray() ?? []).Select(p => S(p![words])!));
            var logs = page["logs"]!.AsArray().Select(l => S(l!["ref"])).ToHashSet();
            var results = panel["items"]!.AsArray().Where(item => S(item!["key"]) == "Result").ToList();
            foreach (var (e, i) in run.Evidence.Select((e, i) => (e, i)))
            {
                var tries = e.Probes ?? [];
                var what = $"tries with a file broken, of the checks' go {e.EvidenceId}";
                Same(what, Lines(tries.Select(p => $"{p.Number}/{tries.Count} {p.File} in {p.Commit}: {p.Outcome}, log {p.LogRef}")), ("the page", Tries(page["evidence"]![i], "output")), ("the lead's tool", Tries(view["evidence"]![i], "output")));
                Same(what, Lines(tries.Select(p => $"{p.Number}/{tries.Count} {p.File} in {p.Commit}: {p.Outcome}, log {Digest(p.LogRef)}")), ("the record", Tries(record["goes"]![i], "output")));
                Same(what + ", in words", Lines(tries.Select(p => EngineeringLogs.ProbeText(p, tries.Count))), ("the page", Said(page["evidence"]![i], "text")), ("the lead's tool", Said(view["evidence"]![i], "text")), ("the record", Said(record["goes"]![i], "said")));
                foreach (var p in tries)
                {
                    if (!text.Contains("  - " + EngineeringLogs.ProbeText(p, tries.Count))) wrong.Add($"{what}: the record's text doesn't tell try {p.Number}");
                    if (p.LogRef != null && !logs.Contains(p.LogRef)) wrong.Add($"{what}: the log of try {p.Number} isn't among those the page says can be read");
                    // The panel shows the last ten goes.
                    if (i >= run.Evidence.Count - 10 && S(results[i - Math.Max(0, run.Evidence.Count - 10)]!["details"])?.Contains("- " + EngineeringLogs.ProbeText(p, tries.Count)) != true) wrong.Add($"{what}: the Run panel doesn't tell try {p.Number}");
                }
            }
            // What each go flagged in the work's own tests, the same in every place; and the person's kept examples: every
            // version, what they show of the result, and each time one was applied, with the log it is read by (in the
            // record, that log's digest). What they show is worked out here from the rules, and is the decision's.
            foreach (var (e, i) in run.Evidence.Select((e, i) => (e, i)))
            {
                var flagged = e.Flags == null ? null : Lines(e.Flags.Select(f => $"{f.Kind} {f.Path}: {f.What}"));
                static string? Flagged(JsonNode? of) => of?["flags"] is JsonArray flags ? Lines(flags.Select(f => $"{S(f!["kind"])} {S(f["path"])}: {S(f["what"])}")) : null;
                Same($"flagged by the checks' go {e.EvidenceId}", flagged, ("the page", Flagged(page["evidence"]![i])), ("the lead's tool", Flagged(view["evidence"]![i])), ("the record", Flagged(record["goes"]![i])));
                foreach (var f in e.Flags ?? [])
                    if (!text.Contains("  - Flagged, to look at: " + EngineeringBehaviour.FlagText(f))) wrong.Add($"flagged by the checks' go {e.EvidenceId}: the record's text doesn't say: {EngineeringBehaviour.FlagText(f)}");
            }
            var examples = run.Acceptance.LastOrDefault();
            var resultTree = run.CandidateTask() is { Status: WorkStatus.Accepted, OutputCommit: { } made } ? TreeOf(made) : null;
            var behaves = examples == null ? null : resultTree == null ? null : AcceptanceRules.Judge(examples, run.Behaviour, resultTree, run.FixRound > 0 ? BehaviourRole.Repaired : BehaviourRole.Candidate);
            Same("what the kept examples show of the result", examples == null ? OriginState.NotApplicable : behaves?.State ?? OriginState.NotShown,
                ("the decision", decision.Behaviour), ("the page", S(page["decision"]!["behaviour"])), ("the lead's tool", S(view["decision"]!["behaviour"])), ("the record", S(record["decision"]!["behaviour"])));
            Same("the kept examples", EngineeringBehaviour.Json(run)?.ToJsonString(), ("the page", page["acceptance"]?.ToJsonString()), ("the lead's tool", view["acceptance"]?.ToJsonString()));
            Same("the kept examples", EngineeringBehaviour.Json(run, Digest)?.ToJsonString(), ("the record", record["acceptance"]?.ToJsonString()));
            // What LlamaTree found of where a failure comes from: the same everywhere, each with what it came to in words, and never among the results.
            Same("the diagnoses", EngineeringIsolation.Json(run)?.ToJsonString(), ("the page", page["diagnoses"]?.ToJsonString()), ("the lead's tool", view["diagnoses"]?.ToJsonString()), ("the record", record["diagnoses"]?.ToJsonString()));
            foreach (var d in run.Diagnoses)
            {
                var line = EngineeringIsolation.Line(run, d);
                if (!text.Contains("- " + line)) wrong.Add("the diagnoses: the record's text doesn't say: " + line);
                if (line.Length <= 1500 && !details.Contains("- " + line)) wrong.Add("the diagnoses: the Run panel doesn't say: " + line);
                foreach (var g in d.Tried.Where(g => g.LogRef != null))
                {
                    if (!logs.Contains(g.LogRef!)) wrong.Add("the diagnoses: what a diagnostic go printed isn't among the logs the page says can be read");
                    if (run.Evidence.Any(e => e.LogRef == g.LogRef)) wrong.Add("the diagnoses: a diagnostic go is among the run's results");
                }
            }
            if (run.Evidence.Any(e => e.Purpose == CheckPurpose.Diagnostic)) wrong.Add("the diagnoses: a diagnostic go is among the run's results");
            if (examples != null)
            {
                var kept0 = page["acceptance"]!;
                Same("the kept examples: version, identity and kind", $"{examples.Version} {examples.Identity} {examples.Kind}", ("the page", $"{kept0["version"]} {S(kept0["identity"])} {S(kept0["kind"])}"));
                Same("the kept examples: earlier versions", Lines(run.Acceptance.SkipLast(1).Select(s => $"{s.Version} {s.Identity}")), ("the page", Lines(kept0["earlier"]!.AsArray().Select(s => $"{s!["version"]} {S(s["identity"])}"))));
                Same("the kept examples: what they show of the result", behaves?.State, ("the page", S(kept0["state"])));
                Same("the kept examples: each time they were applied", Lines(run.Behaviour.Select(a => $"{a.Version} {a.Identity} {a.Commit} {a.Tree} {a.Role} {a.Outcome} {a.Example} log {a.LogRef} counts {(AcceptanceRules.Counts(examples, a) ? "true" : "false")}")),
                    ("the page", Lines(kept0["applied"]!.AsArray().Select(a => $"{a!["version"]} {S(a["identity"])} {S(a["commit"])} {S(a["tree"])} {S(a["on"])} {S(a["outcome"])} {S(a["example"])} log {S(a["output"])} counts {a["counts"]}"))));
                Same("the kept examples: the digest of what each printed", Lines(run.Behaviour.Select(a => Digest(a.LogRef) ?? "")), ("the record", Lines(record["acceptance"]!["applied"]!.AsArray().Select(a => S(a!["outputDigest"]) ?? ""))));
                foreach (var a in run.Behaviour)
                {
                    if (a.LogRef != null && !logs.Contains(a.LogRef)) wrong.Add("the kept examples: what the evaluator printed isn't among the logs the page says can be read");
                    if (!text.Contains("- " + EngineeringBehaviour.Line(run, a))) wrong.Add("the kept examples: the record's text doesn't say: " + EngineeringBehaviour.Line(run, a));
                    if (!details.Contains("- " + EngineeringBehaviour.Line(run, a))) wrong.Add("the kept examples: the Run panel doesn't say: " + EngineeringBehaviour.Line(run, a));
                }
                // What the evaluator reported on the result, counted: the one line, in each place, and each go's count as ExampleTally makes it.
                var reported = EngineeringBehaviour.ReportLine(EngineeringBehaviour.Result(run));
                Same("the kept examples: what the evaluator reported on the result", reported, ("the page", S(page["acceptance"]!["reportLine"])), ("the lead's tool", S(view["acceptance"]!["reportLine"])), ("the record", S(record["acceptance"]!["reportLine"])));
                if (reported != null && !text.Contains(reported)) wrong.Add("the kept examples: the record's text doesn't say: " + reported);
                if (reported != null && !details.Contains(reported)) wrong.Add("the kept examples: the Run panel doesn't say: " + reported);
                Same("the kept examples: what each go reported, counted", Lines(run.Behaviour.Select(a => ExampleTally.Of(a).ToJson().ToJsonString())),
                    ("the page", Lines(kept0["applied"]!.AsArray().Select(a => a!["tally"]!.ToJsonString()))), ("the lead's tool", Lines(view["acceptance"]!["applied"]!.AsArray().Select(a => a!["tally"]!.ToJsonString()))),
                    ("the record", Lines(record["acceptance"]!["applied"]!.AsArray().Select(a => a!["tally"]!.ToJsonString()))));
                Same("the kept examples: what the result's go reported, in the decision", decision.Examples?.ToJson().ToJsonString(), ("the page", page["decision"]!["tally"]?.ToJsonString()), ("the lead's tool", view["decision"]!["tally"]?.ToJsonString()), ("the record", record["decision"]!["tally"]?.ToJsonString()));
                if (!text.Contains($"Version {examples.Version} ({examples.Identity})")) wrong.Add("the kept examples: the record's text doesn't name the version the result is held to");
                if (behaves != null && !(text.Contains(behaves.Why) && details.Contains(behaves.Why))) wrong.Add("the kept examples: the record's text or the Run panel doesn't say why: " + behaves.Why);
                // Every step of every go carries what the examples show of the tree that go was of, as its fourth fact.
                foreach (var (e, i) in run.Evidence.Select((e, i) => (e, i)).Where(x => x.e.Steps != null && x.e.TreeId.Length > 0))
                {
                    var fact = AcceptanceRules.Judge(examples, run.Behaviour, e.TreeId, e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) == true ? BehaviourRole.Landing : run.FixRound > 0 ? BehaviourRole.Repaired : BehaviourRole.Candidate).Fact;
                    foreach (var s in e.Steps!.Where(s => s.Origin != null))
                        if (s.Origin!.Behaviour != fact) wrong.Add($"the kept examples: a step of the go {e.EvidenceId} says \"{s.Origin.Behaviour.State}: {s.Origin.Behaviour.Why}\", and the examples show \"{fact.State}: {fact.Why}\"");
                }
            }
            else if (record.ToJsonString().Contains("\"acceptance\":{") || details.Contains("The examples you gave")) wrong.Add("the kept examples: something is said of examples in a run that keeps none");
            // What the examples show of each check against the branch, the same in the run, the record, the page and for the lead.
            Same("the kept examples, on each check against the branch", Lines(run.Landings.Select(l => $"{l.Id} {l.Behaviour}: {l.BehaviourWhy}")), ("the record", Lines(record["landings"]!.AsArray().Select(l => $"{S(l!["id"])} {S(l["behaviour"])}: {S(l["behaviourWhy"])}"))));
            foreach (var shownLanding in new[] { ("the page", page["take"]?["landing"]), ("the lead's tool", view["landing"]) })
                if (shownLanding.Item2 is { } one0 && run.Landings.FirstOrDefault(l => l.Id == S(one0["id"])) is { } its)
                    Same("the kept examples, on the latest check against the branch", $"{its.Behaviour}: {its.BehaviourWhy}", (shownLanding.Item1, $"{S(one0["behaviour"])}: {S(one0["behaviourWhy"])}"));

            // A review of what would land on a branch that moved: where it stands is worked out here from the rules and
            // the run's own goes at it, and is what the landing keeps and every place carries. What would land is called
            // verified only with a fresh review of that very commit, for the branch as it is, that found nothing.
            foreach (var l in run.Landings.Where(l => l.Commit != null && l.Tree != null && run.Tasks.Any(t => t.Kind == TaskKind.CombinedReview && t.LandingId == l.Id)))
            {
                var judged = CombinedReviewRules.Judge(l.Commit!, l.Tree!, l.MovedTo ?? l.Tip, l.CombinedReviews);
                var open = run.Tasks.Any(t => t.Kind == TaskKind.CombinedReview && t.LandingId == l.Id && t.Status is WorkStatus.Pending or WorkStatus.Ready or WorkStatus.Reserved or WorkStatus.Running or WorkStatus.Submitted);
                // A review that is in counts only once the branch was read after it came in and found where it was given
                // for (the same commit on the same branch); until then, and while the branch can't be read, it is in and not counted.
                var counts = judged.State == CombinedReviewState.Valid && l.MovedOn == null && l.Unread == null && l.Confirmed == judged.Review!.AttemptId;
                var expected = judged.State == CombinedReviewState.Valid ? l.MovedOn != null ? CombinedReviewState.Invalidated : counts ? CombinedReviewState.Valid : EngineeringCombined.Unconfirmed
                    : judged.State == CombinedReviewState.Pending ? judged.State : l.MovedTo == null && open ? CombinedReviewState.Pending : l.MovedTo != null ? CombinedReviewState.Invalidated : judged.State;
                Same($"the review of what {l.Id} combined", expected, ("the run", l.Combined));
                var clean = counts && run.Attempt(judged.Review!.AttemptId) is { Verdict: EngineeringScheduler.Clean } read && read.Launch is not { Missing: true, Required: RoleNeed.ReadOnly };
                // And only where its own checks, as kept for that very commit and tree, name every test and saw each step's
                // tests load the build strictly (worked out here from the kept steps, not from what the landing says of itself).
                var own = run.Evidence.Where(e => e.AttemptId == "landing:" + l.Id && e.CandidateCommit == l.Commit && e.TreeId == l.Tree && e.Outcome == CheckOutcome.Passed).ToList();
                var strictly = run.Checks.Count > 0 && run.Checks.All(p => own.LastOrDefault(e => e.ProfileId == p.Id && e.ProfileVersion == p.Version) is { Steps: { } steps }
                    && p.Steps.Any(s => s.Tests) && steps.Where(s => s.Tests).All(s => s is { NamesRef: not null, Origin: { } o } && OriginRules.Grade(o) == OriginGrade.Strict));
                Same($"what {l.Id} would land is called", clean && decision.Label == ResultLabel.Verified && l.Checks == CheckFact.Passed && strictly ? ResultLabel.Verified : null, ("the run", l.Label));
                if (clean && l.Label != ResultLabel.Verified)
                {
                    if (l.NotVerifiedWhy is not { Length: > 0 } why) wrong.Add($"what {l.Id} would land: reviewed clean and not called verified, and nothing says why");
                    else foreach (var (where, said) in new[] { ("the page", page.ToJsonString()), ("the lead's tool", view.ToJsonString()), ("the record", record.ToJsonString()) })
                        if (l == run.Landings[^1] && !said.Contains(System.Text.Json.JsonEncodedText.Encode(why.TrimEnd('.'), System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString()) && !said.Contains(JsonValue.Create(why.TrimEnd('.'))!.ToJsonString().Trim('"'))) wrong.Add($"what {l.Id} would land: why it isn't called verified isn't said in {where}");
                }
                Same($"whether {l.Id} was reviewed as it would land", clean ? "true" : "false", ("the run", l.Reviewed == true ? "true" : "false"));
                foreach (var r in l.CombinedReviews)
                    if (run.Attempt(r.AttemptId) is not { } go || (r.Commit, r.Tree) != (l.Commit, l.Tree) || go.StartCommit != l.Commit || r.Finished != (go.Status == AttemptStatus.Accepted)) wrong.Add($"the review of what {l.Id} combined: a review is kept that isn't of that commit, or isn't as its go stands");
            }
            static string Combined(JsonNode? l) => $"{S(l?["id"])} {S(l?["combinedReview"])} {S(l?["combinedVerdict"])} {S(l?["label"])} {S(l?["reviews"])} {l?["reviewed"]} moved to {S(l?["movedTo"])}: {S(l?["combinedReviewWhy"])}";
            string CombinedKept(EngineeringLanding l) => $"{l.Id} {l.Combined} {l.CombinedVerdict} {l.Label} {l.Reviews} {(l.Reviewed is { } read ? read ? "true" : "false" : "")} moved to {l.MovedTo}: {l.CombinedWhy}";
            // In the record, what a go at landing is called is a label only for the one to take when it was written; what
            // another was called at the time is kept under a name of its own, and is no label.
            static string InRecord(JsonNode? l) => $"{S(l?["id"])} {S(l?["combinedReview"])} {S(l?["combinedVerdict"])} {(l?["current"]?.GetValue<bool>() == true ? S(l["label"]) : S(l?["wasCalled"]))} {S(l?["reviews"])} {l?["reviewed"]} moved to {S(l?["movedTo"])}: {S(l?["combinedReviewWhy"])}";
            Same("the review of each combined result", Lines(run.Landings.Select(CombinedKept)), ("the record", Lines(record["landings"]!.AsArray().Select(InRecord))));
            foreach (var l in record["landings"]!.AsArray())
                if (l!["current"]?.GetValue<bool>() == true ? l["wasCalled"] != null : l["label"] != null) wrong.Add($"the record: what {S(l["id"])} is called is given as a label though it isn't the one to take, or as history though it is");
            foreach (var (where, one0) in new[] { ("the page", page["take"]?["landing"]), ("the lead's tool", view["landing"]) })
                if (one0 != null && run.Landings.FirstOrDefault(l => l.Id == S(one0["id"])) is { } its) Same("the review of the latest combined result", CombinedKept(its), (where, Combined(one0)));
            Same("whether a review of the combined result can be asked for", page["take"]?["reviewCombined"]?.ToJsonString(), ("the lead's tool", view["reviewCombined"]?.ToJsonString()));
            Same("whether a review of the combined result can be asked for", over && page["take"] != null ? EngineeringBoard.ReviewCombined(run, Runs.Sight(run.RunId))?.ToJsonString() : null, ("the page", page["take"]?["reviewCombined"]?.ToJsonString()));
            // A demonstration says it is one everywhere, in the same words; a run that isn't says it nowhere.
            Same("that it is a demonstration", run.Demo, ("the page", S(page["demo"])), ("the lead's tool", S(view["demo"])), ("the record", S(record["demo"])));
            if (run.Demo != null && !(text.Contains(run.Demo) && details.Contains(run.Demo))) wrong.Add("that it is a demonstration: not said in the record's text or the Run panel");
            if (run.Demo == null && (text.Contains("A demonstration") || details.Contains("A demonstration"))) wrong.Add("that it is a demonstration: said of a run that isn't one");
            // What stands between the result and its being verified and offered, each with why and the one thing to do: the same list
            // everywhere, each in words in the record's text, and none that names an action for something that isn't so.
            var blocks = RepositoryProfiles.Blocks(run, Runs.Sight(run.RunId));
            Same("what stands in the way", blocks.ToJsonString(), ("the page", page["blocks"]?.ToJsonString()), ("the lead's tool", view["blocks"]?.ToJsonString()), ("the record", record["blocks"]?.ToJsonString()));
            foreach (var line in RepositoryProfiles.Lines(blocks)) if (!text.Contains("- " + line + "\n")) wrong.Add("what stands in the way: the record's text doesn't say: " + line);
            if (blocks.Any(b => S(b!["action"]!["id"]) == RepositoryProfiles.ReviewBranchResult) != (over && page["take"]?["reviewCombined"] != null && page["take"]!["withheld"] == null && run.Landings[^1].Reviewed != true))
                wrong.Add("what stands in the way: a review of what would land is offered where there is none to ask for, or isn't where there is");
            if (decision.Label == ResultLabel.Verified && blocks.Any(b => b!["stops"]!.GetValue<bool>() && S(b["action"]!["id"]) is not (RepositoryProfiles.CheckAgainstBranch or RepositoryProfiles.InspectMissingCase)))
                wrong.Add("what stands in the way: something is said to stop a result that is verified");

            // The same for the checks as they were tried before the work came in, which the lead isn't shown.
            foreach (var (p, i) in (run.Preflight?.Checks ?? []).Select((p, i) => (p, i)))
            {
                var tries = p.Probes ?? [];
                Same("tries with a file broken, before the work came in", Lines(tries.Select(t => $"{t.Number}/{tries.Count} {t.File} in {t.Commit}: {t.Outcome}, log {Digest(t.LogRef)}")), ("the record", Tries(record["beforeTheWorkGoes"]![i], "output")));
                foreach (var t in tries.Where(t => t.LogRef != null && !logs.Contains(t.LogRef))) wrong.Add($"tries with a file broken, before the work came in: the log of try {t.Number} isn't among those the page says can be read");
            }
            Same("what the checks came to before the work came in", Lines(page["preflight"]!.AsArray().Select(p => S(p!["text"])!)), ("the record", Lines(record["beforeTheWork"]!.AsArray().Select(p => S(p!["found"])!))));
            foreach (var found in page["preflight"]!.AsArray().Select(p => S(p!["text"])!))
            {
                if (!text.Contains(found + "\n")) wrong.Add("what the checks came to before the work came in: the record's text doesn't say: " + found);
                if (!details.Contains(found)) wrong.Add("what the checks came to before the work came in: the Run panel doesn't say: " + found);
            }

            // The result: the commit, and the files the checks ran on.
            var candidate = run.CandidateTask() is { Status: WorkStatus.Accepted } built ? built.OutputCommit : null;
            Same("candidate", run.CandidateTask()?.OutputCommit, ("the page", S(page["candidate"])));
            Same("result", over ? candidate : null, ("the decision", decision.Commit), ("the record", S(record["result"]?["commit"])));
            if (!over && page["take"] != null) wrong.Add("the page offers something to take from a run that isn't over");
            if (!over && (view["landing"] != null || view["landingWithheld"] != null)) wrong.Add("the lead's tool speaks of taking a result from a run that isn't over");

            // What is offered to take it with: one command or none, the same everywhere, and never one the run itself doesn't hold as current.
            var (last, sight) = (run.Landings.LastOrDefault(), Runs.Sight(run.RunId));
            // Nor one for a result, or for something that would land, that the examples the person gave don't hold on as
            // they are now, unless the person accepted the result as it is with exactly that shown to them (worked out
            // here from what the run keeps: the examples, what applying them came to, and what the exception was given for).
            var excepted = run.Tasks.FirstOrDefault(t => t.Kind == TaskKind.Verification) is { Exception: not null } checksTask ? checksTask : null;
            var failing = EngineeringBehaviour.Current(run) is { } held0
                && ((EngineeringBehaviour.Result(run)?.State == OriginState.Contradicted
                        && (excepted == null || (excepted.ExceptionFor?.Examples is { } acceptedFor ? acceptedFor != $"v{held0.Version}:{held0.Identity}:{OriginState.Contradicted}" : run.Acceptance.Count > 1)))
                    || (last is { Behaviour: OriginState.Contradicted, Commit: not null } && last.Commit != last.Result));
            // Nor one while those examples, as they are now, are still owed to a commit that what would be taken is shown
            // by: what would land, and for anything but a new feature the commit the run started from. Owed: the last go
            // at applying them to it never got to its files, or they were never applied to it nor to its files (worked
            // out here from what is kept of applying them, whatever is said of what they show).
            bool Owed(AcceptanceSet set, string commit, string? tree) => run.Behaviour.LastOrDefault(e => e.Version == set.Version && e.Identity == set.Identity && e.Commit == commit) is { } go
                ? go.Outcome == BehaviourOutcome.Broken && go.Tree.Length == 0
                : tree == null || !run.Behaviour.Any(e => e.Version == set.Version && e.Identity == set.Identity && e.Tree == tree);
            if (EngineeringBehaviour.Current(run) is { } owing && last is { Takeable: true, Commit: { } wouldLand, Tree: not null } && wouldLand != last.Result)
                failing |= Owed(owing, wouldLand, last.Tree) || (owing.Kind != AcceptanceKind.Feature && Owed(owing, owing.BaseCommit, null));
            var kept = !failing && last is { State: EngineeringLanding.Done, Takeable: true } && sight.Current == last.Id && sight.Unoffered == null && !sight.Preparing && sight.Held == null ? EngineeringBoard.Take(last.Commit!) : null;
            Same("the command of the check against the branch", landing, ("the run", kept), ("the page", S(page["take"]?["landing"]?["command"])), ("the lead's tool", S(view["landing"]?["command"])),
                ("the record", record["landings"]!.AsArray().Where(l => l!["current"]!.GetValue<bool>()).Select(l => S(l!["take"])).SingleOrDefault()));
            if (record["landings"]!.AsArray().Count(l => l!["take"] != null) > (landing == null ? 0 : 1)) wrong.Add("the record gives a command for more than the one check against the branch that is current");
            if (landing != null && !text.Contains(landing)) wrong.Add("the record's text doesn't give the command that is current: " + landing);
            // Each check against the branch, for itself: where it stands, what it came to, its note, and what the reviews
            // say of what it would land. The record has every one; the page and the lead's tool have every one too once
            // there is a result to take (the latest for this result last), and none before.
            static string Go(string? id, string? state, string? outcome, string? commit, string? note, string? reviews) => $"{id} {state} {outcome} {commit}: {note} Reviews: {reviews}";
            static string Goes(JsonNode? latest, JsonNode? earlier) => Lines((earlier?.AsArray() ?? []).Append(latest).OfType<JsonNode>().Select(l => Go(S(l["id"]), S(l["state"]), S(l["outcome"]), S(l["commit"]), S(l["note"]), S(l["reviewsText"]))));
            string Kept(EngineeringLanding l) => Go(l.Id, l.Stands, l.Outcome, l.Commit, l.Note, EngineeringBoard.LandingReviews(l));
            Same("each check against the branch", Lines(run.Landings.Select(Kept)), ("the record", Lines(record["landings"]!.AsArray().Select(l => Go(S(l!["id"]), S(l["state"]), S(l["outcome"]), S(l["commit"]), S(l["note"]), S(l["reviewScope"]))))));
            var offer = EngineeringBoard.Offer(run, sight);
            Same("each check against the branch", offer == null ? "" : Lines(run.Landings.Where(l => l != offer.Latest).Concat(offer.Latest is { } latest ? [latest] : []).Select(Kept)),
                ("the page", Goes(page["take"]?["landing"], page["take"]?["earlier"])), ("the lead's tool", Goes(view["landing"], view["earlierLandings"])));
            foreach (var l in run.Landings)
            {
                if (l.Note is { Length: > 0 } note && (!text.Contains($"**{l.Outcome}**") || !text.Contains(note + "\n"))) wrong.Add($"each check against the branch: the record's text doesn't give what {l.Id} came to ({l.Outcome}) with its note");
                if (EngineeringBoard.LandingReviews(l) is { } scope && !text.Contains($"  - Reviews: {scope}.\n")) wrong.Add($"each check against the branch: the record's text doesn't say of {l.Id} that {scope}");
            }
            // The panel tells the latest one, once it is over: its note, and what the reviews say of what would land.
            if (page["take"] != null && offer?.Latest is { Stands: not EngineeringLanding.Pending } told)
            {
                if (!details.Contains(told.Note ?? "")) wrong.Add("each check against the branch: the Run panel doesn't give the latest one's note");
                if (EngineeringBoard.LandingReviews(told) is { } scope && !details.Contains($"Reviews of what would land: {scope}.")) wrong.Add("each check against the branch: the Run panel doesn't say of the latest one that " + scope);
            }
            var held = S(page["take"]?["withheld"]);
            Same("why nothing is offered", held, ("the lead's tool", S(view["landingWithheld"])), ("the record", S(record["result"]?["takeWithheld"])));
            if (withheld == null ? held != null : held?.Contains(withheld) != true) wrong.Add($"why nothing is offered: {held ?? "(nothing)"}, expected {(withheld == null ? "(nothing)" : "\"" + withheld + "\" in it")}");
            if (withheld != null && kept != null) wrong.Add("the run holds a check against the branch as current while nothing is to be offered");
            // The one command there is to run, the same in every place: the result's own (a merge that can only fast-forward to
            // the result itself) only while the result has never been checked against the branch, what the current check came
            // to after that, and none when anything is withheld.
            var one = over && candidate != null && held == null ? kept ?? (last == null ? EngineeringBoard.Take(candidate) : null) : null;
            Same("the one command to take the result with", one, ("the page", S(page["take"]?["command"])), ("the lead's tool", S(view["take"]?["command"])), ("the record", S(record["result"]?["take"])));
            if (over && candidate != null && held == null && one == null) wrong.Add("nothing is offered to take, and no reason is given");
            foreach (var (where, all) in new[] { ("the page", page.ToJsonString()), ("the Run panel", panel.ToJsonString()), ("the lead's tool", view.ToJsonString()), ("the record", record.ToJsonString()), ("the record's text", text) })
            {
                var given = System.Text.RegularExpressions.Regex.Matches(all, "git merge --ff-only [0-9a-f]{40}").Select(m => m.Value).Distinct().ToList();
                if (!given.SequenceEqual(one == null ? [] : new[] { one })) wrong.Add($"commands: {where} gives {(given.Count == 0 ? "none" : string.Join(" and ", given))}, expected {one ?? "none"}");
            }
            if (held != null && over && !S(view["next"])!.Contains("Give them no command to take it with for now: " + held)) wrong.Add("the lead isn't told to pass on no command while nothing is offered");

            // The mode, how many writers may work now and why: what the run last said (the one rule's sentence), the same
            // in every place, with each time it changed; and in words in the Run panel and the record's text.
            var mode = EngineeringBoard.Mode(run);
            Same("the mode", mode.ToJsonString(), ("the page", page["mode"]?.ToJsonString()), ("the lead's tool", view["mode"]?.ToJsonString()), ("the record", record["mode"]?.ToJsonString()));
            Same("the mode: which, how many may write now, and why", run.ModeChoices.LastOrDefault() is { } may ? $"{RunMode.Of(run.Limits.Mode)} {may.Writers}: {may.Reason}" : null,
                ("the page", $"{S(page["mode"]?["mode"])} {page["mode"]?["writersNow"]}: {S(page["mode"]?["reason"])}"));
            Same("the mode: each time it changed", Lines(run.ModeChoices.Select(c => $"{c.Writers}: {c.Reason}")), ("the record", Lines(record["mode"]!["changes"]!.AsArray().Select(c => $"{c!["writers"]}: {S(c["reason"])}"))));
            if (!details.Contains("\n- " + S(mode["reason"]))) wrong.Add("the mode: the Run panel doesn't say: " + S(mode["reason"]));
            if (!text.Contains($"Mode: {RunMode.Name(run.Limits.Mode)}. {S(mode["reason"])}")) wrong.Add("the mode: the record's text doesn't say: " + S(mode["reason"]));

            // The budget: what was chosen, what is counted against it and what can't be, whether it is reached, and what
            // was in hand then with the commit each is kept as. From the run alone, the same in every place; in words in
            // the Run panel and the record's text; and a run at its budget is never shown as failed or as passed for it.
            var budget = RunBudget.Json(run);
            Same("the budget", budget?.ToJsonString(), ("the page", page["budget"]?.ToJsonString()), ("the lead's tool", view["budget"]?.ToJsonString()), ("the record", record["budget"]?.ToJsonString()));
            if (RunBudget.Text(run) is { } budgetSaid)
            {
                if (!details.Contains("**Budget**\n\n" + (budgetSaid.Length > 3000 ? budgetSaid[..2999] : budgetSaid))) wrong.Add("the budget: the Run panel doesn't say: " + budgetSaid);
                if (!text.Contains("## Budget\n\n" + budgetSaid + "\n")) wrong.Add("the budget: the record's text doesn't say: " + budgetSaid);
            }
            if (RunBudget.Stopped(run) is { } atBudget)
            {
                Same("the budget stop: which, and what is kept", $"{atBudget.Id} {atBudget.Kind}: " + Lines(atBudget.Recoverable.Select(k => $"{k.TaskId} {k.Commit} {k.Ref}")),
                    ("the page", $"{S(page["budget"]!["stop"]!["id"])} {S(page["budget"]!["stop"]!["kind"])}: " + Lines(page["budget"]!["stop"]!["recoverable"]!.AsArray().Select(k => $"{S(k!["task"])} {S(k["commit"])} {S(k["ref"])}"))));
                if (!RunStatus.Over(decision.Status) && !page["needsYou"]!.GetValue<bool>()) wrong.Add("the budget stop: the page doesn't say the run waits for the person");
                if (!RunStatus.Over(decision.Status) && decision.Label != ResultLabel.None) wrong.Add($"the budget stop: the result is called {decision.Label}");
            }
            Same("the reserve", $"{run.ModeChoices.LastOrDefault()?.Reserve ?? 0}", ("the page's mode", $"{page["mode"]!["reserve"]}"), ("the page's concurrency", $"{page["concurrency"]!["reserve"]}"), ("the lead's tool", $"{view["mode"]!["reserve"]}"), ("the record", $"{record["mode"]!["reserve"]}"));

            // What each session was started with: what its role required, what was asked and given, a guard that is
            // missing and a fallback to another AI, from the goes themselves; the same list in every place, each in words
            // in the Run panel and the record's text, and on the review it concerns.
            var launched = run.Attempts.Where(a => a.Launch is { } l && (l.Required == RoleNeed.ReadOnly || l.Missing || l.FallbackTo != null)).ToList();
            Same("what each session was started with", Lines(launched.Select(a => $"{a.AttemptId} required {a.Launch!.Required} {a.Launch.Provider} asked {a.Launch.Asked} given {a.Launch.Given} missing {a.Launch.Missing} fallback {a.Launch.FallbackFrom}>{a.Launch.FallbackTo}: {a.Launch.FallbackWhy}")),
                [.. new (string, JsonNode?)[] { ("the page", page["launches"]), ("the lead's tool", view["launches"]), ("the record", record["launches"]) }.Select(x => (x.Item1, Lines((x.Item2?.AsArray() ?? []).Select(l =>
                    $"{S(l!["attempt"])} required {S(l["required"])} {S(l["provider"])} asked {S(l["asked"])} given {S(l["given"])} missing {l["missing"]!.GetValue<bool>()} fallback {S(l["fallback"]?["from"])}>{S(l["fallback"]?["to"])}: {S(l["fallback"]?["why"])}"))))]);
            foreach (var a in launched)
            {
                var said = EngineeringBoard.LaunchText(run, a);
                if (!details.Contains("\n- " + (said.Length > 1200 ? said[..1199] : said))) wrong.Add("what each session was started with: the Run panel doesn't say: " + said);
                if (!text.Contains("\n- " + said + "\n")) wrong.Add("what each session was started with: the record's text doesn't say: " + said);
            }
            foreach (var t in reviewTasks.Where(t => run.Attempt(t.CurrentAttemptId)?.Launch != null))
            {
                var l = run.Attempt(t.CurrentAttemptId)!.Launch!;
                string? In(JsonNode? d) => d!["review"]!.AsArray().Single(x => S(x!["task"]) == t.Id) is { } r ? $"{r["guardMissing"]!.GetValue<bool>()} {S(r["launch"]?["fallback"]?["text"])}" : null;
                var taskRow = page["tasks"]!.AsArray().Single(x => S(x!["id"]) == t.Id)!;
                var keptReview = record["reviews"]!.AsArray()[reviewTasks.IndexOf(t)]!;
                Same($"the review {t.Id}: guard missing, and any fallback", $"{l.Missing} {l.FallbackText}",
                    ("the page's task", $"{taskRow["guardMissing"]!.GetValue<bool>()} {S(taskRow["fallback"])}"), ("the page's decision", In(page["decision"])), ("the lead's tool", In(view["decision"])),
                    ("the record", $"{keptReview["requiredGuardMissing"]!.GetValue<bool>()} {S(keptReview["fallback"])}"));
            }

            Assert.True(wrong.Count == 0, $"After {step}, what the run is and what is shown of it disagree:\n- " + string.Join("\n- ", wrong));
            return shown;
        }

        public async ValueTask DisposeAsync()
        {
            (Kept, Examples) = (null, null);
            foreach (var barrier in barriers) barrier.Open();
            await UntilAsync(() => Dispatch.Idle, "the run to come to rest");
            await Coordinator.DisposeAsync();
            foreach (var worktree in Directory.EnumerateDirectories(Path.GetDirectoryName(Repo.Root)!, Path.GetFileName(Repo.Root) + "-eng-*"))
                try { FileSystemFixtures.DeleteTree(worktree); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Repo.Dispose();
            Data.Dispose();
        }
    }

    private static void Offers(Shown shown, string command) => Assert.All(shown.All, t => Assert.Contains(command, t));
    private static void DoesntOffer(Shown shown, string command) => Assert.All(shown.All, t => Assert.DoesNotContain(command, t));

    // ---------------------------------------------------------------- everything going wrong, in turn

    [Fact]
    public async Task One_run_through_a_lost_reply_a_late_write_a_hidden_failure_a_repair_a_stale_approval_a_moved_branch_and_a_failed_save_is_shown_the_same_everywhere()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(bWrites: "b.flag");
        await b.AgreeAsync("the plan", RunStatus.Active);

        // To begin with, a is done and handed in: its worker is free, with its session, and c (which builds on a) is there to take.
        var first = b.Attempt("a");
        File.WriteAllText(Path.Combine(first.Worktree!, "lib.py"), "x = 2\n");
        File.WriteAllText(Path.Combine(first.Worktree!, "a.flag"), "on\n");
        var pieceA = await b.HandInAsync(b.Task("a"), "hand-a");
        await b.UntilAsync(() => b.Task("c").Status == WorkStatus.Ready && b.Dispatch.Idle, "c to be ready to take");

        // ---- a. A claim whose reply is lost, and which is sent again.
        var free = first.SessionId!;
        var ready = Assert.Single((await b.OkAsync(free, "engineering_status", new { }))["ready"]!.AsArray())!;
        Assert.Equal(b.Task("c").Id, ready["taskId"]!.GetValue<string>());
        var claim = new { requestId = "claim-c", taskId = ready["taskId"]!.GetValue<string>(), expectedTaskVersion = ready["taskVersion"]!.GetValue<int>() };
        var taken = await b.OkAsync(free, "engineering_claim", claim);   // the worker never sees this answer
        await b.UntilAsync(() => b.Attempt("c") is { SessionId: not null, Worktree: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "c to be under way in its worker's session");
        var claimed = b.Attempt("c");
        var (version, launches) = (b.Run.Version, b.Run.Operations.Count(o => o.Kind == EngineeringOperation.Launch && o.AttemptId == claimed.AttemptId));
        // Sent again, it is answered as before, and nothing is claimed, given out or started a second time.
        Assert.Equal(taken.ToJsonString(), (await b.OkAsync(free, "engineering_claim", claim)).ToJsonString());
        Assert.Equal((claimed.AttemptId, free), (taken["attemptId"]!.GetValue<string>(), claimed.SessionId));
        Assert.Equal((version, claimed.AttemptId, 1), (b.Run.Version, b.Attempt("c").AttemptId, launches));
        Assert.Single(b.Run.Attempts, x => x.TaskId == b.Task("c").Id);
        Assert.Equal(launches, b.Run.Operations.Count(o => o.Kind == EngineeringOperation.Launch && o.AttemptId == claimed.AttemptId));
        var afterClaim = await b.AgreeAsync("a (the claim sent twice)", RunStatus.Active);
        Assert.Equal(version, afterClaim.Run.Version);

        // ---- b. A hand-in that is frozen, written to since, and then confirmed with its token.
        File.WriteAllText(Path.Combine(claimed.Worktree!, "c.txt"), "2\n");
        var kept = b.Kept = b.Barrier();
        var noted = await b.OkAsync(free, "engineering_submit", Bench.HandIn(claimed, "hand-c", wait: 0));
        await kept.ReachedAsync();   // the folder has been read and its commit made; the run hasn't been told yet
        Assert.Equal((false, "capturePending"), (noted["recorded"]!.GetValue<bool>(), noted["state"]!.GetValue<string>()));
        File.WriteAllText(Path.Combine(claimed.Worktree!, "late.txt"), "written after the folder was frozen\n");   // a file the task may change: only when it was written keeps it out
        File.WriteAllText(Path.Combine(claimed.Worktree!, "c.txt"), "9\n");
        b.Kept = null;
        kept.Open();
        var receipt = await b.OkAsync(free, "engineering_submit", Bench.HandIn(claimed, "hand-c", wait: 50));
        Assert.Equal((false, "frozen"), (receipt["recorded"]!.GetValue<bool>(), receipt["state"]!.GetValue<string>()));
        var frozen = receipt["frozenCommit"]!.GetValue<string>();
        // Retained: the run keeps that commit, and the receipt names it and its tree. Nothing is the task's result yet.
        Assert.Equal((b.Pinned(claimed.AttemptId), b.TreeOf(frozen)), (frozen, receipt["frozenTree"]!.GetValue<string>()));
        Assert.Equal(["c.txt"], receipt["changed"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.Null(b.Task("c").OutputCommit);
        var whileFrozen = await b.AgreeAsync("b (frozen, not confirmed)", RunStatus.Active);
        Assert.Equal("frozen", whileFrozen.Page["tasks"]!.AsArray().Single(t => t!["id"]!.GetValue<string>() == b.Task("c").Id)!["handIn"]!.GetValue<string>());
        Assert.Contains("frozen as commit " + frozen, whileFrozen.View["tasks"]!.AsArray().Single(t => t!["id"]!.GetValue<string>() == b.Task("c").Id)!["handIn"]!.GetValue<string>());
        // Confirmed with its token, the result is that commit and tree: the later write is named, and is not in it.
        var done = await b.OkAsync(free, "engineering_submit", Bench.Confirm(claimed, "hand-c", receipt["captureToken"]!.GetValue<string>()));
        Assert.Equal((true, frozen, b.TreeOf(frozen)), (done["recorded"]!.GetValue<bool>(), done["outputCommit"]!.GetValue<string>(), done["outputTree"]!.GetValue<string>()));
        Assert.Equal(["c.txt", "late.txt"], done["writtenSinceFrozen"]!.AsArray().Select(f => f!.GetValue<string>()));
        Assert.DoesNotContain("late.txt", b.Files(frozen));
        Assert.Equal("2", b.Show(frozen, "c.txt"));
        Assert.Equal((WorkStatus.Accepted, frozen), (b.Task("c").Status, b.Task("c").OutputCommit));
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        await b.AgreeAsync("b (confirmed)", RunStatus.Active);

        // ---- c. The last piece comes in; the check's report lists a failed test, and its command ends with 0.
        var second = b.Attempt("b");
        File.WriteAllText(Path.Combine(second.Worktree!, "b.flag"), "on\n");
        var pieceB = await b.HandInAsync(b.Task("b"), "hand-b");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Failed && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to fail and the reviewer to start");
        var candidateA = b.Kind(TaskKind.Integration).OutputCommit!;
        var failure = Assert.Single(b.Run.Evidence);
        Assert.True(failure.Outcome == CheckOutcome.Failed, failure.Note);
        Assert.Equal((candidateA, 0, StepOutcome.Failed), (failure.CandidateCommit, failure.Steps![0].ExitCode, failure.Steps[0].Outcome));
        Assert.Contains("ended with exit code 0", failure.Steps[0].Conflict);
        Assert.Contains("its report lists a test that failed", failure.Note);
        var failing = await b.AgreeAsync("c (the checks failed, the review under way)", RunStatus.Verifying);
        Assert.Equal((CheckFact.Failed, ResultLabel.None, ReviewFact.Pending), (failing.Decision.Checks, failing.Decision.Label, failing.Decision.Reviews));
        // A clean review doesn't outvote it: the run waits for the person, with the failure to decide on.
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        var failed = await b.AgreeAsync("c (the checks failed, the review clean)", RunStatus.NeedsDecision);
        Assert.Equal((CheckFact.Failed, ResultLabel.None, ReviewFact.Clean, "No result yet"), (failed.Decision.Checks, failed.Decision.Label, failed.Decision.Reviews, failed.Decision.Text));
        Assert.Equal((true, true), (failed.Page["needsYou"]!.GetValue<bool>(), failed.Page["canFix"]!.GetValue<bool>()));
        Assert.Null(failed.Page["take"]);
        var checks = b.Kind(TaskKind.Verification);
        // The person begins to write an approval of this failure, and doesn't send it.
        var draftedFor = failed.Seen(checks);
        Assert.Equal(candidateA, draftedFor["candidate"]!.GetValue<string>());

        // ---- d. Instead they have it mended: the repair is asked for on that failure, and the pieces keep their commits.
        string[] Pieces() => [.. new[] { "a", "b", "c" }.Select(k => $"{k} {b.Task(k).Status} {b.Task(k).OutputCommit} {b.Task(k).CurrentAttemptId} {b.Run.Attempts.Count(x => x.TaskId == b.Task(k).Id)}")];
        var before = Pieces();
        Assert.Equal([$"a accepted {pieceA} {first.AttemptId} 1", $"b accepted {pieceB} {second.AttemptId} 1", $"c accepted {frozen} {claimed.AttemptId} 1"], before);
        var asked = await b.Coordinator.SendAsync(b.Decision("fix", checks, draftedFor));
        Assert.True(asked.Ok, asked.Code + ": " + asked.Message);
        var fix = b.Kind(TaskKind.Fix);
        Assert.Equal(asked.TaskId, fix.Id);
        var mender = second.SessionId!;
        await b.UntilAsync(() => b.Kind(TaskKind.Fix).Status == WorkStatus.Ready && b.Dispatch.Idle, "the repair to be there to take");
        var open = Assert.Single((await b.OkAsync(mender, "engineering_status", new { }))["ready"]!.AsArray())!;
        Assert.Equal(fix.Id, open["taskId"]!.GetValue<string>());
        await b.OkAsync(mender, "engineering_claim", new { requestId = "claim-fix", taskId = fix.Id, expectedTaskVersion = open["taskVersion"]!.GetValue<int>() });
        await b.UntilAsync(() => b.Attempt(b.Kind(TaskKind.Fix)) is { SessionId: not null, Worktree: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the repair to be under way");
        var mending = b.Attempt(b.Kind(TaskKind.Fix));
        Assert.Equal((candidateA, mender), (mending.StartCommit, mending.SessionId));   // from the result as it is, by one worker
        await b.AgreeAsync("d (the repair under way)", RunStatus.Verifying);
        File.Delete(Path.Combine(mending.Worktree!, "b.flag"));
        var candidateB = await b.HandInAsync(b.Kind(TaskKind.Fix), "hand-fix");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } again && again.StartCommit == candidateB && b.Dispatch.Idle,
            "the checks to pass on the mended result and its review to start");
        Assert.Equal(before, Pieces());   // nobody else's work was done again, and no commit of theirs replaced
        Assert.NotEqual(candidateA, candidateB);
        Assert.Equal(candidateA, b.Repo.Git("rev-parse", candidateB + "^").Trim());   // built on the result that failed, not on the pieces again
        Assert.Equal(candidateB, b.Run.CandidateTask()!.OutputCommit);
        Assert.Equal([(candidateA, CheckOutcome.Failed), (candidateB, CheckOutcome.Passed)], b.Run.Evidence.Select(e => (e.CandidateCommit, e.Outcome)));
        // The pass was tried with a file broken on purpose, and that try has its own output: what the comparison of tries is made on.
        Assert.Contains(b.Run.Evidence[^1].Probes ?? [], p => p.LogRef != null);
        var mended = await b.AgreeAsync("d (mended, the checks passed, the review under way)", RunStatus.Verifying);
        Assert.Equal((CheckFact.Passed, TestCoverage.Identities, ReviewFact.Pending, ResultLabel.None), (mended.Decision.Checks, mended.Decision.Coverage, mended.Decision.Reviews, mended.Decision.Label));

        // ---- e. The approval written for the first failure is sent now. It is refused as out of date, and changes nothing.
        var kept2 = b.Run.Version;
        var stale = await b.Coordinator.SendAsync(b.Decision("accept", checks, draftedFor, "The C test is known to fail on Fridays."));
        Assert.Equal((false, EngineeringScheduler.StaleDecision), (stale.Ok, stale.Code));
        Assert.True(AppHost.StaleDecision(stale));   // the window is sent the page again, not an error to click away
        Assert.Equal(candidateB, stale.Current?.Candidate);
        Assert.Equal((kept2, null), (b.Run.Version, b.Kind(TaskKind.Verification).Exception));
        var afterStale = await b.AgreeAsync("e (the stale approval refused)", RunStatus.Verifying);
        Assert.Equal(mended.Decision.ToJson().ToJsonString(), afterStale.Decision.ToJson().ToJsonString());
        Assert.Empty(afterStale.Decision.Exceptions);
        // The reviewer of the mended result finds something; that is decided on as it is shown now, and taken.
        await b.ReviewAsync(EngineeringScheduler.Findings, "review-2");
        var found = await b.AgreeAsync("e (the review found something)", RunStatus.NeedsDecision);
        Assert.Equal((ReviewFact.Findings, ResultLabel.None), (found.Decision.Reviews, found.Decision.Label));
        var review = b.Kind(TaskKind.Review);
        var fresh = await b.Coordinator.SendAsync(b.Decision("accept", review, found.Seen(review), "Nothing reads the flag yet; that is the next change."));
        Assert.True(fresh.Ok, fresh.Code + ": " + fresh.Message);
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var accepted = await b.AgreeAsync("e (the finding accepted as it is)", RunStatus.AcceptedWithException);
        Assert.Equal((ResultLabel.Accepted, CheckFact.Passed, ReviewFact.Waived, candidateB, b.TreeOf(candidateB), "Not verified: accepted as it is"),
            (accepted.Decision.Label, accepted.Decision.Checks, accepted.Decision.Reviews, accepted.Decision.Commit, accepted.Decision.Tree, accepted.Decision.Text));
        var exception = Assert.Single(accepted.Decision.Exceptions);
        Assert.Equal((review.Id, candidateB, "Nothing reads the flag yet; that is the next change."), (exception.TaskId, exception.For?.Candidate, exception.Reason));
        Assert.Null(b.Kind(TaskKind.Verification).Exception);   // the failure that was mended was never accepted

        // ---- f. The person's branch moves before the result is taken.
        b.Repo.Commit(("moved.txt", "1\n"));
        await b.LandAsync();
        var landed = Assert.Single(b.Run.Landings);
        Assert.True(landed.Outcome == LandingOutcome.Passed, landed.Note);
        Assert.Equal((EngineeringLanding.Done, b.Head(), candidateB), (landed.State, landed.Tip, landed.Result));
        // Its own checks, on exactly what would land; and nobody has reviewed the two together, which is said.
        Assert.Equal((CheckFact.Passed, ReviewFact.Pending, false), (landed.Checks, landed.Reviews, landed.Reviewed));
        var landingChecks = Assert.Single(b.Run.Evidence, e => e.AttemptId == "landing:" + landed.Id);
        Assert.Equal((landed.Commit, landed.Tree, CheckOutcome.Passed), (landingChecks.CandidateCommit, landingChecks.TreeId, landingChecks.Outcome));
        Assert.Equal(new[] { b.Head(), candidateB }.Order(), b.Repo.Git("rev-list", "--parents", "-n", "1", landed.Commit!).Trim().Split(' ').Skip(1).Order());   // the branch and the result, combined
        var old = EngineeringBoard.Take(landed.Commit!);
        var moved = await b.AgreeAsync("f (the branch moved, checked against it)", RunStatus.AcceptedWithException, landing: old);
        Offers(moved, old);
        Assert.Equal(accepted.Decision.ToJson().ToJsonString(), moved.Decision.ToJson().ToJsonString());   // the run's own result is called what it was
        Assert.Contains("git rev-parse HEAD", moved.Page["take"]!["landing"]!["confirm"]!.GetValue<string>());
        Assert.Contains("nobody has reviewed them together", landed.Note);

        // ---- g. The branch moves again, and what the next check comes to can't be saved.
        b.Repo.Commit(("moved-again.txt", "1\n"));
        b.Refuse = r => r.Landings.Count == 2 && r.Landings[^1].State != EngineeringLanding.Pending;   // that it began is kept; nothing of how it ended
        await b.LandAsync();
        Assert.Equal((2, EngineeringLanding.Pending), (b.Run.Landings.Count, b.Run.Landings[^1].State));
        var unsaved = await b.AgreeAsync("g (what the check came to couldn't be saved)", RunStatus.AcceptedWithException, withheld: "not enough space on the disk");
        DoesntOffer(unsaved, old);
        Assert.All(unsaved.All, t => Assert.DoesNotContain("git merge --ff-only", t));   // no command at all, the result's own included
        Assert.Equal(accepted.Decision.ToJson().ToJsonString(), unsaved.Decision.ToJson().ToJsonString());

        // LlamaTree starts again, the disk well by now. The go that was begun came to nothing, and nothing is offered, before the branch is looked at again or after.
        b.Refuse = null;
        await b.ReopenAsync();
        var reopened = await b.AgreeAsync("g (opened again)", RunStatus.AcceptedWithException, withheld: "came to nothing");
        DoesntOffer(reopened, old);
        await b.Runs.RevalidateAsync(b.RunId, b.Repo.Root);
        DoesntOffer(await b.AgreeAsync("g (the branch looked at again)", RunStatus.AcceptedWithException, withheld: "came to nothing"), old);

        // Tried again with a save that works, the new check's command is the one to take, and the first is an earlier look with nothing to run.
        await b.LandAsync();
        var last = b.Run.Landings[^1];
        Assert.True(last.Outcome == LandingOutcome.Passed, last.Note);
        Assert.Equal((3, EngineeringLanding.Done, b.Head()), (b.Run.Landings.Count, last.State, last.Tip));
        Assert.NotEqual(landed.Commit, last.Commit);
        var now = await b.AgreeAsync("g (tried again, saved)", RunStatus.AcceptedWithException, landing: EngineeringBoard.Take(last.Commit!));
        Offers(now, EngineeringBoard.Take(last.Commit!));
        DoesntOffer(now, old);
        Assert.Equal(last.Tree, now.Page["take"]!["landing"]!["tree"]!.GetValue<string>());
        Assert.All(now.Page["take"]!["earlier"]!.AsArray(), l => Assert.Equal((false, true, null), (l!["current"]!.GetValue<bool>(), l["historical"]!.GetValue<bool>(), l["command"])));
        Assert.Equal(2, now.Page["take"]!["earlier"]!.AsArray().Count);
        Assert.Equal(accepted.Decision.ToJson().ToJsonString(), now.Decision.ToJson().ToJsonString());

        // Taken with that command, the branch is at the commit and the files that were checked, as the person is told to see for themselves.
        b.Repo.Git("merge", "-q", "--ff-only", last.Commit!);
        Assert.Equal((last.Commit, last.Tree), (b.Head(), b.TreeOf("HEAD")));
        Assert.Equal(("2", "2"), (b.Show("HEAD", "c.txt"), b.Show("HEAD", "lib.py").Replace("x = ", "")));
        Assert.DoesNotContain("b.flag", b.Files("HEAD"));
        Assert.DoesNotContain("late.txt", b.Files("HEAD"));
    }

    // ---------------------------------------------------------------- the same run with nothing going wrong

    [Fact]
    public async Task The_same_run_with_nothing_going_wrong_is_checked_and_reviewed_clean_and_not_verified_on_a_script_and_offers_its_result_the_same_everywhere()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(bWrites: "b.note");
        await b.AgreeAsync("the plan", RunStatus.Active);

        var first = b.Attempt("a");
        File.WriteAllText(Path.Combine(first.Worktree!, "lib.py"), "x = 2\n");
        File.WriteAllText(Path.Combine(first.Worktree!, "a.flag"), "on\n");
        await b.HandInAsync(b.Task("a"), "hand-a");
        await b.UntilAsync(() => b.Task("c").Status == WorkStatus.Ready && b.Dispatch.Idle, "c to be ready to take");

        // Claimed once, and answered.
        var ready = Assert.Single((await b.OkAsync(first.SessionId!, "engineering_status", new { }))["ready"]!.AsArray())!;
        await b.OkAsync(first.SessionId!, "engineering_claim", new { requestId = "claim-c", taskId = ready["taskId"]!.GetValue<string>(), expectedTaskVersion = ready["taskVersion"]!.GetValue<int>() });
        await b.UntilAsync(() => b.Attempt("c") is { SessionId: not null, Worktree: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "c to be under way in its worker's session");
        await b.AgreeAsync("the claim", RunStatus.Active);

        // Handed in with nothing written since: what was frozen is the folder as it is.
        File.WriteAllText(Path.Combine(b.Attempt("c").Worktree!, "c.txt"), "2\n");
        var pieceC = await b.HandInAsync(b.Task("c"), "hand-c");
        Assert.Equal("2", b.Show(pieceC, "c.txt"));
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        await b.AgreeAsync("c handed in", RunStatus.Active);

        // The last piece: the report lists no failure, and the checks pass on the pieces together.
        File.WriteAllText(Path.Combine(b.Attempt("b").Worktree!, "b.note"), "on\n");
        await b.HandInAsync(b.Task("b"), "hand-b");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Attempt(b.Kind(TaskKind.Review)) is { SessionId: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "the checks to pass and the reviewer to start");
        var candidate = b.Kind(TaskKind.Integration).OutputCommit!;
        var passed = Assert.Single(b.Run.Evidence);
        Assert.True(passed.Outcome == CheckOutcome.Passed, passed.Note);
        Assert.Equal((0, StepOutcome.Passed, null), (passed.Steps![0].ExitCode, passed.Steps[0].Outcome, passed.Steps[0].Conflict));
        var checkedNow = await b.AgreeAsync("the checks passed, the review under way", RunStatus.Verifying);
        Assert.Equal((CheckFact.Passed, TestCoverage.Identities, ReviewFact.Pending, ResultLabel.None), (checkedNow.Decision.Checks, checkedNow.Decision.Coverage, checkedNow.Decision.Reviews, checkedNow.Decision.Label));

        // Reviewed clean, with nothing accepted and nothing mended. And not verified: the run's check is a script that
        // copies a report it was given. A file broken in a copy showed that it reads the copy; nothing watched which
        // code its tests loaded. (This asserted "Verified" before: that was the defect. A real load is verified in
        // EngineeringCombinedReviewTests.A_real_dotnet_test_seen_to_load_the_candidates_build_is_verified...)
        await b.ReviewAsync(EngineeringScheduler.Clean, "review-1");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var verified = await b.AgreeAsync("reviewed clean", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, "Checks passed, not verified", candidate, b.TreeOf(candidate)), (verified.Decision.Label, verified.Decision.Text, verified.Decision.Commit, verified.Decision.Tree));
        SeenStrictly.ShortByOriginOnly(verified.Decision);
        // Why is said in every place the result is named, and none of them calls it verified.
        Assert.All(verified.All, t => Assert.Contains("which shows that they read the copy, and not which application code they loaded", t));
        Assert.All(verified.All, t => Assert.DoesNotContain("\"label\":\"verified\"", t));
        Assert.DoesNotContain("**Came to:** Verified", verified.Text);
        Assert.False(verified.Record["verified"]!.GetValue<bool>());
        Assert.Equal(("checks passed, not verified", "Checks passed"), (verified.Page["place"]!.GetValue<string>(), b.Runs.PanelOf(verified.Run)["badge"]!["text"]!.GetValue<string>()));
        Assert.Empty(verified.Decision.Exceptions);
        Assert.DoesNotContain(b.Run.Tasks, t => t.Kind == TaskKind.Fix);
        Assert.Equal(0, b.Run.Interventions);
        // The result's own command, a merge that can only fast-forward, is the one there is while the result has never been
        // checked against the branch: the same in the window, the record and the lead's tool.
        Assert.Equal((EngineeringBoard.Take(candidate), EngineeringBoard.Take(candidate), EngineeringBoard.Take(candidate)),
            (verified.Page["take"]!["command"]!.GetValue<string>(), verified.Record["result"]!["take"]!.GetValue<string>(), verified.View["take"]!["command"]!.GetValue<string>()));
        Assert.Contains(EngineeringBoard.Take(candidate), verified.Text);

        // Checked against the branch, which hasn't moved: the result itself is what lands, called what it was called and no more.
        await b.LandAsync();
        var landed = Assert.Single(b.Run.Landings);
        Assert.Equal((EngineeringLanding.Done, LandingOutcome.AsItIs, candidate, b.Head()), (landed.State, landed.Outcome, landed.Commit, landed.Tip));
        Assert.Equal((CheckFact.Passed, ReviewFact.Clean, true, ResultLabel.ChecksPassed), (landed.Checks, landed.Reviews, landed.Reviewed, landed.Label));
        Assert.Single(b.Run.Evidence);   // nothing was run again for a commit that is the result itself
        var offered = await b.AgreeAsync("checked against the branch", RunStatus.Verified, landing: EngineeringBoard.Take(candidate));
        Offers(offered, EngineeringBoard.Take(candidate));
        Assert.Equal(verified.Decision.ToJson().ToJsonString(), offered.Decision.ToJson().ToJsonString());
        Assert.Empty(offered.Page["take"]!["earlier"]!.AsArray());

        // Taken, the branch holds the commit and the files that were checked. Asked again, it is said to be there already, and nothing is offered twice.
        b.Repo.Git("merge", "-q", "--ff-only", candidate);
        Assert.Equal((candidate, verified.Decision.Tree), (b.Head(), b.TreeOf("HEAD")));
        await b.LandAsync();
        var there = b.Run.Landings[^1];
        Assert.Equal((2, EngineeringLanding.Done, LandingOutcome.Taken, false), (b.Run.Landings.Count, there.State, there.Outcome, there.Takeable));
        var after = await b.AgreeAsync("taken, and asked again", RunStatus.Verified, withheld: "already holds the result");
        Assert.All(after.All, t => Assert.DoesNotContain("git merge --ff-only", t));   // the result's own command included: there is nothing left to take
        Assert.True(after.Page["take"]!["landing"]!["contained"]!.GetValue<bool>());
        Assert.Null(after.Page["take"]!["landing"]!["command"]);
    }

    // ---------------------------------------------------------------- the lost reply, asked for again after a restart

    [Fact]
    public async Task A_claim_whose_reply_was_lost_is_answered_as_before_after_LlamaTree_starts_again()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(bWrites: "b.note");
        var first = b.Attempt("a");
        File.WriteAllText(Path.Combine(first.Worktree!, "lib.py"), "x = 2\n");
        File.WriteAllText(Path.Combine(first.Worktree!, "a.flag"), "on\n");
        await b.HandInAsync(b.Task("a"), "hand-a");
        await b.UntilAsync(() => b.Task("c").Status == WorkStatus.Ready && b.Dispatch.Idle, "c to be ready to take");

        var free = first.SessionId!;
        var ready = Assert.Single((await b.OkAsync(free, "engineering_status", new { }))["ready"]!.AsArray())!;
        var claim = new { requestId = "claim-c", taskId = ready["taskId"]!.GetValue<string>(), expectedTaskVersion = ready["taskVersion"]!.GetValue<int>() };
        var taken = await b.OkAsync(free, "engineering_claim", claim);   // the worker never sees this answer
        await b.UntilAsync(() => b.Attempt("c") is { SessionId: not null, Worktree: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "c to be under way in its worker's session");
        var claimed = b.Attempt("c");
        var launches = b.Run.Operations.Count(o => o.Kind == EngineeringOperation.Launch && o.AttemptId == claimed.AttemptId);
        Assert.Equal((claimed.AttemptId, 1), (taken["attemptId"]!.GetValue<string>(), launches));

        // LlamaTree closes and starts again: the run is the one that was saved, and the same claim, sent again under the
        // same request id, is answered from it word for word. Nothing is claimed, given out or started a second time.
        await b.ReopenAsync();
        Assert.Equal(taken.ToJsonString(), (await b.OkAsync(free, "engineering_claim", claim)).ToJsonString());
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        Assert.Equal((claimed.AttemptId, free), (b.Attempt("c").AttemptId, b.Attempt("c").SessionId));
        Assert.Single(b.Run.Attempts, x => x.TaskId == b.Task("c").Id);
        Assert.Equal(launches, b.Run.Operations.Count(o => o.Kind == EngineeringOperation.Launch && o.AttemptId == claimed.AttemptId));
        // Beside it: the same task claimed under another request id is not answered as the first was. It is refused, the task being taken.
        var (refused, why) = await b.CallAsync(free, "engineering_claim", new { requestId = "claim-c-again", claim.taskId, claim.expectedTaskVersion });
        Assert.True(refused, why);
        Assert.Single(b.Run.Attempts, x => x.TaskId == b.Task("c").Id);
        // And the run as it was read back is shown the same in every place.
        await b.AgreeAsync("the claim sent again after LlamaTree started again", EngineeringScheduler.Status(b.Run));
    }

    // ---------------------------------------------------------------- the same run with nobody asked to review

    [Fact]
    public async Task The_same_run_with_nobody_asked_to_review_ends_checks_passed_no_review_requested_everywhere_and_is_never_called_verified()
    {
        await using var b = await Bench.StartAsync(reviewer: false);
        await b.PlanAsync(bWrites: "b.note");
        await b.AgreeAsync("the plan", RunStatus.Active);

        var first = b.Attempt("a");
        File.WriteAllText(Path.Combine(first.Worktree!, "lib.py"), "x = 2\n");
        File.WriteAllText(Path.Combine(first.Worktree!, "a.flag"), "on\n");
        await b.HandInAsync(b.Task("a"), "hand-a");
        await b.UntilAsync(() => b.Task("c").Status == WorkStatus.Ready && b.Dispatch.Idle, "c to be ready to take");
        var ready = Assert.Single((await b.OkAsync(first.SessionId!, "engineering_status", new { }))["ready"]!.AsArray())!;
        await b.OkAsync(first.SessionId!, "engineering_claim", new { requestId = "claim-c", taskId = ready["taskId"]!.GetValue<string>(), expectedTaskVersion = ready["taskVersion"]!.GetValue<int>() });
        await b.UntilAsync(() => b.Attempt("c") is { SessionId: not null, Worktree: not null, Status: AttemptStatus.Running } && b.Dispatch.Idle, "c to be under way in its worker's session");
        File.WriteAllText(Path.Combine(b.Attempt("c").Worktree!, "c.txt"), "2\n");
        await b.HandInAsync(b.Task("c"), "hand-c");
        await b.UntilAsync(() => b.Dispatch.Idle, "the run to come to rest");
        var under = await b.AgreeAsync("c handed in", RunStatus.Active);
        Assert.Equal((ResultLabel.None, ReviewFact.NotRequested, "No result yet"), (under.Decision.Label, under.Decision.Reviews, under.Decision.Text));

        // The last piece: the checks pass on the pieces together, and with nobody to review the run is over.
        File.WriteAllText(Path.Combine(b.Attempt("b").Worktree!, "b.note"), "on\n");
        await b.HandInAsync(b.Task("b"), "hand-b");
        await b.UntilAsync(() => b.Kind(TaskKind.Verification).Status == WorkStatus.Accepted && b.Dispatch.Idle, "the checks to pass");
        var candidate = b.Kind(TaskKind.Integration).OutputCommit!;
        Assert.DoesNotContain(b.Run.Tasks, t => t.Kind == TaskKind.Review);
        var passed = Assert.Single(b.Run.Evidence);
        Assert.True(passed.Outcome == CheckOutcome.Passed, passed.Note);
        Assert.Contains(passed.Probes ?? [], p => p.LogRef != null);

        // Over, and called what it is in every place: the checks passed, by name, and no review was requested. The run's
        // state is "verified" (it is over with a result); nothing shown to anyone calls the result that.
        var done = await b.AgreeAsync("the checks passed, nobody to review", RunStatus.Verified);
        Assert.Equal((ResultLabel.ChecksPassed, CheckFact.Passed, TestCoverage.Identities, ReviewFact.NotRequested, "Checks passed. No review requested", "none requested"),
            (done.Decision.Label, done.Decision.Checks, done.Decision.Coverage, done.Decision.Reviews, done.Decision.Text, done.Decision.ReviewsText));
        Assert.Equal((candidate, b.TreeOf(candidate)), (done.Decision.Commit, done.Decision.Tree));
        Assert.Empty(done.Decision.Review);
        Assert.Empty(done.Decision.Exceptions);
        Assert.Contains(done.Decision.Notes, n => n.StartsWith("No review requested: nobody but its writers has read the result."));
        var panel = b.Runs.PanelOf(done.Run);
        Assert.Equal(("checks passed, no review requested", "Engineering run · checks passed, no review requested", "Checks passed", "info"),
            (done.Page["place"]!.GetValue<string>(), panel["subtitle"]!.GetValue<string>(), panel["badge"]!["text"]!.GetValue<string>(), panel["badge"]!["tone"]!.GetValue<string>()));
        Assert.Contains("**The result**\n\nChecks passed. No review requested.\n\n- Checks: passed, with every test known by name; which application code the tests loaded wasn't observed strictly.\n- Reviews: none requested.", panel["items"]![0]!["details"]!.GetValue<string>());
        Assert.Equal("Checks passed. No review requested", done.View["decision"]!["text"]!.GetValue<string>());
        Assert.StartsWith("Checks passed. No review requested. This run is over. Checks: passed, with every test known by name; which application code the tests loaded wasn't observed strictly. Reviews: none requested.", done.View["next"]!.GetValue<string>());
        Assert.Equal((false, "Checks passed. No review requested"), (done.Record["verified"]!.GetValue<bool>(), done.Record["decision"]!["text"]!.GetValue<string>()));
        Assert.Contains("- **Came to:** Checks passed. No review requested\n- **Checks:** passed, with every test known by name; which application code the tests loaded wasn't observed strictly\n- **Reviews:** none requested\n", done.Text);
        Assert.Contains("- No review was requested: nobody but its writers has read the result.", done.Text);
        Assert.Empty(done.Record["reviews"]!.AsArray());
        // "Verified" as what the result is called is nowhere: not as a badge, a headline, a label or what it came to.
        Assert.All(new[] { done.Page.ToJsonString(), done.View.ToJsonString(), done.Record.ToJsonString(), panel.ToJsonString() }, shown =>
        {
            Assert.DoesNotContain("\"Verified\"", shown);
            Assert.DoesNotContain("\"label\":\"verified\"", shown);
            Assert.DoesNotContain("Verified.", shown);
        });
        Assert.DoesNotContain("**Came to:** Verified", done.Text);
        // The result's own command is offered, the same everywhere, as for any result whose checks passed.
        Offers(done, EngineeringBoard.Take(candidate));

        // Checked against the branch, which hasn't moved: the result itself would land, and nobody but its writers has read it, which each place says.
        await b.LandAsync();
        var landed = Assert.Single(b.Run.Landings);
        Assert.Equal((EngineeringLanding.Done, LandingOutcome.AsItIs, candidate, CheckFact.Passed, ReviewFact.NotRequested, ResultLabel.ChecksPassed), (landed.State, landed.Outcome, landed.Commit, landed.Checks, landed.Reviews, landed.Label));
        var offered = await b.AgreeAsync("checked against the branch", RunStatus.Verified, landing: EngineeringBoard.Take(candidate));
        const string unread = "no review was requested for this run: nobody but its writers has read it";
        Assert.Equal((unread, unread, unread), (offered.Page["take"]!["landing"]!["reviewsText"]!.GetValue<string>(), offered.View["landing"]!["reviewsText"]!.GetValue<string>(), offered.Record["landings"]![0]!["reviewScope"]!.GetValue<string>()));
        Assert.Contains("  - Reviews: " + unread + ".", offered.Text);
        Assert.Contains("Reviews of what would land: " + unread + ".", b.Runs.PanelOf(offered.Run)["items"]![0]!["details"]!.GetValue<string>());
        Assert.Equal(done.Decision.ToJson().ToJsonString(), offered.Decision.ToJson().ToJsonString());
    }

    /// <summary>
    /// Found by the comparison of each review across the places a run is shown, and left failing here: while a review
    /// has been given to nobody yet (from the plan until the result is ready for it), the decision, the window and the
    /// lead's tool call it by its role ("Reviewer: pending"), and the record's text has "-  (): pending", with no name
    /// and no agent. <see cref="EngineeringRecord"/> takes the name from the worker of the review's attempt, and there
    /// is none yet; the role the task allows would name it, as <see cref="ResultDecision"/> does.
    /// </summary>
    [Fact]
    public async Task The_record_names_the_reviewer_of_a_review_nobody_has_been_given_yet()
    {
        await using var b = await Bench.StartAsync();
        await b.PlanAsync(bWrites: "b.note");
        var planned = await b.AgreeAsync("the plan", RunStatus.Active);
        // Everywhere else it has its role's name.
        Assert.Equal(("Reviewer", ReviewFact.Pending), (Assert.Single(planned.Decision.Review).Role, planned.Decision.Review[0].State));
        Assert.Equal("Reviewer", planned.Page["decision"]!["review"]![0]!["role"]!.GetValue<string>());
        Assert.Equal("Reviewer", planned.View["decision"]!["review"]![0]!["role"]!.GetValue<string>());
        // The record, as data and as text.
        Assert.Equal(("Reviewer", "claude"), (planned.Record["reviews"]![0]!["reviewer"]?.GetValue<string>(), planned.Record["reviews"]![0]!["agent"]?.GetValue<string>()));
        Assert.Contains("- Reviewer (claude): pending. ", planned.Text);
        Assert.DoesNotContain("-  (): pending", planned.Text);
    }

    // ---------------------------------------------------------------- what a result with no checks agreed is called

    /// <summary>A decision with these three facts, which are all its headline is made from.</summary>
    private static ResultDecision Decided(string label, string checks, string reviews) =>
        new(label == ResultLabel.None ? RunStatus.Active : RunStatus.Verified, label, null, null, checks, TestCoverage.Unknown, reviews, [], [], [], null, []);

    [Fact]
    public void A_result_no_checks_were_agreed_for_isnt_said_to_have_passed_any()
    {
        // No checks at all: the label is still the one short of verified, and its words say what is true of it.
        Assert.Equal("No checks were agreed, not verified", Decided(ResultLabel.ChecksPassed, CheckFact.None, ReviewFact.Clean).Text);
        Assert.Equal("No checks were agreed. No review requested", Decided(ResultLabel.ChecksPassed, CheckFact.None, ReviewFact.NotRequested).Text);
        foreach (var reviews in new[] { ReviewFact.Clean, ReviewFact.NotRequested, ReviewFact.Pending, ReviewFact.Stale })
            Assert.DoesNotContain("passed", Decided(ResultLabel.ChecksPassed, CheckFact.None, reviews).Text, StringComparison.OrdinalIgnoreCase);

        // From a run itself: one piece, a set of checks with no command in it, reviewed clean.
        var (n, h) = (0, 0);
        var s = new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
        var at = new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);
        var run = new EngineeringRun
        {
            RunId = "run1", LeadSessionId = "lead", BaseCommit = "base", Checks = [new CheckProfile { Id = "rule", Name = "Rule" }],
            Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true }],
        };
        void Do(EngineeringCommand c) { var r = s.Apply(run, c, at); Assert.True(r.Ok, r.Code + ": " + r.Message); }
        EngineeringAttempt Of(string kind) => run.Attempt(run.Tasks.Single(t => t.Kind == kind).CurrentAttemptId)!;
        Do(new SubmitPlan("p1", 0, new PlanProposal { Tasks = [new PlannedTask { Key = "a", Title = "Do a", AllowedRoleIds = ["writer"], Acceptance = ["a works"] }] }));
        var a = Of(TaskKind.Implementation);
        Do(new SubmitResult("s-a", a.WorkerId, a.TaskId, a.AttemptId, a.HandoffId, "Done."));
        { var recorded = WriterHandIn.Record(s, run, a.AttemptId, "commit-a", at); Assert.True(recorded.Ok, recorded.Code + ": " + recorded.Message); }
        Do(new Capture(Of(TaskKind.Integration).AttemptId, "candidate"));
        Do(new RecordChecks(Of(TaskKind.Verification).AttemptId, [new EngineeringEvidence { EvidenceId = "e1", RunId = run.RunId, Purpose = CheckPurpose.Candidate, ProfileId = "rule", ProfileVersion = 1, CandidateCommit = "candidate", TreeId = "tree1", PlanRevision = 1, Outcome = CheckOutcome.Passed }]));
        var r1 = Of(TaskKind.Review);
        SeenStrictly.Held(r1);
        Do(new SubmitResult("s-r", r1.WorkerId, r1.TaskId, r1.AttemptId, r1.HandoffId, "Read all of it.", EngineeringScheduler.Clean));
        Do(new Capture(r1.AttemptId, null, Unchanged: true));
        var d = ResultDecision.Of(run);
        Assert.Equal((RunStatus.Verified, ResultLabel.ChecksPassed, CheckFact.None, ReviewFact.Clean), (d.Status, d.Label, d.Checks, d.Reviews));
        Assert.Equal(("No checks were agreed, not verified", "none were agreed"), (d.Text, d.ChecksText));
        Assert.Equal(d.Text, d.ToJson()["text"]!.GetValue<string>());
        Assert.Contains(d.Notes, note => note.StartsWith("No checks were agreed for this run"));
    }

    [Theory]
    [InlineData(ResultLabel.Verified, CheckFact.Passed, ReviewFact.Clean, "Verified")]
    [InlineData(ResultLabel.ChecksPassed, CheckFact.Passed, ReviewFact.NotRequested, "Checks passed. No review requested")]
    [InlineData(ResultLabel.ChecksPassed, CheckFact.Passed, ReviewFact.Clean, "Checks passed, not verified")]
    [InlineData(ResultLabel.ChecksPassed, CheckFact.EarlierRules, ReviewFact.Clean, "Checks passed, not verified")]
    [InlineData(ResultLabel.ChecksPassed, CheckFact.EarlierRules, ReviewFact.NotRequested, "Checks passed. No review requested")]
    [InlineData(ResultLabel.Accepted, CheckFact.Failed, ReviewFact.Clean, "Not verified: accepted as it is")]
    [InlineData(ResultLabel.Accepted, CheckFact.None, ReviewFact.Waived, "Not verified: accepted as it is")]
    [InlineData(ResultLabel.None, CheckFact.Pending, ReviewFact.Pending, "No result yet")]
    [InlineData(ResultLabel.None, CheckFact.None, ReviewFact.NotRequested, "No result yet")]
    public void Every_other_result_is_called_what_it_was_called(string label, string checks, string reviews, string text) =>
        Assert.Equal(text, Decided(label, checks, reviews).Text);
}
