using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>One lane per run. Only a host can supply goes. A coordinator turn persists their reservation,
/// completion and artifact receipts. No turn is held while a process runs or a person is asked.</summary>
internal sealed class ApplicationChecks
{
    private readonly EngineeringStore store;
    private readonly AppTrusted? catalog;
    private readonly EngineeringJournal journal;
    private readonly AppSessions host;
    private readonly SemaphoreSlim lane = new(1);
    private readonly string runId;
    private readonly string repo;
    private bool recovered;
    internal Action<AppSessionReport>? Observed { get; init; }
    internal EngineeringCoordinator? Coordinator { get; set; }
    internal Func<AppSessionRequest, CancellationToken, Task<AppAttendance?>>? Attend { get; set; }

    internal ApplicationChecks(EngineeringStore store, EngineeringRun run, AppTrusted? catalog = null)
    {
        (this.store, this.catalog, runId, repo) = (store, catalog, run.RunId, run.RepoIdentity);
        journal = new EngineeringJournal(store.DataFolder, "app-" + runId);
        host = new AppSessions(Path.Combine(store.DataFolder, "app-sessions", runId), Path.Combine(store.DataFolder, "app-host"), journal);
    }

    internal sealed record ApplicationPrompt(string Id, string Commit, string Scenario, string Purpose, bool Browser);
    private sealed record WaitForPerson(ApplicationPrompt Prompt, TaskCompletionSource<(bool Allow, bool Capture)> Reply);
    private WaitForPerson? pending;
    internal ApplicationPrompt? Pending => Volatile.Read(ref pending)?.Prompt;
    internal bool Answer(string id, bool allow, bool capture = false) =>
        Volatile.Read(ref pending) is { } current && current.Prompt.Id == id &&
        (!capture || allow && current.Prompt.Browser) && current.Reply.TrySetResult((allow, capture));

    internal IEnumerable<string> HistoricalProfiles(EngineeringRun run)
    {
        foreach (var reference in EngineeringReferences.Approved(run))
        {
            if (AppCollection.Of(reference.Id) == AppCollection.Withheld) continue;
            var saved = Scenarios(AppCollection.Disclosed).Read(AppActor.ByHost(run, "record"), reference.Id, reference.Version);
            yield return saved.Value is { Spec: var spec } kept && kept.Identity == reference.Identity
                ? $"{spec.Id} v{spec.Version} • {spec.Profile} v{spec.ProfileVersion} • {spec.Driver} v{spec.DriverVersion}"
                : "The approved profile is unavailable.";
        }
    }

    internal void AskFromWindow(Action changed)
    {
        var options = new WorkflowOptions(store, repo);
        AskPerson(changed, () => options.Get().Applications);
    }

    internal void AskPerson(Action changed, Func<bool>? enabled = null)
    {
        Attend = async (request, ct) =>
        {
            if (enabled?.Invoke() == false) return null;
            var prompt = new ApplicationPrompt(request.InvocationId, request.Commit, request.Pinned.Spec.Id, request.Purpose!,
                request.Pinned.Spec.Driver == AppDriverName.Browser);
            var wait = new WaitForPerson(prompt, new(TaskCreationOptions.RunContinuationsAsynchronously));
            if (Interlocked.CompareExchange(ref pending, wait, null) != null)
                throw new InvalidOperationException("Another application check is already waiting.");
            try
            {
                changed();
                var answer = await wait.Reply.Task.WaitAsync(TimeSpan.FromMinutes(2), ct);
                if (!answer.Allow || enabled?.Invoke() == false) return null;
                return AppAttendance.ByPerson("Engineering window", request.InvocationId, request.Commit, request.Pinned.Identity, answer.Capture);
            }
            catch (TimeoutException) { return null; }
            finally
            {
                Interlocked.Exchange(ref pending, null);
                changed();
            }
        };
    }

    private AppTrusted Trusted() => catalog ?? Must(AppTrusted.Load(Path.Combine(store.DataFolder, "app-profiles"), [repo]));
    private static T Must<T>(AppOutcome<T> result) where T : class => result.Value ?? throw new ArgumentException(result.Why ?? result.Code);
    private static string Id() => Guid.NewGuid().ToString("N");
    private AppScenarioStore Scenarios(string collection) => AppScenarioStore.Of(store, runId, collection, [repo]);

