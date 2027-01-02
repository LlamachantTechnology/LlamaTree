using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Teams.Engineering;

internal sealed partial class EngineeringRuns
{
    // There is no child id, alternate base or repository override on EngineeringStart.
    // The journal holder supplies the reservation after validating the retained head.
    internal EngineeringStart RepairStart(EngineeringRun parent, RepairOrder order)
    {
        if (!Enabled || HeldOf(parent.RunId) != null || parent.RunId != order.Intent.ParentRunId ||
            RepairOrder.ConfigurationOf(parent) != order.Configuration ||
            !RunStatus.Over(EngineeringScheduler.Status(parent)) || parent.Phase == RunPhase.Cancelled ||
            EngineeringScheduler.AtWork(parent) != 0)
            throw new ArgumentException("A linked repair needs its finished, saved parent and the approved configuration. Use the current run for a local failure.");
        if (EngineeringFeature.WhyNotLead(order.Lead, teams ?? new TeamStore(null), All) is { } why)
            throw new ArgumentException(why);
        RepairOrder.CheckBudget(parent, order.Allowance, order.Intent.IntentId);
        var template = parent.Copy();
        var limits = template.Limits;
        limits.IndependentReview = true;
        limits.MaxActive = order.Allowance.Sessions;
        limits.BudgetMinutes = order.Allowance.Minutes;
        limits.TokenBudget = order.Allowance.Tokens;
        // The first writer consumes one attempt. Any reserved further attempts can be
        // used by the normal local repair path or for a retry, but never both.
        limits.FixRounds = order.Allowance.Attempts - 1;
        limits.Retries = 0;
        if (limits.MaxActive > MaxSessions || limits.MaxTasks < 1 || limits.TaskMinutes <= 0 || limits.LaunchMinutes <= 0 ||
            template.Roles.Any(role => role.Max < 1))
            throw new ArgumentException("The repair doesn't fit the available roles or session limits.");

        var start = new EngineeringStart(order.Expected, template.Roles, template.Checks, limits, template.Constraints,
            WorkersChoose: !template.AutoAssign, Applications: EngineeringApplications.Configured(parent)
                ? parent.ApplicationChecks?.ForRepair(parent) ?? throw new ArgumentException(EngineeringApplications.Missing) : null);
        ValidateStart(start);
        if (EngineeringBehaviour.Current(parent) is not { } set) return start;
        var sets = new AcceptanceStore(Store);
        if (sets.Changed(parent.RunId, set) is { } changed) throw new ArgumentException(changed);
        var files = set.Files.Select(file => (file.Evaluator, file.Name,
            Text: File.ReadAllText(Path.Combine(sets.FolderOf(parent.RunId, set.Version), file.Name)))).ToList();
        return start with { Acceptance = new AcceptanceStart(set.Kind, set.Command, set.Examples,
            [.. files.Where(f => f.Evaluator).Select(f => (f.Name, f.Text))],
            [.. files.Where(f => !f.Evaluator).Select(f => (f.Name, f.Text))], Why: set.Why) };
    }

    internal EngineeringRun SaveRepair(RepairOrder order, EngineeringStart start)
    {
        var intent = order.Intent;
        lock (starting)
        {
            if (!LinkedRepairs.Reserved(Store, order))
                throw new ArgumentException("This child does not belong to the recorded repair start.");
            var run = NewRun(order.Lead, order.Repository, order.Repository, intent.Head, intent.ChildRunId, start);
            run.Repair = order;
            run.References ??= new();
            run.References.Link = intent.Link;
            run.References.Parent = ParentRef.Of(intent);
            if (Of(intent.ParentRunId)?.Run is not { } parent || !order.Inherited(parent, run))
                throw new ArgumentException("The parent's current examples, checks or application requirements could not be kept for this repair.");
            Store.CreateRepair(run);
            return run;
        }
    }

    internal async Task<EngineeringRun> ActivateRepairAsync(EngineeringRun child)
    {
        EngineeringCoordinator coordinator;
        bool added;
        lock (starting)
        {
            if (!Enabled || child.Repair == null || !LinkedRepairs.Recorded(Store, child))
                throw new ArgumentException("No recorded child matches this repair.");
            added = !runs.TryGetValue(child.RunId, out var existing);
            if (added && EngineeringFeature.WhyNotLead(child.LeadSessionId, teams ?? new TeamStore(null), All) is { } why)
                throw new ArgumentException(why);
            coordinator = existing ?? Add(child);
        }
        if (!added) return coordinator.Run;
        var order = child.Repair;
        var submitted = await coordinator.SendAsync(new SubmitPlan("repair-" + order.Intent.IntentId, 0, order.Plan(child)));
        if (!submitted.Ok)
        {
            // The saved, unplanned child remains the recovery point. No dispatcher was attached.
            lock (starting)
            {
                runs.TryRemove(child.RunId, out _);
                lastBusy.TryRemove(child.RunId, out _);
            }
            await coordinator.DisposeAsync();
            throw new ArgumentException(submitted.Message);
        }
        return Attach(coordinator);
    }
}
