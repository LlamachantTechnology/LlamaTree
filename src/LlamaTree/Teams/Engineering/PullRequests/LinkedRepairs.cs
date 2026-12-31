using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

internal sealed record RepairFinding(FeedbackRef Finding, string Outcome, string Reason);
internal sealed record RepairReport(string? Candidate, string? Review, IReadOnlyList<RepairFinding> Findings, bool Ready);

/// <summary>Local, host-only handoff from a person-approved proposal to the scheduler.
/// Recovery repeats the same delivery with a fresh reading. Neither a replayed reservation nor
/// finding a run on disk constitutes permission to launch it.</summary>
internal sealed class LinkedRepairs(EngineeringRuns runs, PullRequestHeadsOptions options, Action<string>? reached = null)
{
    internal static EngineeringJournal JournalFor(EngineeringStore store, string repository)
    {
        var project = new JournalProjects(store.DataFolder).For(repository, repository);
        return new EngineeringJournal(store.DataFolder, project.Key ?? throw new ArgumentException(project.Why));
    }

    private static JournalState State(EngineeringJournal journal)
    {
        var view = journal.Read();
        if (view.Problem != null || view.State.Unreconciled || view.State.Recovered != null)
            throw new ArgumentException(view.Why ?? "Reconcile the project journal before resuming repairs.");
        return view.State;
    }

    private static JournalAnswer Require(JournalAnswer answer) => answer.Ok ? answer : throw new ArgumentException(answer.Message);

    private static JournalLease Acquire(EngineeringJournal journal) =>
        Require(journal.Acquire(JournalLeases.Repairs, Guid.NewGuid().ToString("N"), TimeSpan.FromMinutes(2))).Lease!;

    private static async Task Note(EngineeringCoordinator parent, ReferenceCommand command)
    {
        var kept = await parent.SendAsync(command);
        if (!kept.Ok) throw new ArgumentException(kept.Message);
    }

    private static Task Outcome(EngineeringCoordinator parent, RepairIntent intent, string outcome) =>
        Note(parent, new ChildOutcome("repair-" + outcome + "-" + intent.IntentId, ReferenceActor.Host, intent.ChildRunId, intent.IntentId, outcome));

    private static bool SameChild(RepairOrder order, EngineeringRun child) =>
        child.RunId == order.Intent.ChildRunId && child.BaseCommit == order.Intent.Head &&
        child.RepoIdentity == order.Repository && child.LeadSessionId == order.Lead &&
        child.References is { Parent: { } parent } refs && refs.Link == order.Intent.Link &&
        (parent.ParentRunId, parent.IntentId, parent.Request, parent.Link) ==
        (order.Intent.ParentRunId, order.Intent.IntentId, order.Intent.Request, order.Intent.Link) &&
        child.Repair is { } held && held.Intent.Fingerprint == order.Intent.Fingerprint && held.Matches(order.Intent);

    internal static bool Reserved(EngineeringStore store, RepairOrder order, bool seen = false)
    {
        var state = State(JournalFor(store, order.Repository));
        var id = order.Intent.IntentId;
        return state.Start(id)?.ChildSeen == seen && state.Repair(id) is { } r &&
            (seen || r.Outcome == RepairOutcome.Started) &&
            (r with { Outcome = RepairOutcome.Reserved, Superseded = null }).Fingerprint == order.Intent.Fingerprint && order.Matches(r);
    }

    internal static bool Recorded(EngineeringStore store, EngineeringRun child)
    {
        try { return child.Repair is { } order && SameChild(order, child) && Reserved(store, order, seen: true); }
        catch (ArgumentException) { return false; }
    }

    private static void Watch(JournalState state, RepairIntent intent)
    {
        if (state.Watch(intent.Link) is not { State: WatchState.Watching } watch || watch.Policy != intent.Policy || !PrPolicy.Repairs(watch.Policy))
            throw new ArgumentException("The watch no longer authorizes this repair. Keep the work and ask for a fresh proposal.");
    }

    private async Task ValidateAsync(RepairOrder order, EngineeringRun parent, RepairReading now, CancellationToken ct)
    {
        order.Confirm(parent, now, options.Project);
        var pins = order.Pins;
        var repo = order.Repository;
        var can = await PullRequestCombinations.BeforeSchedulingAsync(options, repo, pins, HeadsObservation.Of(now.Snapshot), ct);
        if (!can.Proceed) throw new ArgumentException(can.Why);
        foreach (var (pin, name) in new[] { (pins.Head, PullRequestRefs.HeadName(pins.Id)), (pins.Base, PullRequestRefs.BaseName(pins.Id)) })
            if (pin.Ref != CandidateBuilder.RefOf(parent.RunId, name) ||
                await PullRequestHeads.ObjectAtAsync(options, repo, pin.Ref, ct) != pin.Commit ||
                await PullRequestHeads.TreeAsync(options, repo, pin.Commit, ct) != pin.Tree)
                throw new ArgumentException("The approved head or base is no longer retained by this run. Read the pull request again.");
    }

