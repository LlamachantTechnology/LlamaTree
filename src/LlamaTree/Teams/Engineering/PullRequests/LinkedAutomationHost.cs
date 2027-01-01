namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>Use the same durable child, independent review, target check and sender as a manual repair.
/// The reservation id names both the local child and its one possible push, so restart can look up
/// the original publication without running a second repair or granting another send.</summary>
internal sealed class LinkedAutomationHost(EngineeringRuns runs, LinkedRepairs repairs,
    Func<CancellationToken, Task<AutomationObservation>> observe,
    Func<AutomationReservation, CancellationToken, Task<RepairOrder>> propose,
    Func<CancellationToken, Task<RepairReading>> latest,
    Func<EngineeringRun, CancellationToken, Task<PublicationService>> publication,
    Func<string, CancellationToken, Task>? onStarted = null, IPublicationHost? provider = null) : IAutomationHost
{
    public bool CanBindPush => GrantUse.Supported(provider);
    public Task<AutomationObservation> ObserveAsync(CancellationToken ct) => observe(ct);

    private EngineeringCoordinator Child(string id) => runs.Enabled && runs.HeldOf(id) == null &&
        runs.Of(id) is { Run.Repair: not null } child ? child : throw new ArgumentException("Reopen the saved repair.");

    private async Task WaitFor(string id, Func<EngineeringRun, bool> finished, CancellationToken ct)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Changed(EngineeringRun r)
        {
            if (r.RunId == id && finished(r)) ready.TrySetResult();
        }
        runs.Changed += Changed;
        try
        {
            Changed(Child(id).Run);
            await ready.Task.WaitAsync(ct);
        }
        finally { runs.Changed -= Changed; }
    }

    public async Task<AutomationCandidate> RepairAsync(AutomationReservation reservation, CancellationToken ct)
    {
        if (reservation.Policy == PrPolicy.PublishRepairs && !CanBindPush)
            throw new ArgumentException(GrantUse.Unavailable);
        var next = await propose(reservation, ct);
        var id = reservation.Id;
        var approval = reservation.Observation;
        if (next.Configuration != approval.Profile || next.Allowance != reservation.Allowance ||
            next.Intent.Attempt != reservation.Attempt || next.Intent.Head != reservation.Head ||
            next.Intent.Base != reservation.Base || next.Intent.Policy != reservation.Policy ||
            !next.Intent.Scope.SequenceEqual(reservation.Scope.Order(StringComparer.Ordinal)))
            throw new ArgumentException("The repair no longer matches the reservation.");
        var order = next with { Intent = next.Intent with { ChildRunId = id } };
        async Task<RepairReading> Current()
        {
            var reading = await latest(ct);
            var seen = await observe(ct);
            if (seen with { Paths = approval.Paths } != approval || !seen.Paths.SequenceEqual(approval.Paths) ||
                reading.Snapshot.Head != seen.Head || reading.Snapshot.Base != seen.Base)
                throw new ArgumentException("The approved failure changed.");
            return reading;
        }

        var run = await repairs.StartAsync(order, Current, ct);
        if (run.RunId != id) throw new ArgumentException("This failure already belongs to a saved child.");
        try
        {
            if (onStarted != null) await onStarted(id, ct);
            await WaitFor(id, r => EngineeringScheduler.Status(r) is not (RunStatus.Active or RunStatus.Verifying), ct);
            if (ResultDecision.Of(Child(id).Run).Label != ResultLabel.Verified)
                throw new ArgumentException("Resolve the local repair before continuing.");
            await repairs.CheckCombinationAsync(id, Current, ct);
            await WaitFor(id, r => !r.Tasks.Any(t => t.Kind == TaskKind.CombinedReview && WorkStatus.Held(t.Status)), ct);
            var result = await repairs.AssessAsync(id, Current, ct);
            var candidate = result.Candidate ?? "";
            return new(candidate, [.. order.Intent.Scope], result.Ready, candidate != reservation.Head &&
                ResultDecision.Of(Child(id).Run).Tree != order.Pins.Head.Tree);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (runs.Of(id) is { } child && child.Run.Repair?.Intent.IntentId == order.Intent.IntentId)
                await child.SendAsync(new Cancel(id));
            throw;
        }
    }

    public async Task<PublicationResult> PublishAsync(GrantUse permit, CancellationToken ct) =>
        await (await publication(Child(permit.Id).Run, ct)).PublishApprovedAsync(permit, ct);

    public async Task<PublicationResult> ReconcileAsync(string id, CancellationToken ct) =>
        await (await publication(Child(id).Run, ct)).RecoverAsync(id, ct);
}