    public void Start(EngineeringRun run, ApplicationStart start)
    {
        if (start.Scenarios.Count is < 1 or > RunReferences.MaxScenarios || run.Applications != null || run.RunId != runId)
            throw new ArgumentException("Choose the scenarios once when starting this run.");
        var owner = AppActor.ByPerson("Engineering start");
        var trusted = Trusted();
        run.Applications = new();
        foreach (var definition in start.Scenarios)
        {
            if (definition.ExpectedIdentity is { } expected && Must(trusted.Pin(Must(AppActions.Read(definition.Json)))).Identity != expected)
                throw new ArgumentException("The trusted profile changed after approval. Preview the launch again.");
            var scenarios = Scenarios(definition.Withheld ? AppCollection.Withheld : AppCollection.Disclosed);
            Must(scenarios.Begin(owner, AppRunRecord.Of(run)));
            var approved = Must(scenarios.Define(owner, definition.Json, Id(), trusted, AppRunRecord.Of(run)));
            var saved = EngineeringReferences.Apply(run, new ApproveScenario(Id(), ReferenceActor.Person,
                run.References?.Revision ?? 0, approved.Reference), DateTime.UtcNow);
            if (!saved.Ok) throw new ArgumentException(saved.Message);
            Must(scenarios.Complete(AppActor.ByHost(run, "start"), approved.Kept.Proposal, AppRunRecord.Of(run)));
            if (definition.New) run.Applications.New.Add(approved.Reference.Identity!);
        }
        run.ApplicationChecks = this;
    }

    // Transfer the approved definitions, including withheld ones, inside the host. A new run
    // gets its own approvals and invocation identities. No prior observation travels with it.
    internal ApplicationStart ForRepair(EngineeringRun parent) => new([.. Read(parent, Trusted()).Select(p =>
        new ApplicationDefinition((p.Spec with { Authority = null, Version = 1 }).ToJson().ToJsonString(),
            parent.Applications!.New.Contains(p.Identity), AppCollection.Of(p.Spec.Id) == AppCollection.Withheld))]);

    internal bool SameRequirements(EngineeringRun parent, ApplicationChecks other, EngineeringRun child)
    {
        static IEnumerable<(string, string, bool)> Requirements(ApplicationChecks checks, EngineeringRun run) =>
            checks.Read(run, checks.Trusted()).OrderBy(p => p.Spec.Id, StringComparer.Ordinal)
                .Select(p => ((p.Spec with { Version = 1 }).Digest, p.Environment, run.Applications!.New.Contains(p.Identity)));
        return Requirements(this, parent).SequenceEqual(Requirements(other, child));
    }

    private List<AppPinned> Read(EngineeringRun run, AppTrusted trusted)
    {
        var reader = AppActor.ByHost(run, "verification");
        var record = AppRunRecord.Of(run);
        var pins = EngineeringReferences.Approved(run).Select(s => Must(Scenarios(AppCollection.Of(s.Id)).Use(reader, s.Id, trusted, record))).ToList();
        if (pins.Count == 0) throw new ArgumentException(EngineeringApplications.Missing);
        return pins;
    }

    internal AppArtifacts Artifacts(EngineeringRun run)
    {
        var artifacts = AppArtifacts.Of(store, runId, [repo], host.Store.Key());
        return run.Applications?.Anchor is { } anchor ? artifacts.Expect(anchor) : artifacts;
    }

    private string Seal(ApplicationAssessment result) => Convert.ToHexString(HMACSHA256.HashData(host.Store.Key(),
        JsonSerializer.SerializeToUtf8Bytes(result with { Seal = null }, EngineeringRun.Json)));