    private EngineeringCoordinator Parent(RepairOrder order)
    {
        var id = order.Intent.ParentRunId;
        if (!runs.Enabled || runs.HeldOf(id) != null || runs.Of(id) is not { } parent)
            throw new ArgumentException("Enable Engineering Runs and open the original saved run first.");
        return parent;
    }

    internal Task<EngineeringRun> ResumeAsync(string parentRunId, string intentId, Func<Task<RepairReading>> latest, CancellationToken ct = default)
    {
        if (!runs.Enabled || runs.Of(parentRunId)?.Run is not { } parent ||
            State(JournalFor(runs.Store, parent.RepoIdentity)).Repair(intentId) is not { } intent || intent.ParentRunId != parentRunId)
            throw new ArgumentException("No reserved repair was found for this parent.");
        return StartAsync(runs.Store.OrderOf(intent), latest, ct);
    }

    internal async Task<EngineeringRun> StartAsync(RepairOrder approved, Func<Task<RepairReading>> latest, CancellationToken ct = default)
    {
        var parent = Parent(approved);
        var journal = JournalFor(runs.Store, parent.Run.RepoIdentity);
        var lease = Acquire(journal);
        try
        {
            var state = State(journal);
            var prior = state.Repairs.FirstOrDefault(r => r.Request == approved.Intent.Request);
            if (prior != null && (!approved.Matches(prior) || prior.Outcome is not (RepairOutcome.Reserved or RepairOutcome.Started)))
                throw new ArgumentException("This delivery already has a different or completed reservation. It cannot start another repair.");
            if (prior == null && state.Repair(approved.Intent.IntentId) != null)
                throw new ArgumentException("Another repair owns this intent id. Its approval is unchanged.");
            var intent = (prior ?? approved.Intent) with { Outcome = RepairOutcome.Reserved };
            var order = prior == null ? approved : runs.Store.OrderOf(prior);
            var id = intent.IntentId;
            async Task ConfirmStart()
            {
                var now = await latest();
                var current = State(journal);
                try
                {
                    Watch(current, intent);
                    order.Confirm(parent.Run, now, options.Project);
                }
                catch (ArgumentException) when (current.Repair(id) is { Outcome: RepairOutcome.Reserved or RepairOutcome.Started })
                {
                    Require(journal.Repair(id, RepairOutcome.Superseded, "The proposal changed before work could start.", new JournalWrite(Under: lease)));
                    if (parent.Run.References?.Children.Any(c => c.IntentId == id) == true)
                        await Outcome(parent, intent, RepairOutcome.Superseded);
                    throw;
                }
                await ValidateAsync(order, parent.Run, now, ct);
            }
            await ConfirmStart();
            var disk = runs.Store.Load().Runs;
            var child = disk.SingleOrDefault(r => r.RunId == intent.ChildRunId);
            var seen = state.Start(id)?.ChildSeen == true;
            if (child != null && (prior == null || !SameChild(order, child) || !order.Inherited(parent.Run, child)) ||
                child == null && (seen || File.Exists(runs.Store.PathOf(intent.ChildRunId))))
                throw new ArgumentException("The reserved child is missing, unreadable or belongs to another repair. No run was replaced.");
            if (seen && child!.PlanRevision > 0)
                return runs.Of(child.RunId)?.Run ?? child;
            if (disk.SingleOrDefault(r => r.RunId == parent.Run.RunId)?.Version != parent.Run.Version)
                throw new ArgumentException("Another window changed this parent. Reopen it before starting work.");
            var start = runs.RepairStart(parent.Run, order);
            if (prior == null) runs.Store.KeepOrder(order);
            var saved = Require(journal.Reserve(intent, new JournalWrite(Under: lease)));
            if (saved.Subject != id) throw new ArgumentException("Another reservation already owns this delivery.");
            reached?.Invoke("reserved");
            var link = ChildRef.Of(intent);
            var reference = link.Ref ?? throw new ArgumentException(link.Problem);
            reference.Allowance = order.Allowance;
            await Note(parent, new LinkChild("repair-link-" + id, ReferenceActor.Host, reference));
            reached?.Invoke("linked");

            if (!seen)
            {
                if (Require(journal.BeginRepair(id, lease)).Subject != intent.ChildRunId)
                    throw new ArgumentException("The journal has reserved another child.");
                reached?.Invoke("begun");
                if (child == null)
                {
                    // Keep independent references for the child's own combination and publication checks.
                    foreach (var (commit, name) in new[] { (intent.Head, PullRequestRefs.HeadName(order.Pins.Id)), (intent.Base, PullRequestRefs.BaseName(order.Pins.Id)) })
                        if ((await PullRequestHeads.PinAsync(options, order.Repository, intent.ChildRunId, name, commit, ct)).Pin == null)
                            throw new ArgumentException("The repair couldn't retain both approved commits.");
                    Require(journal.Renew(lease, intent.Link));
                    child = runs.SaveRepair(order, start);
                    reached?.Invoke("saved");
                }
                Require(journal.RepairChildSeen(id, lease));
                reached?.Invoke("seen");
            }
            await Outcome(parent, intent, RepairOutcome.Started);
            await ConfirmStart();
            Require(journal.Renew(lease, intent.Link));
            ct.ThrowIfCancellationRequested();
            var running = await runs.ActivateRepairAsync(child!);
            reached?.Invoke("started");
            return running;
        }
        finally { journal.Release(lease); }
    }

