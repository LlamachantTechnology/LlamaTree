using System.Diagnostics;
using System.Text.Json.Nodes;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit.Abstractions;
using static LlamaTree.Tests.EngineeringApplicationHttpSampleTests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

[Collection(nameof(GitUndoTests))]
public sealed class EngineeringWorkflowAcceptanceTests(ITestOutputHelper log)
{
    [Fact]
    public void The_grader_counts_each_final_candidate_once_keeps_attempts_and_never_invents_cost()
    {
        var trial = new WorkflowTrial();
        Assert.Equal("insufficient observations", trial.FalseAcceptance);
        Assert.Equal("insufficient observations", trial.Withheld);
        Assert.Equal("insufficient observations", trial.CostPerAccepted);
        trial.Result("one", correct: false, verified: true);
        trial.Result("one", correct: false, verified: true);
        trial.Result("two", correct: true, verified: false);
        trial.Result("three", correct: true, verified: true);
        Assert.Equal("1/2", trial.FalseAcceptance);
        Assert.Equal("1/2", trial.Withheld);
        Assert.Equal("unknown", trial.CostPerAccepted);
        Assert.Equal(4, trial.Attempts);
        Assert.Throws<InvalidOperationException>(() => trial.Result("two", correct: false, verified: true));
        trial.Driver("http", "case", true, AppFact.Failed);
        trial.Driver("http", "case", true, AppFact.Passed);
        trial.Driver("browser", "case", true, "unavailable");
        Assert.Contains("conflicts=1", trial.Summary("http"));
        Assert.Contains("contradictions=1/2", trial.Summary("http"));
        Assert.Contains("unavailable=1", trial.Summary("browser"));
        Assert.Contains("insufficient observations", trial.Summary("desktop"));
        log.WriteLine(trial.Summary("http"));
    }

    [Fact]
    public void Checking_the_last_reserved_child_uses_its_own_slice_but_a_new_child_is_blocked()
    {
        var parent = EngineeringDecisionTests.Finished(1);
        parent.Limits.FixRounds = 1;
        parent.Limits.MaxActive = 1;
        var allowance = new RepairAllowance(10, 10000, 1);
        parent.References = new() { Children = [new ChildRef { IntentId = "held", ParentRunId = parent.RunId,
            ChildRunId = "child", Allowance = allowance }] };
        Assert.Throws<ArgumentException>(() => DesktopPull.ReproductionProfile(parent, allowance));
        Assert.Throws<ArgumentException>(() => DesktopPull.ReproductionProfile(parent, allowance, "other"));
        Assert.Equal("checks", DesktopPull.ReproductionProfile(parent, allowance, "held").Id);
    }

    [BookingSampleFact]
    public async Task Dirty_owner_duplicate_events_restarted_child_real_booking_moved_base_and_lost_deliveries()
    {
        var time = Stopwatch.StartNew();
        await using var trial = new BookingPull(log);
        await trial.StartAsync();
        await trial.ControlAndFalseFixAsync();
        var child = await trial.ReserveAsync(interrupt: true);
        Assert.Equal(1, trial.Children);
        var first = await trial.WriteAndReviewAsync(child, second: false);
        var shown = await first.PreviewAsync(ActionOperation.Push, "beforemove");
        Assert.Equal(0, trial.Sends);
        await trial.MoveAsync(child, first, shown);
        Assert.Equal(0, trial.Sends);
        var next = await trial.ReserveAsync(interrupt: false);
        Assert.NotEqual(child, next);
        var second = await trial.WriteAndReviewAsync(next, second: true);
        await trial.PublishAndRecoverAsync(next, second);
        await trial.InspectAsync(next);
        Assert.Equal(2, trial.Sends);
        Assert.Equal(2, trial.Children);
        Assert.Equal("0/2", trial.Grades.FalseAcceptance);
        Assert.Equal("0/2", trial.Grades.Withheld);
        Assert.Equal("unknown", trial.Grades.CostPerAccepted);
        log.WriteLine($"Elapsed {time.Elapsed}. {trial.Grades.Summary("http")}");
    }