    internal AppEvidenceSummary Recheck(EngineeringRun run, AppEvidenceSummary saved)
    {
        if (saved.Goes.Count == 0) return saved;
        var artifacts = Artifacts(run);
        var changed = false;
        var goes = new List<AppEvidenceGo>();
        foreach (var go in saved.Goes)
        {
            if (go.Proof != AppProofState.Stands) { goes.Add(go); continue; }
            var proof = artifacts.Proof(runId, go.Invocation);
            if (proof.Value == null) proof = artifacts.Proof(runId, go.Invocation);
            if (proof.Value == null) throw new ArgumentException("Application proof is busy. Try writing the record again.");
            if (proof.Value.Stands) { goes.Add(go); continue; }
            changed = true;
            goes.Add(go with { Proof = AppProofState.Invalid, Why = "Required application proof no longer stands.",
                Attachments = [.. go.Attachments.Select(a => a with
                {
                    Presence = proof.Value.Records.Concat(proof.Value.Attachments).FirstOrDefault(r => r.Artifact.Id == a.Id)?.Presence ?? AppPresence.Missing,
                })] });
        }
        return changed ? saved with { Goes = goes, Proof = AppProofState.Invalid } : saved;
    }

    public bool Authentic(EngineeringRun run, ApplicationAssessment result)
    {
        try
        {
            if (run.RunId != runId || repo != run.RepoIdentity || result.Seal != Seal(result) || run.Applications == null) return false;
            if (result.Problem != null) return true;
            if (Read(run, Trusted()).Any(p => !result.Scenarios.Any(s => s.Identity == p.Identity))) return false;
            var artifacts = Artifacts(run);
            foreach (var id in result.Proof)
            {
                if (run.Applications.Goes.FirstOrDefault(g => g.Id == id) is not { Evidence: { } evidence, Observed: { } seen } go ||
                    !host.Vouches(seen) || artifacts.Proof(runId, id).Value is not { State: AppProofState.Stands } proof ||
                    !proof.Records.Any(r => r.Artifact.Id == go.EvidenceFile && r.Artifact.Digest == go.EvidenceDigest) ||
                    !proof.Records.Any(r => r.Artifact.Id == go.TraceFile && r.Artifact.Digest == go.TraceDigest) ||
                    artifacts.Observation(runId, id, go.Scenario).Value?.Observation?.Evidence?.Fingerprint != evidence.Fingerprint) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    // State changes go through the same single writer as project checks, including while a landing is being prepared.
    private EngineeringRun Now(EngineeringRun original) => Coordinator?.Run ?? original;
    private async Task Progress(EngineeringRun original, ApplicationGo? go, AppAnchor? anchor, string? round = null)
    {
        var command = new ApplicationProgress(EngineeringApplications.Configuration(original)!, go, anchor, round);
        var result = Coordinator != null ? await Coordinator.SendAsync(command) : Save(original, command);
        if (!result.Ok) throw new InvalidOperationException(result.Message);
    }

    internal static EngineeringResult Save(EngineeringRun run, ApplicationProgress c)
    {
        if (run.Applications is not { } state || c.Configuration != EngineeringApplications.Configuration(run))
            return EngineeringResult.Refused("stale_application", "The application requirements have changed.");
        if (c.Go is { } go)
        {
            var index = state.Goes.FindIndex(g => g.Id == go.Id);
            if (index < 0)
            {
                var t = go.Target;
                if (go.End != null || t.RunId != run.RunId || t.Base != run.BaseCommit || t.Problem != null ||
                    run.Phase != RunPhase.Active || t.Purpose == CheckPurpose.Landing && run.Landings.LastOrDefault() is not { State: EngineeringLanding.Pending } ||
                    t.Purpose == CheckPurpose.Landing && run.Landings.Last().Id != t.LandingId ||
                    t.Purpose == CheckPurpose.Candidate && (run.TaskOf(t.TaskId)?.CurrentAttemptId != t.AttemptId || run.Attempt(t.AttemptId)?.Status != AttemptStatus.Running))
                    return EngineeringResult.Refused("superseded", "That application check is no longer wanted.");
                state.Goes.Add(go);
            }
            else
            {
                var reserved = state.Goes[index];
                if (reserved.End != null || reserved.Reservation != go.Reservation || reserved.Target != go.Target || reserved.Identity != go.Identity)
                    return EngineeringResult.Refused("stale_application", "This is not the reserved application check.");
                state.Goes[index] = go;
                if (go.End != null && go.Evidence is { } e && run.References is { } refs && refs.Evidence.Count < RunReferences.MaxEvidence)
                {
                    refs.Evidence.Add(e);
                    refs.Revision++;
                }
            }
        }
        if (c.Anchor != null) state.Anchor = c.Anchor;
        if (c.Round != null) state.Rounds[c.Round] = state.Rounds.GetValueOrDefault(c.Round) + 1;
        return new();
    }

    private async Task GoAsync(EngineeringRun original, AppTarget target, AppTrusted trusted, AppPinned pin, string? round, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var run = Now(original);
        var spec = pin.Spec;
        var state = run.Applications!;
        var index = state.Goes.Count(g => g.Target.AttemptId == target.AttemptId && g.Target.Commit == target.Commit && g.Scenario == spec.Id) + 1;
        var go = new ApplicationGo(Id(), Id(), spec.Id, pin.Identity, target);
        var acquired = journal.Acquire(JournalLeases.Run(runId), "application-host", TimeSpan.FromSeconds(EngineeringJournal.MaxLeaseSeconds),
            Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
        if (acquired.Lease is not { } lease) throw new InvalidOperationException(acquired.Message);
        var under = new JournalWrite(Under: lease);
        try
        {
            var reserved = journal.ReserveInvocation(new AppInvocation(go.Reservation, go.Id, runId, target.TaskId, target.AttemptId,
                target.Purpose, target.Commit, spec.Id, spec.Version, spec.Digest, target.LandingId, index, InvocationState.Reserved, null, null, null), under);
            if (!reserved.Ok || reserved.Replayed) throw new InvalidOperationException(reserved.Message ?? "Already reserved for this application check.");
            await Progress(original, go, null, round);
            var request = new AppSessionRequest(repo, target.Commit, pin, trusted, EngineeringReferences.Approved(run).Single(s => s.Id == spec.Id),
                go.Id, AppSessionLimits.Default)
            {
                Reservation = go.Reservation, Purpose = target.Purpose, RunId = runId, TaskId = target.TaskId, AttemptId = target.AttemptId,
                Under = under, PackageCache = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } packages
                    ? packages : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
            };
            if (Attend != null)
            {
                var attendance = await Attend(request, ct);
                if (attendance == null)
                {
                    journal.EndInvocation(go.Reservation, InvocationState.Interrupted, why: "The person did not start this application check.");
                    await Progress(original, go with { End = AppFact.Cancelled }, null);
                    throw new InvalidOperationException("The application check was not started by the person.");
                }
                request = request with { Attended = attendance };
            }
            ct.ThrowIfCancellationRequested();
            AppSessionReport report;
            IAppDelivery? delivered;
            if (spec.Driver == AppDriverName.Browser)
            {
                // The store also enforces consent. Never use a previously saved choice to
                // authorize capture for another launch, including after a restart.
                var capture = request.Attended?.MaskedFailure == true;
                var records = Artifacts(Now(original));
                if (capture || records.Capture != null)
                {
                    var permission = Must(records.AllowCapture(AppActor.ByPerson("Engineering window"), capture));
                    await Progress(original, go, permission);
                }
                var browser = new AppBrowserDriver(pin, capture);
                report = await host.RunAsync(request, browser.DriveAsync, ct);
                delivered = browser.Delivery;
            }
            else if (spec.Driver == AppDriverName.Desktop)
            {
                var desktop = new AppDesktopDriver(pin);
                report = await host.RunAsync(request, desktop.DriveAsync, ct);
                delivered = desktop.Delivery;
            }
            else if (spec.Driver == AppDriverName.Http)
            {
                var http = new AppHttpDriver(pin);
                report = await host.RunAsync(request, http.DriveAsync, ct);
                delivered = http.Delivery;
            }
            else throw new InvalidOperationException("The approved application driver is unavailable.");
            Observed?.Invoke(report);
            var signed = host.Started(report);
            go = go with { Observed = signed == null ? null : report.Go ?? report.NotWhole };
            var interrupted = ct.IsCancellationRequested || report.Reason == AppSessionReason.Cancelled;
            var end = interrupted ? AppFact.Cancelled : report.Reason ?? report.Completion;
            if (signed != null && delivered is { } delivery)
            {
                var evidence = delivery.Evidence(target, Id(), report, DateTime.UtcNow);
                if (interrupted) evidence = evidence with { Completion = AppCompletion.Interrupted };
                var artifacts = Artifacts(Now(original));
                AppArtifact Keep(string kind, JsonObject data) =>
                    Must(artifacts.Keep(new AppArtifactOffer(kind, go.Id, spec.Id, Encoding.UTF8.GetBytes(data.ToJsonString())) { Spec = spec }));
                if (!interrupted && report.Go != null && delivery is AppBrowserDelivery { Screenshot: { } shot } && artifacts.Capture != null)
                {
                    var picture = artifacts.Keep(new AppArtifactOffer(AppArtifactKind.Screenshot, go.Id, spec.Id, shot)
                        { Spec = spec, MaskedAtCapture = true }).Value;
                    if (picture != null)
                    {
                        await Progress(original, go, picture.Anchor);
                        evidence = evidence with { Artifacts = [new ArtifactRef(picture.Id, picture.Digest)] };
                    }
                }
                var first = Keep(AppArtifactKind.Evidence, evidence.ToJson());
                go = go with { EvidenceFile = first.Id, EvidenceDigest = first.Digest };
                await Progress(original, go, first.Anchor);
                var trace = Keep(AppArtifactKind.Trace, delivery.ToJson());
                go = go with { Evidence = AppEvidenceRef.Of(evidence).Ref, TraceFile = trace.Id, TraceDigest = trace.Digest };
                var ended = report.Go != null && !interrupted
                    ? journal.EndInvocation(go.Reservation, InvocationState.Finished, evidence.EvidenceId, evidence.Fingerprint)
                    : journal.EndInvocation(go.Reservation, InvocationState.Interrupted, why: "The application check was interrupted.");
                await Progress(original, go with { End = end }, trace.Anchor);
                if (!ended.Ok) throw new InvalidOperationException(ended.Message);
            }
            else
            {
                var ended = journal.EndInvocation(go.Reservation, InvocationState.Interrupted, why: "The application check delivered no evidence.");
                await Progress(original, go with { End = end }, null);
                if (!ended.Ok) throw new InvalidOperationException(ended.Message);
                if (signed == null) throw new InvalidOperationException("Application check unavailable (" + end + "). No application failure was inferred.");
            }
            ct.ThrowIfCancellationRequested();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A stop while the owner is looking at the prompt happens before there is a session
            // report. Close this reservation too, without ever inventing a host observation.
            if (Now(original).Applications!.Goes.Any(g => g.Id == go.Id && g.End == null))
            {
                journal.EndInvocation(go.Reservation, InvocationState.Interrupted, why: "Application verification did not finish.");
                await Progress(original, go with { End = ct.IsCancellationRequested ? AppFact.Cancelled : AppFact.Inconclusive }, null);
            }
            throw;
        }
        finally { journal.Release(lease); }
    }

    internal static IReadOnlyList<AppRequirement> Available(List<AppPinned> pins, AppBrowserStatus? browser, AppDesktopStatus? desktop = null)
    {
        var installed = new Dictionary<string, int> { [AppDriverName.Http] = AppHttpDriver.Version };
        if (browser?.Installed == true) installed.Add(AppDriverName.Browser, AppBrowserDriver.Version);
        if (desktop?.Installed == true) installed.Add(AppDriverName.Desktop, AppDesktopDriver.Version);
        var requirements = AppRequirement.Of(pins.Select(p => p.Spec), installed);
        return [.. requirements.Select((r, i) => r.Driver == AppDriverName.Desktop && desktop?.Supports(pins[i]) != true
            ? r with { State = AppAvailable.Unavailable, Why = desktop?.Why ?? AppDesktopPackage.Missing }
            : r.Driver != AppDriverName.Browser || browser?.Supports(pins[i]) == true
            ? r : r with { State = AppAvailable.Unavailable, Why = browser?.Why ?? "Install the approved Playwright and Chromium build with browser cleanup." })];
    }

    private static async Task<IReadOnlyList<AppRequirement>> AvailableAsync(List<AppPinned> pins, CancellationToken ct) =>
        Available(pins, pins.Any(p => p.Spec.Driver == AppDriverName.Browser) ? await AppBrowserPackage.ProbeAsync(ct) : null,
            pins.Any(p => p.Spec.Driver == AppDriverName.Desktop) ? await AppDesktopPackage.ProbeAsync(ct) : null);

    private async Task<AppTarget> Baseline(EngineeringRun original, AppTrusted trusted, List<AppPinned> pins,
        IReadOnlyList<AppRequirement> availability, CancellationToken ct)
    {
        if (!recovered)
        {
            var recoveredSessions = await host.RecoverAsync(ct);
            if (recoveredSessions.Any(s => s.Action is AppRecovery.Quarantined or AppRecovery.Live))
                throw new InvalidOperationException("An earlier application session is still open or could not be cleaned up.");
            foreach (var stopped in Now(original).Applications!.Goes.Where(g => g.End == AppFact.Cancelled && g.Evidence == null))
                journal.EndInvocation(stopped.Reservation, InvocationState.Interrupted, why: "Application verification was interrupted.");
            recovered = true;
        }
        var commit = original.BaseCommit;
        var tree = await CandidateBuilder.TreeOfAsync(repo, commit) ?? throw new InvalidOperationException("The application baseline tree is unavailable.");
        var target = new AppTarget(runId, "baseline", "baseline", CheckPurpose.Baseline, commit, tree, commit, null, null);
        foreach (var pin in pins.Where(p => p.Spec.Required && availability.Any(a => a.Scenario == p.Spec.Id && a.State == AppAvailable.Available)))
        {
            var state = Now(original).Applications!;
            if (state.Goes.Any(g => g.Target == target && g.Identity == pin.Identity)) continue;
            await GoAsync(original, target, trusted, pin, null, ct);
        }
        return target;
    }

    public async Task PreflightAsync(EngineeringRun run, CancellationToken ct = default)
    {
        await lane.WaitAsync(ct);
        try
        {
            var trusted = Trusted();
            var pins = Read(run, trusted);
            await Baseline(run, trusted, pins, await AvailableAsync(pins, ct), ct);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            // Verification asks again under the same reservation rules and reports any unavailable precondition.
        }
        finally { lane.Release(); }
    }

    public Task<ApplicationAssessment> CandidateAsync(EngineeringRun run, EngineeringAttempt attempt, IReadOnlyList<EngineeringEvidence> checks, CancellationToken ct)
    {
        var commit = attempt.InputCommits.Single();
        var tree = EngineeringBehaviour.TreeOf(run, commit) ?? checks.FirstOrDefault()?.TreeId ?? "";
        return Assess(run, new(runId, attempt.TaskId, attempt.AttemptId, CheckPurpose.Candidate, commit, tree, run.BaseCommit, null, null), checks, ct);
    }

    public Task<ApplicationAssessment> LandingAsync(EngineeringRun run, EngineeringLanding landing, IReadOnlyList<EngineeringEvidence> checks, CancellationToken ct) =>
        Assess(run, EngineeringApplications.LandingTarget(run, landing), checks, ct);

    private static async Task<T> Retry<T>(Func<T?> read, CancellationToken ct) where T : class
    {
        for (var n = 0; n < 4; n++)
        {
            if (read() is { } value) return value;
            await Task.Delay(TimeSpan.FromMilliseconds(50 << n), ct);
        }
        throw new InvalidOperationException("The application evidence store is busy. Check the result again.");
    }

    private async Task<(AppTarget Target, List<AppObservation> Observations)> Side(EngineeringRun run, AppTarget target, AppArtifacts artifacts, CancellationToken ct)
    {
        List<AppHostGo> goes = [];
        List<AppObservation> observations = [];
        foreach (var go in run.Applications!.Goes.Where(g => g.Target.Commit == target.Commit))
        {
            if (go.End == null) throw new InvalidOperationException("An application check was interrupted before its proof was saved.");
            if (go.Observed == null) continue;
            var seen = AppHostGo.Of(AppVouchedGo.Of(host, go.Observed, go.Observed.Whole));
            if (seen == null) throw new InvalidOperationException("The application host could not confirm a saved go.");
            goes.Add(seen);
            var delivered = await Retry(() => artifacts.Observation(runId, go.Id, go.Scenario).Value, ct);
            if (delivered.Observation != null) observations.Add(delivered.Observation);
        }
        return (target with { Goes = goes }, observations);
    }

    private async Task<ApplicationAssessment> Assess(EngineeringRun run, AppTarget target, IReadOnlyList<EngineeringEvidence> checks, CancellationToken ct)
    {
        var configuration = EngineeringApplications.Configuration(run)!;
        ApplicationAssessment Signed(ApplicationAssessment result) => result with { Seal = Seal(result) };
        ApplicationAssessment Missing(string why) => Signed(new(configuration, run.PlanRevision, target, [], [], why));
        await lane.WaitAsync(ct);
        try
        {
            if (target.Problem != null || run.Checks.Count == 0 || run.Checks.Any(p => !checks.Any(e => e.ProfileId == p.Id &&
                e.ProfileVersion == p.Version && e.CandidateCommit == target.Commit && e.TreeId == target.Tree && e.Outcome == CheckOutcome.Passed)))
                return Missing("Application checks were not run because the project checks did not establish a usable build.");
            var trusted = Trusted();
            var pins = Read(run, trusted);
            var availability = await AvailableAsync(pins, ct);
            var baseline = await Baseline(run, trusted, pins, availability, ct);
            string Round(AppPinned p) => EngineeringApplications.Digest(new { target, p.Identity, Aside = run.Applications!.SetAside
                .Where(s => run.Applications.Goes.Any(g => g.Id == s.InvocationId && g.Identity == p.Identity)).Select(s => s.DecisionId).ToArray() });

            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var now = Now(run);
                if (configuration != EngineeringApplications.Configuration(now) || now.PlanRevision != run.PlanRevision ||
                    now.Phase == RunPhase.Cancelled) return Missing("The run or approved application checks changed during verification.");
                var state = now.Applications!;
                var artifacts = Artifacts(now);
                var current = await Side(now, target, artifacts, ct);
                var before = await Side(now, baseline, artifacts, ct);
                var asked = pins.Select(p => new AppAsked(p, state.New.Contains(p.Identity), state.Rounds.GetValueOrDefault(Round(p)))).ToList();
                var judged = AppJudge.Judge(new AppJudgeRequest(true, asked, current.Target, current.Observations,
                    before.Target, before.Observations, availability, AppHeld.Of(now)) { SetAside = state.SetAside, StartDidNotRun = state.DidNotRun });
                var next = judged.Scenarios.FirstOrDefault(s => s.Next is AppNext.RunResult or AppNext.RunStarting or AppNext.Wait);
                if (next != null)
                {
                    var pin = pins.Single(p => p.Identity == next.Identity);
                    if (state.Rounds.GetValueOrDefault(Round(pin)) >= AppJudge.MostRounds)
                        return Missing("The limit on attempts to obtain application evidence was reached.");
                    if (next.Next == AppNext.Wait)
                    {
                        await Progress(run, null, null, Round(pin));
                        await Task.Delay(100, ct);
                    }
                    else if (availability.Any(a => a.Scenario == pin.Spec.Id && a.State == AppAvailable.Available))
                        await GoAsync(run, next.Next == AppNext.RunStarting ? baseline : target, trusted, pin, Round(pin), ct);
                    else return Missing("The approved driver isn't available on this machine.");
                    continue;
                }
                List<ApplicationFinding> rows = [];
                foreach (var s in judged.Scenarios)
                {
                    var pin = pins.Single(p => p.Identity == s.Identity);
                    var summary = await Retry(() =>
                    {
                        var read = AppEvidenceRecord.Of(s, current.Target, pin.Spec, artifacts);
                        return read.Proof == AppEvidenceRecord.Unknown ? null : read;
                    }, ct);
                    if (s.Required && (s.State == AppFact.Passed || s.Next == AppNext.Repair) && summary.Proof != AppProofState.Stands)
                        return Missing("Required application proof could not be confirmed.");
                    rows.Add(new(s.Id, s.Identity, s.Required, s.State, s.Next, s.StableKey, s.RedactedExplanation, summary,
                        s.Findings.Any(f => f.Kind == AppFindingKind.New && s.Repair.Assertions.Contains(f.Name))));
                }
                var ids = state.Goes.Where(g => (g.Target == target || g.Target == baseline) && g.Evidence != null &&
                    rows.Any(s => s.Required && s.Identity == g.Identity) && !state.SetAside.Any(d => d.InvocationId == g.Id)).Select(g => g.Id).ToList();
                return Signed(new(configuration, run.PlanRevision, target, rows, ids));
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            return Missing("Application checks unavailable. " + (ex is InvalidOperationException or ArgumentException ? ex.Message : "A required input could not be read."));
        }
        finally { lane.Release(); }
    }
}