    private (EngineeringCoordinator Child, RepairOrder Order) Child(string childId)
    {
        if (!runs.Enabled || runs.HeldOf(childId) != null || runs.Of(childId) is not { } child ||
            child.Run.Repair is not { } order || !Recorded(runs.Store, child.Run))
            throw new ArgumentException("Open the recorded repair before checking its result.");
        return (child, order);
    }

    // Use the child's retained refs. G5 ties both its candidate history and the combination to this run.
    internal static PullRequestPins ChildPins(RepairOrder order)
    {
        var id = order.Intent.ChildRunId;
        var pins = order.Pins;
        return pins with
        {
            RunId = id,
            Head = pins.Head with { Ref = CandidateBuilder.RefOf(id, PullRequestRefs.HeadName(pins.Id)) },
            Base = pins.Base with { Ref = CandidateBuilder.RefOf(id, PullRequestRefs.BaseName(pins.Id)) }
        };
    }

    private async Task<string?> CandidateProblem(EngineeringRun run, RepairOrder order, RepairReading reading, CancellationToken ct)
    {
        var parent = Parent(order).Run;
        if (!order.Inherited(parent, run)) return "The checks, examples or required application scenarios have changed.";
        var result = ResultDecision.Of(run);
        if (result is not { Commit: { } candidate, Label: ResultLabel.Verified, Reviews: ReviewFact.Clean } ||
            candidate == order.Intent.Head || !EngineeringApplications.Passed(run))
            return "The repaired commit needs its own passing checks, current examples and independent review.";
        var pins = ChildPins(order);
        var checkedNow = await PullRequestCombinations.BeforeAcceptingAsync(options, run.RepoIdentity, pins,
            candidate, order.Intent.Scope, HeadsObservation.Of(reading.Snapshot), ct: ct);
        if (!checkedNow.Proceed) return checkedNow.Why;
        var diff = await PullRequestHeads.GitAsync(options, run.RepoIdentity,
            ["diff", "--no-ext-diff", "--no-textconv", "--no-renames", "--name-only", "-z", order.Intent.Head, candidate, "--"], ct, max: 1 << 20);
        var paths = diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (!diff.Ok || diff.Truncated || paths.Length == 0 || paths.Any(path => !order.Intent.Scope.Contains(path)))
            return "No complete change within the approved files could be shown.";
        return null;
    }

    // Unlike Land(), the target here is the PR's exact base. Looking at the owner's checked-out
    // branch would give a decision about a different commit.
    internal async Task CheckCombinationAsync(string childId, Func<Task<RepairReading>> latest, CancellationToken ct = default)
    {
        var (child, order) = Child(childId);
        var journal = JournalFor(runs.Store, order.Repository);
        async Task<HeadsObservation?> Current()
        {
            var current = await latest();
            order.Confirm(Parent(order).Run, current, options.Project);
            Watch(State(journal), order.Intent);
            return HeadsObservation.Of(current.Snapshot);
        }
        var reading = await latest();
        await ValidateAsync(order, Parent(order).Run, reading, ct);
        Watch(State(journal), order.Intent);
        var run = child.Run;
        if (await CandidateProblem(run, order, reading, ct) is { } why) throw new ArgumentException(why);
        var candidate = run.CandidateTask()!.OutputCommit!;
        var id = "pr" + Guid.NewGuid().ToString("N");
        var branch = order.Pins.Source.BaseRef["refs/heads/".Length..];
        var begun = await child.SendAsync(new OfferLanding(id, candidate, branch, order.Intent.Base));
        if (!begun.Ok) throw new ArgumentException(begun.Message);
        using var asked = CheckRunner.Begin(CheckPurpose.Landing, CheckPurpose.Target);
        try
        {
            var (landing, evidence) = await PullRequestCombinations.LandingAsync(options, child.Run, ChildPins(order),
                candidate, Current, runs.Store, id, options.Time.GetUtcNow().UtcDateTime, ct: ct);
            await Current();
            landing.RepairRequest = order.Intent.Request;
            var kept = await child.SendAsync(new RecordLanding(landing, evidence, asked.Goes));
            if (!kept.Ok) throw new ArgumentException(kept.Message);
        }
        catch
        {
            await child.SendAsync(new RecordLanding(new EngineeringLanding { Id = id, State = EngineeringLanding.Failed,
                Note = "The approved combination could not be confirmed. Recheck it before proceeding." }, [], asked.Goes));
            throw;
        }
        if (child.Run.Landings.LastOrDefault() is { } last && last.Id == id && EngineeringCombined.Combination(last))
        {
            var review = await child.SendAsync(new RequestLandingReview(id));
            if (!review.Ok) throw new ArgumentException(review.Message);
        }
    }