    // Only the exercise repo is mutable. Git sees an isolated config, a local bare remote
    // and file transport. No production client, credentials or AI process is constructed.
    private sealed class BookingPull(ITestOutputHelper log) : IPublicationHost, IResponseHost, IAsyncDisposable
    {
        private readonly PrCheckout f = new();
        private readonly RepoTrustStore previous = RepoTrust.Store;
        private readonly BookingTruth truth = BookingTruth.Read();
        private readonly PrLink link = PrScene.Link with { HeadRepositoryId = PrScene.Link.BaseRepositoryId };
        private readonly Stopwatch work = new();
        private const string Rules = "src/Booking.Core/BookingRules.cs", Store = "src/Booking.Core/BookingStore.cs";
        private static readonly string[] Files = [Rules, Store];
        private EngineeringStore store = null!;
        private EngineeringRuns runs = null!;
        private PullRequestHeads heads = null!;
        private SortedDictionary<string, string> original = null!;
        private EngineeringJournal Journal => LinkedRepairs.JournalFor(store, f.Owner);
        private EngineeringRun Parent => runs.Of(PrCheckout.Run)!.Run;
        private string Head => f.Git(f.Remote, "rev-parse", link.HeadRef);
        private string Base => f.Git(f.Remote, "rev-parse", link.BaseRef);
        private string h = "", b = "", candidate = "";
        private int approvals, starts, pushes, posts, duplicateDeliveries;
        private readonly List<string> requests = [];
        private bool offline;
        private RepairReading current = null!;
        private FeedbackCase feedback = null!;
        public int Children => Journal.Read().State.Repairs.Count;
        public int Sends => pushes + posts;
        public WorkflowTrial Grades { get; } = new();

        public async ValueTask DisposeAsync()
        {
            try { await CloseAsync(); }
            finally
            {
                heads?.Dispose();
                f.Dispose();
                RepoTrust.Store = previous;
                RepoTrust.ClearCache();
            }
        }

        private async Task CloseAsync()
        {
            if (runs != null)
                foreach (var run in runs.All) await runs.Of(run.RunId)!.DisposeAsync();
        }

        private async Task RestartAsync()
        {
            await CloseAsync();
            runs = new EngineeringRuns(f.State);
            Assert.Empty(await runs.OpenAsync());
        }

        private static string Content(string variant, string path) =>
            File.ReadAllText(Path.Combine(BookingSample.Folder(), variant, path));

        private void AdvanceHead(string tip)
        {
            // The simulated upstream incorporates the new base without touching the owner checkout.
            var commit = f.Git(f.Seed, "commit-tree", tip + "^{tree}", "-p", Head, "-p", tip, "-m", "Refresh booking branch");
            f.Git(f.Seed, "push", "-q", "origin", commit + ":" + link.HeadRef);
            (h, b) = (Head, Base);
        }

        private void Approve(EngineeringRun run, EngineeringStore destination)
        {
            var planned = new EngineeringRun { RunId = run.RunId, RepoIdentity = f.Owner, BaseCommit = run.BaseCommit };
            var checks = new ApplicationChecks(destination, planned);
            var asked = new ApplicationStart([new(Case("contained").ToJsonString()), new(Case("adjacent").ToJsonString())]);
            checks.Start(planned, asked);
            (run.ApplicationChecks, run.Applications, run.References) = (checks, planned.Applications, planned.References);
            run.References!.Link = link.Fingerprint;
            approvals++;
        }

        private void Attend(ApplicationChecks checks)
        {
            checks.Attend = (r, _) =>
            {
                starts++;
                return Task.FromResult<AppAttendance?>(AppAttendance.ByPerson("fixture", r.InvocationId, r.Commit, r.Pinned.Identity));
            };
        }