    internal async Task<RepairReport> AssessAsync(string childId, Func<Task<RepairReading>> latest, CancellationToken ct = default)
    {
        var (child, order) = Child(childId);
        var parent = Parent(order);
        var intent = order.Intent;
        var journal = JournalFor(runs.Store, order.Repository);
        RepairReport Report(string outcome, string reason, bool ready = false) => new(child.Run.CandidateTask()?.OutputCommit,
            ResultDecision.Of(child.Run).Reviews, [.. intent.Feedback.Select(f => new RepairFinding(f, outcome, reason))], ready);

        async Task<RepairReport> Finish(string outcome, string reason)
        {
            var lease = Acquire(journal);
            try
            {
                var recorded = State(journal).Repair(intent.IntentId)!;
                if (recorded.Outcome == RepairOutcome.Started)
                {
                    if (outcome == RepairOutcome.Repaired) Watch(State(journal), intent);
                    Require(journal.Repair(intent.IntentId, outcome, outcome == RepairOutcome.Superseded ? reason : null, new JournalWrite(Under: lease)));
                }
                else if (recorded.Outcome != outcome)
                    return Report(recorded.Outcome, "The earlier disposition is historical. A fresh proposal is required.");
                await Outcome(parent, intent, outcome);
                return Report(outcome, reason, outcome == RepairOutcome.Repaired);
            }
            finally { journal.Release(lease); }
        }

        var saved = State(journal).Repair(intent.IntentId)!;
        if (saved.Outcome is not (RepairOutcome.Started or RepairOutcome.Repaired))
            return await Finish(saved.Outcome, saved.Superseded ?? "The repair ended without a verified change.");
        var first = child.Run;
        var last = first.Landings.LastOrDefault();
        // Capture which review was finished BEFORE reading the PR again.
        var review = last?.CombinedReviews.LastOrDefault(r => r.Finished)?.AttemptId;
        var reading = await latest();
        try
        {
            Watch(State(journal), intent);
            order.Confirm(parent.Run, reading, options.Project);
        }
        catch (ArgumentException)
        {
            return await Finish(RepairOutcome.Superseded, "The pull request, finding, scope or permission changed. Keep the local work and request a fresh proposal.");
        }
        if (first.Phase == RunPhase.Cancelled) return await Finish(RepairOutcome.Stopped, "The repair run was stopped.");
        if (EngineeringScheduler.Status(first) == RunStatus.AcceptedWithException)
            return await Finish(RepairOutcome.Unresolved, "The repair was accepted with an exception. Independent verification is still missing.");
        if (await CandidateProblem(first, order, reading, ct) is { } why)
            return Report(RepairOutcome.Started, why);
        if (last == null || last.RepairRequest != intent.Request || last.Result != first.CandidateTask()?.OutputCommit ||
            last.Tip != intent.Base || last.Branch != order.Pins.Source.BaseRef["refs/heads/".Length..] || last.MovedTo != null ||
            last.MovedOn != null || last.Stands != EngineeringLanding.Done || !last.Takeable)
            return Report(RepairOutcome.Started, "Check the repaired commit against the current pull request base.");
        if (review != null && !(await child.SendAsync(new LandingSeen(last.Id, intent.Base, last.Branch, null, review))).Ok)
            return Report(RepairOutcome.Started, "The combined review could not be confirmed.");
        var run = child.Run;
        var landing = run.Landings.LastOrDefault();
        if (landing == null || landing.Id != last.Id || landing.Unread != null || landing.MovedTo != null || landing.MovedOn != null ||
            landing.Reviews != ReviewFact.Clean || !EngineeringApplications.CanPublish(run, landing) ||
            landing.Commit != landing.Result && (landing.Combined != CombinedReviewState.Valid || landing.Confirmed != review ||
                EngineeringCombined.Unverified(run, landing) != null))
            return Report(RepairOutcome.Started, "The target combination still needs passing checks and independent review.");
        return await Finish(RepairOutcome.Repaired, "The repaired result and its current combination passed their checks and independent review.");
    }
}