        public async Task StartAsync()
        {
            using var network = new FakeGitHub().On("/repos/up/repo", GitHubSamples.Repo(GitHubSamples.Up));
            var identities = new FakeCredentials();
            using var client = new GitHubClient(network, identities, f.Clock);
            var repo = await client.RepositoryAsync("github.com", "up", "repo");
            Assert.Equal(link.BaseRepositoryId, repo.Value!.Ref.NodeId);
            Assert.Single(identities.Lookups);
            network.AssertOnlyReadsOfGitHub();
            Assert.Single(network.Seen);
            RepoTrust.Store = new RepoTrustStore(null);
            await f.TrustAsync();
            original = f.Snapshot();
            heads = new(f.State, f.Options);
            store = new(f.State);
            var sample = Path.Combine(BookingSample.Folder(), "sample");
            Assert.False(BookingTruth.File.StartsWith(sample + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            var files = Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(sample, p).Replace('\\', '/'))
                .Where(p => !p.Split('/').Any(s => s is "bin" or "obj"))
                .Select(p => (p, (string?)Content("sample", p))).ToArray();
            AdvanceHead(f.Advance("main", files));
            Assert.NotEqual(f.Local, h);
            var trusted = Trusted();
            var catalog = Directory.CreateDirectory(Path.Combine(f.State, "app-profiles"));
            File.WriteAllText(Path.Combine(catalog.FullName, AppTrusted.CatalogFile),
                (trusted with { Profiles = [trusted.Profiles.First()], Drivers = [trusted.Drivers.First()] }).ToJson().ToJsonString());
            File.WriteAllText(Path.Combine(f.State, EngineeringFeature.FileName), """{"preview":true}""");
            var parent = EngineeringDecisionTests.Finished(1);
            parent.RepoIdentity = f.Owner;
            parent.BaseCommit = b;
            parent.Phase = RunPhase.Active;
            parent.StartedAt = DateTime.UtcNow.AddMinutes(-2);
            parent.EndedAt = DateTime.UtcNow.AddMinutes(-1);
            parent.Roles[0].Command = "codex";
            parent.Roles[1].Command = "claude";
            parent.Limits.BudgetMinutes = 60;
            parent.Limits.TokenBudget = 100_000;
            parent.Limits.FixRounds = 2;
            parent.Limits.MaxActive = 2;
            Approve(parent, store);
            var checkout = await heads.FetchAsync(f.Owner, PrCheckout.Run, "control", f.Source(h, b));
            Assert.True(checkout.Ok, checkout.Message);
            var control = f.CommitOn(f.Owner, b, (Rules, Content("variants/correction", Rules)));
            var baseline = await Exercise(parent, control);
            Grade(baseline, "correction");
            Assert.Equal(ResultLabel.Verified, ResultDecision.Of(parent).Label);
            store.Save(parent);
            Ok(Journal.WatchesKnown(Acting(JournalActs.WatchesKnown, clock: TimeProvider.System)));
            Ok(Set(Journal, link, WatchState.Watching, PrPolicy.PublishRepairs, clock: TimeProvider.System));
            await RestartAsync();
        }

        private static ChecksCase Jobs(string head, string target, string result) =>
            new ChecksCase { Head = head, Base = target }
                .Run("9001", 1, PrCheckStatus.Completed, result)
                .Job("11", "Windows", "9001", 1, PrCheckStatus.Completed, PrConclusion.Success)
                .Job("12", "Linux", "9001", 1, PrCheckStatus.Completed, result)
                .ProjectExpects("Windows", "Linux");

        private RepairReading Failure()
        {
            var red = Jobs(h, b, PrConclusion.Failure);
            var snapshot = red.Snapshot() with { Link = link.Fingerprint };
            var observed = red.Observation();
            var pull = observed.Pull.Pull;
            var ask = red.Ask() with
            {
                Snapshot = snapshot, Link = link,
                Observation = observed with { Link = link.Fingerprint, Pull = observed.Pull with
                {
                    Pull = pull with { Head = pull.Head with { Repo = pull.Base.Repo } }
                } }
            };
            var decision = PullRequestChecks.Decide(ask);
            Assert.Equal(HostedFact.Failing, decision.State);
            var key = Assert.Single(decision.Checks, c => c.Name == "Linux").Key;
            var sorted = PullRequestTriage.Sort(new(decision, ask.Observation, Profiles: [new("checks", "Linux")],
                Reproductions: [new(key, "checks", h, b, PrLocalOutcome.Failed, PrLocalOutcome.Passed)]));
            Assert.True(Assert.Single(sorted.Failures).Eligible);
            return new(link, snapshot, decision, sorted, null, PrPolicy.PublishRepairs, 1, Files);
        }

        private Task<RepairReading> Latest() => Task.FromResult(current);

        public async Task<string> ReserveAsync(bool interrupt)
        {
            work.Start();
            var fetch = await heads.FetchAsync(f.Owner, PrCheckout.Run, interrupt ? "first" : "second", f.Source(h, b));
            Assert.True(fetch.Ok, fetch.Message);
            current = Failure();
            feedback = new FeedbackCase { Head = h, Base = b, Changes = new(h, b, [new(Rules, null, [new("RIGHT", 30, 50)])]) }
                .Review("801", FeedbackCase.Reviewer, PrReviewState.ChangesRequested)
                .Thread("T1", "301", FeedbackCase.Reviewer, "Reject an overlapping booking. Keep adjacent bookings.", path: Rules);
            var review = feedback.Sort();
            var again = feedback.Sort(review);
            Assert.Equal(review.Thread().Ref, again.Thread().Ref);
            Assert.Equal(current.Snapshot.Fingerprint, Failure().Snapshot.Fingerprint);
            duplicateDeliveries += 2;
            var issue = Assert.Single(current.Triage.Failures).Ref!;
            RepairOrder Order() => RepairOrder.Propose(Parent, f.Owner, "repair-lead", fetch.Pins!, current,
                issue, Files, "Reject overlaps and preserve adjacency", new(10, 10000, 1));
            var order = Order();
            var before = Children;
            if (interrupt)
            {
                var interrupted = new LinkedRepairs(runs, f.Options, at =>
                {
                    if (at == "saved") throw new IOException("simulated power loss");
                });
                await Assert.ThrowsAsync<IOException>(() => interrupted.StartAsync(order, Latest));
                Assert.Null(runs.Of(order.Intent.ChildRunId));
                await RestartAsync();
            }
            var repairs = new LinkedRepairs(runs, f.Options);
            var child = interrupt ? await repairs.ResumeAsync(PrCheckout.Run, order.Intent.IntentId, Latest) : await repairs.StartAsync(order, Latest);
            Assert.Equal(child.RunId, (await repairs.StartAsync(Order(), Latest)).RunId);
            Assert.Equal(before + 1, Children);
            Assert.Equal(h, child.BaseCommit);
            Assert.True(order.Inherited(Parent, child));
            Assert.Equal(0, Sends);
            if (interrupt) Assert.Empty(Journal.Read().State.Actions);
            else
            {
                var expired = Assert.Single(Journal.Read().State.Actions);
                Assert.Equal(("beforemove", DispatchStatus.Superseded), (expired.OperationId, expired.Status));
                Assert.Null(expired.Receipt);
            }
            f.Untouched(original);
            return child.RunId;
        }

        private void Grade(ApplicationAssessment result, string variant)
        {
            Assert.True(result.Scenarios.Count == 2, result.Why);
            foreach (var row in result.Scenarios)
            {
                var id = row.Id["booking.".Length..];
                bool expected = truth.Known(variant, id) == truth.Of(id).Expect;
                Grades.Driver("http", result.Target.Commit + "/" + row.Id, expected, row.State);
                Assert.True(row.State == (expected ? AppFact.Passed : AppFact.Failed), row.Why + " " + result.Why);
                Assert.NotEmpty(row.Summary.Goes);
            }
        }

        public async Task ControlAndFalseFixAsync()
        {
            // The control is judged directly against the table, without using the application's response as the oracle.
            using var sample = new BookingSample();
            await using (var good = await sample.StartAsync("correction"))
            {
                var expected = truth.Of("contained");
                using var post = await good.Http.PostAsync("/bookings", new StringContent(new JsonObject
                { ["start"] = expected.Start, ["end"] = expected.End }.ToJsonString(), System.Text.Encoding.UTF8, "application/json"));
                Assert.Equal(expected.Expect.Status, (int)post.StatusCode);
                var after = JsonNode.Parse(await good.Http.GetStringAsync("/bookings"));
                Assert.Equal(expected.Expect.Count, after!["bookings"]!.AsArray().Count);
            }

            var run = EngineeringDecisionTests.Finished(1);
            run.RepoIdentity = sample.Repo;
            run.BaseCommit = await sample.CommitAsync("base");
            run.Limits.FixRounds = 0;
            var sha = await sample.CommitAsync("tests-only");
            using var area = new TempFolder();
            var local = new EngineeringStore(area.Path);
            var catalog = Directory.CreateDirectory(Path.Combine(area.Path, "app-profiles"));
            File.Copy(Path.Combine(f.State, "app-profiles", AppTrusted.CatalogFile), Path.Combine(catalog.FullName, AppTrusted.CatalogFile));
            var asked = new ApplicationChecks(local, run) { Observed = report => log.WriteLine($"Service {report.Completion} {report.Reason} {report.Why}") };
            var plan = new EngineeringRun { RunId = run.RunId, RepoIdentity = run.RepoIdentity, BaseCommit = run.BaseCommit };
            asked.Start(plan, new([new(Case("contained").ToJsonString()), new(Case("adjacent").ToJsonString())]));
            (run.ApplicationChecks, run.Applications, run.References) = (asked, plan.Applications, plan.References);
            var verdict = await Exercise(run, sha);
            Grade(verdict, "tests-only");
            var failure = Assert.Single(verdict.Scenarios, s => s.State == AppFact.Failed);
            Assert.Contains(failure.Summary.Goes.SelectMany(g => g.Things), t => t.Name.Contains("count") && t.Expected != t.Seen);
            Assert.Equal(CheckFact.Passed, ResultDecision.Of(run).Checks);
            Assert.Null(EngineeringBoard.Offer(run)?.Command);
            Assert.False(EngineeringApplications.CanPublish(run, null));
            Grades.Result(sha, false, ResultDecision.Of(run).Label == ResultLabel.Verified);
        }

        private async Task<ApplicationAssessment> Exercise(EngineeringRun run, string sha)
        {
            var tree = await CandidateBuilder.TreeOfAsync(run.RepoIdentity, sha);
            run.CandidateTask()!.OutputCommit = sha;
            foreach (var a in run.Attempts)
            {
                if (a.OutputCommit == "candidate1") (a.OutputCommit, a.OutputTree) = (sha, tree);
                if (a.InputCommits.SequenceEqual(["candidate1"])) a.InputCommits = [sha];
            }
            var task = run.Tasks.Single(t => t.Kind == TaskKind.Verification);
            var attempt = run.Attempt(task.CurrentAttemptId)!;
            task.Status = WorkStatus.Running;
            attempt.Status = AttemptStatus.Running;
            var green = Assert.Single(run.Evidence);
            run.Evidence.Clear();
            (green.CandidateCommit, green.TreeId) = (sha, tree!);
            var asked = run.ApplicationChecks!;
            Attend(asked);
            var verdict = await asked.CandidateAsync(run, attempt, [green], default);
            var saved = new EngineeringScheduler().Apply(run, new RecordChecks(attempt.AttemptId, [green], Application: verdict), DateTime.UtcNow);
            Assert.True(saved.Ok, saved.Message);
            return verdict;
        }

        private PublicationTarget target = null!;
        private PublicationService Publisher(string id) => new(store, f.Options, () => runs.Of(id)!.Run, target,
            this, Dispatch, parent: name => runs.Of(name)?.Run);

        public async Task<PublicationService> WriteAndReviewAsync(string id, bool second)
        {
            var coordinator = runs.Of(id)!;
            var child = coordinator.Run;
            var checks = child.ApplicationChecks!;
            Attend(checks);
            var repairs = new LinkedRepairs(runs, f.Options);
            EngineeringAttempt At(string kind) => coordinator.Run.Attempt(coordinator.Run.Tasks.Single(t => t.Kind == kind).CurrentAttemptId)!;
            async Task Send(EngineeringCommand command)
            {
                var result = await coordinator.SendAsync(command);
                Assert.True(result.Ok, result.Code + " " + result.Message);
            }

            var writer = At(TaskKind.Implementation);
            var edits = new List<(string, string?)> { (Rules, Content("variants/correction", Rules)) };
            if (second) edits.Add((Store, Content("sample", Store)));
            candidate = f.CommitOn(f.Owner, h, edits.ToArray());
            var tree = (await CandidateBuilder.TreeOfAsync(f.Owner, candidate))!;
            await Send(new Prepared(writer.AttemptId, candidate, tree));
            await Send(new SubmitResult("wrote", writer.WorkerId, writer.TaskId, writer.AttemptId, writer.HandoffId, "fixed"));
            await Send(new Freeze(writer.AttemptId, candidate, tree, [.. edits.Select(e => e.Item1)], edits.Count));
            await Send(new ConfirmResult("confirm", writer.WorkerId, writer.TaskId, writer.AttemptId, writer.HandoffId,
                EngineeringScheduler.CaptureToken(At(TaskKind.Implementation))!));
            await Send(new Capture(At(TaskKind.Integration).AttemptId, candidate, OutputTree: tree));
            await Send(new RecordPreflight(new EngineeringPreflight { Id = "initial", Checks =
                [new PreflightCheck { ProfileId = "checks", ProfileVersion = 1, Outcome = CheckOutcome.Failed }] }));

            // The ordinary test and review are scripted. Only the booking checks exercise real processes.
            var pass = new EngineeringEvidence
            {
                EvidenceId = "passed", RunId = id, Purpose = CheckPurpose.Candidate, ProfileId = "checks", ProfileVersion = 1,
                CandidateCommit = candidate, TreeId = tree, PlanRevision = 1, Outcome = CheckOutcome.Passed, BaselineId = "initial",
                Steps = [new StepEvidence { Step = 0, Command = "dotnet test", Tests = true, Ran = true, ExitCode = 0, Executed = 3,
                    Passed = 3, Failed = 0, Counted = Counting.Report, NamesRef = "tests", Outcome = StepOutcome.Passed, Origin = SeenStrictly.Origin() }]
            };
            var verify = At(TaskKind.Verification);
            var app = await checks.CandidateAsync(coordinator.Run, verify, [pass], default);
            Grade(app, "correction");
            await Send(new RecordChecks(verify.AttemptId, [pass], Application: app));
            Assert.NotEqual(ResultLabel.Verified, ResultDecision.Of(coordinator.Run).Label);
            var reviewer = At(TaskKind.Review);
            await Send(new Provisioned(reviewer.AttemptId, Path.Combine(f.State, "review"), candidate, Launch: SeenStrictly.Launch()));
            await Send(new SubmitResult("reviewed", reviewer.WorkerId, reviewer.TaskId, reviewer.AttemptId, reviewer.HandoffId, "clean", EngineeringScheduler.Clean));
            await Send(new Capture(reviewer.AttemptId, null, Unchanged: true));
            var decision = ResultDecision.Of(coordinator.Run);
            Assert.Equal(ResultLabel.Verified, decision.Label);
            Grades.Result(candidate, true, decision.Label == ResultLabel.Verified);
            await repairs.CheckCombinationAsync(id, Latest);
            var report = await repairs.AssessAsync(id, Latest);
            Assert.True(report.Ready, Assert.Single(report.Findings).Reason);
            var pins = LinkedRepairs.ChildPins(child.Repair!);
            var combination = await PullRequestCombinations.PrepareAsync(heads, f.Owner, id, "publication", pins, candidate);
            target = new(f.Binding(head: h, target: b) with { Link = link }, "origin", Files, pins, combination);
            work.Stop();
            return Publisher(id);
        }

        private static JournalPerson Click(ActionIntent action) => Acting(JournalActs.Dispatching,
            JournalActs.Sending(action.OperationId, action.Payload), TimeProvider.System);

        public async Task MoveAsync(string id, PublicationService publisher, PublicationPreview shown)
        {
            var moved = f.Advance("main", (Store, Content("variants/target-moved", Store)));
            Assert.False((await publisher.SendAsync(shown, Click(shown.Intent))).Confirmed);
            Assert.Equal(h, Head);
            Assert.Equal(0, pushes);
            var first = runs.Of(id)!.Run;
            Assert.Equal(ResultLabel.Verified, ResultDecision.Of(first).Label);
            var pins = (await heads.FetchAsync(f.Owner, id, "moved", f.Source(h, moved))).Pins!;
            var combination = await PullRequestCombinations.PrepareAsync(heads, f.Owner, id, "updated", pins, candidate);
            var combined = f.CommitOn(f.Owner, candidate, (Store, Content("variants/target-moved", Store)));
            Assert.Equal(await CandidateBuilder.TreeOfAsync(f.Owner, combined), combination.Tree);
            var owner = runs.Of(id)!;
            var offered = await owner.SendAsync(new OfferLanding("moved", candidate, "main", moved));
            Assert.True(offered.Ok, offered.Message);
            var landing = new EngineeringLanding { Id = "moved", Result = candidate, Branch = "main", Tip = moved,
                Commit = combined, Tree = combination.Tree, Outcome = LandingOutcome.Passed };
            var green = first.Copy().Evidence.Single(e => e.Purpose == CheckPurpose.Candidate);
            (green.CandidateCommit, green.TreeId, green.Purpose, green.AttemptId) = (combined, combination.Tree!, CheckPurpose.Landing, "landing:moved");
            var assessment = await first.ApplicationChecks!.LandingAsync(first, landing, [green], default);
            Grade(assessment, "combined");
            Assert.False(assessment.Passed);
            landing.Application = assessment;
            Assert.False((await owner.SendAsync(new RecordLanding(landing, [green]))).Ok);
            landing.Outcome = LandingOutcome.NotPassed;
            var saved = await owner.SendAsync(new RecordLanding(landing, [green]));
            Assert.True(saved.Ok, saved.Message);
            Assert.Null(EngineeringBoard.Offer(owner.Run)?.Command);
            Assert.False(EngineeringApplications.CanPublish(owner.Run, owner.Run.Landings.Last()));
            Assert.True(EngineeringApplications.Current(first)!.Passed);
            Assert.Equal(candidate, EngineeringApplications.Current(first)!.Target.Commit);
            AdvanceHead(moved);
        }

        Task<PublicationReading> IPublicationHost.ReadAsync(PrLink requested, CancellationToken ct)
        {
            Assert.Equal(link, requested);
            requests.Add("observe");
            if (offline) throw new TimeoutException();
            string head = Head, targetBase = Base;
            return Task.FromResult(new PublicationReading(link, "up/repo", "me", "same", head, targetBase, true, false, true,
                [new(link, head, targetBase, false, "writer", null)], ["301"], hosted, f.Clock.GetUtcNow(), null));
        }

        Task<HostDelivery> IPublicationHost.CreateDraftAsync(PrLink l, DraftText text, CancellationToken ct) =>
            throw new InvalidOperationException("Drafting was not approved.");

        private async Task<HostDelivery> Dispatch(ProcessStartInfo info, CancellationToken ct)
        {
            Assert.False(offline);
            Assert.Equal(DispatchStatus.Dispatched, Journal.Read().State.Action("send2")!.Status);
            Assert.Equal(candidate + ":" + link.HeadRef, info.ArgumentList.Last());
            Assert.Contains("--force-with-lease=" + link.HeadRef + ":" + h, info.ArgumentList);
            info.Environment["GIT_ALLOW_PROTOCOL"] = "file";
            info.ArgumentList[^2] = f.Remote;
            requests.Add("push");
            pushes++;
            await PublicationGit.RunAsync(info, ct);
            Assert.Equal(candidate, Head);
            offline = true;
            throw new TimeoutException("Response lost after push.");
        }

        Task<ResponseReading> IResponseHost.ReadAsync(PrLink requested, CancellationToken ct)
        {
            Assert.Equal(link, requested);
            requests.Add("thread");
            if (offline) throw new TimeoutException();
            var source = feedback.Observation();
            var pull = source.Pull.Pull;
            return Task.FromResult(new ResponseReading(feedback.Snapshot() with { Link = link.Fingerprint, FetchedAt = DateTime.UtcNow },
                source with { Link = link.Fingerprint, Pull = source.Pull with
                { Pull = pull with { Head = pull.Head with { Repo = pull.Base.Repo } } } }, "500", true, null));
        }

        Task<HostDelivery> IResponseHost.PostAsync(PrLink requested, string? root, string body, CancellationToken ct)
        {
            Assert.Equal(link, requested);
            Assert.Equal("301", root);
            Assert.Equal(DispatchStatus.Dispatched, Journal.Read().State.Action("reply2")!.Status);
            requests.Add("post");
            posts++;
            feedback.Reply("T1", "302", "500", body);
            offline = true;
            throw new TimeoutException("Response lost after reply.");
        }

        Task<HostDelivery> IResponseHost.RetryAsync(PrLink requested, string run, CancellationToken ct) =>
            throw new InvalidOperationException("Retry was not approved.");

        private PrChecksDecision? hosted;
        private ReviewResponses Replies() => new(f.State, Journal, link, new("github.com", "up", "repo", 7), this);

        public async Task PublishAndRecoverAsync(string id, PublicationService publisher)
        {
            var shown = await publisher.PreviewAsync(ActionOperation.Push, "send2");
            Assert.Equal(candidate, shown.Intent.Commit);
            Assert.Equal(DispatchStatus.Unknown, (await publisher.SendAsync(shown, Click(shown.Intent))).Status);
            await RestartAsync();
            offline = false;
            var recovered = await Publisher(id).RecoverAsync("send2");
            Assert.True(recovered.Confirmed, recovered.Message);
            Assert.False(recovered.RemotePassed);
            Assert.Contains("Waiting", recovered.Message);
            Assert.Equal(1, pushes);
            Assert.True((await Publisher(id).RecoverAsync("send2")).Confirmed);
            var green = Jobs(candidate, b, PrConclusion.Success);
            var observation = green.Observation();
            var pull = observation.Pull.Pull;
            var ask = green.Ask() with { Link = link, Snapshot = green.Snapshot() with { Link = link.Fingerprint },
                Observation = observation with { Link = link.Fingerprint, Pull = observation.Pull with
                    { Pull = pull with { Head = pull.Head with { Repo = pull.Base.Repo } } } } };
            f.Clock.Pass(TimeSpan.FromMinutes(3));
            hosted = PullRequestChecks.Decide(ask);
            var complete = await Publisher(id).RecoverAsync("send2");
            Assert.True(complete.RemotePassed, complete.Message + " " + hosted.Why);
            Assert.Equal(1, pushes);

            feedback.Head = candidate;
            var reader = Reader(Journal).Under!;
            Ok(Journal.SetSubjects(reader, link.Fingerprint, WatchSubjectKind.Thread, ["T1"]));
            var preview = await Replies().ReplyAsync("reply2", "T1", new("Overlaps", "Fixed booking validation",
                "HTTP checks passed", "Browser and desktop unavailable", "No live testing"));
            Assert.Equal(DispatchStatus.Unknown, (await Replies().SendAsync(preview, Click(preview.Intent))).Status);
            await RestartAsync();
            offline = false;
            Assert.Equal("302", (await Replies().RecoverAsync("reply2")).Receipt!.Value);
            Assert.Equal("302", (await Replies().RecoverAsync("reply2")).Receipt!.Value);
            Assert.Equal(1, posts);
            Assert.Equal(h, current.Snapshot.Head);
            (h, b) = (Head, Base);
            Assert.Equal(HostedFact.Failing, Failure().Checks.State);
            Assert.Equal(2, Journal.Read().State.Actions.Count(a => a.Status == DispatchStatus.Confirmed));
            var exhausted = Assert.Throws<ArgumentException>(() => RepairOrder.CheckBudget(Parent, new(10, 10000, 1)));
            Assert.Contains("attempt", exhausted.Message);
        }

        public async Task InspectAsync(string id)
        {
            offline = true;
            var before = (requests.Count, starts);
            var child = runs.Of(id)!.Run;
            var record = EngineeringRecord.Build(child, _ => null, DateTime.UtcNow);
            var facts = EngineeringBoard.Page(child)["workflows"];
            Assert.True(JsonNode.DeepEquals(facts, LlamaTree.Panels.EngineeringTools.View(child, child.LeadSessionId)["workflows"]));
            foreach (var name in new[] { "project", "application", "github", "publication", "next" })
            {
                Assert.True(JsonNode.DeepEquals(facts![name], record["workflows"]![name]));
                Assert.Contains(facts[name]!.ToString(), EngineeringRecord.Text(record));
            }
            var file = Path.Combine(f.State, "final.json");
            var raw = record.ToJsonString();
            File.WriteAllText(file, raw);
            var replay = await EngineeringReplay.ReplayAsync(file, f.Owner, false);
            Assert.False(replay["ran"]!.GetValue<bool>());
            Assert.Null(replay["take"]);
            Assert.Equal(raw, File.ReadAllText(file));
            Assert.Equal(before, (requests.Count, starts));
            f.Untouched(original);
            log.WriteLine($"Simulated GitHub requests={requests.Count} head changes=2 duplicate events={duplicateDeliveries} children={Children} " +
                $"pushes={pushes} replies={posts} lost responses=2 reconciled=2 CI wait=3 simulated minutes.");
            log.WriteLine($"Scripted repair time={work.Elapsed} parent approvals={approvals} attended launches={starts} " +
                $"publication confirmations=3 (one refused on drift) " +
                $"attempts={Grades.Attempts} false acceptance={Grades.FalseAcceptance} unnecessary withholding={Grades.Withheld}. " +
                $"No live agents. Usage unknown, cost per accepted result {Grades.CostPerAccepted}.");
        }
    }

}
