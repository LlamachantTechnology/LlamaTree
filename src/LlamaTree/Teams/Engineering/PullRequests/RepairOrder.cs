using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

// This is a host reading, never a collection of instructions from the PR. The caller supplies
// a fresh G3/G4 assessment and the person's file list and policy at each decision.
internal sealed record RepairReading(PrLink Link, PrSnapshot Snapshot, PrChecksDecision Checks, PrTriage Triage,
    PrFeedbackSorted? Feedback, string Policy, int PolicyVersion, IReadOnlyList<string> AllowedFiles);

internal sealed record RepairAllowance(int Minutes, long Tokens, int Sessions, int Attempts = 1);

/// <summary>One approved change. Only the host's observable criterion enters the worker's brief.
/// The reservation binds that criterion, the selected lead, the parent's checks and all limits.
/// Delivery IDs, the watch sequence and the randomly chosen child id are not the approval.</summary>
internal sealed record RepairOrder(RepairIntent Intent, PullRequestPins Pins, string Repository, string Lead,
    string Expected, string? Profile, RepairAllowance Allowance, string Configuration, string Files)
{
    public static RepairOrder Propose(EngineeringRun parent, string repository, string lead, PullRequestPins pins,
        RepairReading now, FeedbackRef selected, IReadOnlyList<string> scope, string expected, RepairAllowance allowance, int attempt = 1)
    {
        var link = now.Link;
        var snapshot = now.Snapshot;
        if (parent.Repair != null || parent.References?.Parent != null || parent.Phase == RunPhase.Cancelled ||
            parent.Demo != null || parent.References?.Link != link.Fingerprint || link.RunId != null && link.RunId != parent.RunId ||
            !Path.IsPathFullyQualified(repository) || Path.GetFullPath(repository) != parent.RepoIdentity ||
            !PullRequestRefs.Run(parent.RunId) || pins.RunId != parent.RunId || !PullRequestRefs.Id(pins.Id))
            throw new ArgumentException("Choose the original linked run and its own repository and pins.");
        if (string.IsNullOrWhiteSpace(lead) || parent.Checks.Count == 0 || parent.Checks.Any(p => p.Steps.Count == 0) ||
            !parent.Roles.Any(r => r.Reviews && !r.Writes) || string.IsNullOrWhiteSpace(expected) ||
            expected.Length > PlanValidator.MaxCriterion || expected.Any(char.IsControl))
            throw new ArgumentException("A repair needs a local lead, checks, an independent reviewer and an observable acceptance criterion.");
        if (link.Problem != null || link.State != PrLinkState.Confirmed || link.HeadRepositoryId != link.BaseRepositoryId ||
            pins.Source is not { Kind: HeadKind.Branch, Publishable: true, Problem: null } ||
            (pins.Source.HeadRef, pins.Source.BaseRef, pins.Source.Head, pins.Source.Base) != (link.HeadRef, link.BaseRef, pins.Head.Commit, pins.Base.Commit) ||
            (snapshot.Link, snapshot.Head, snapshot.Base) != (link.Fingerprint, pins.Head.Commit, pins.Base.Commit) ||
            snapshot.Lifecycle != PrLifecycle.Open || snapshot.Draft || !PrPolicy.Repairs(now.Policy))
            throw new ArgumentException("A repair needs the same open pull request, head, base and permission. A fork is read-only.");
        if (!now.Checks.Current || now.Checks.Draft || (now.Checks.Link, now.Checks.Head, now.Checks.Base, now.Checks.Snapshot) !=
            (snapshot.Link, snapshot.Head, snapshot.Base, snapshot.Fingerprint))
            throw new ArgumentException("Refresh the pull request and its checks before proposing a repair.");
        var files = scope.Order(StringComparer.Ordinal).ToArray();
        if (files.Length is 0 or > PlanValidator.MaxScopes || files.Any(p => !now.AllowedFiles.Contains(p) || Protected(p)))
            throw new ArgumentException("Choose only individually approved, unprotected files. A change to tooling, tests or policy needs a separate decision.");

        IReadOnlyList<FeedbackRef> findings;
        string? profile = null;
        if (selected.Kind is FeedbackKind.Check or FeedbackKind.Status)
        {
            var failures = now.Triage.Failures.Where(f => f.Ref == selected).ToList();
            if (!now.Triage.Current || now.Triage.Draft || now.Triage.Binding != now.Checks.Binding ||
                failures is not [{ Eligible: true, Hold: null, Profile: { } id, Kind: PrFailureKind.Product or PrFailureKind.Integration } failure] ||
                !failure.Evidence.Contains(PrTriageEvidence.ControlPassed) || !failure.Evidence.Contains(failure.Kind == PrFailureKind.Product
                    ? PrTriageEvidence.ReproducedOnHead : PrTriageEvidence.OnlyCombinedFails) ||
                parent.Checks.Count(p => p.Id == id) != 1)
                throw new ArgumentException("Hold for diagnosis. Reproduce the current failure with one approved local check and a passing control.");
            findings = [selected];
            profile = id;
        }
        else
        {
            var feedback = now.Feedback;
            if (feedback is not { Complete: true, Draft: false } || feedback.Link != snapshot.Link || feedback.Snapshot != snapshot.Fingerprint ||
                feedback.Proposals.Where(p => p.Feedback.Contains(selected)).ToList() is not [var proposal] ||
                proposal.Draft || proposal.Link != snapshot.Link || proposal.Head != snapshot.Head || proposal.Base != snapshot.Base ||
                files.Any(p => !proposal.PermittedFiles.Contains(p) || proposal.Exclusions.Contains(p)) ||
                PullRequestFeedback.Standing(proposal.Feedback, snapshot.Head, snapshot.Base, feedback).State != PrFeedbackState.Current)
                throw new ArgumentException("The request is not actionable as shown. Resolve conflicting or changed feedback first.");
            if (EngineeringBehaviour.Current(parent) is not { } set || !set.Examples.Any(e => e.Expected == expected &&
                parent.Behaviour.LastOrDefault(b => b.Commit == snapshot.Head && AcceptanceRules.Counts(set, b)) is
                    { Outcome: BehaviourOutcome.FailedExpectation, Tree: var tree, Report: { Problem: null, Missing.Count: 0 } report } &&
                tree == pins.Head.Tree && report.Failed.Contains(e.Name)))
                throw new ArgumentException("Keep an example of the agreed requirement and show it failing on this head before making a change.");
            findings = proposal.Feedback.ToArray();
        }
        var intent = new RepairIntent(Guid.NewGuid().ToString("N"), snapshot.Link, snapshot.Head, snapshot.Base,
            findings, files, now.Policy, now.PolicyVersion, parent.RunId, Guid.NewGuid().ToString("N"), [], attempt, RepairOutcome.Reserved, null);
        if (intent.Problem is { } why) throw new ArgumentException(why);
        var order = new RepairOrder(intent, pins, parent.RepoIdentity, lead, expected, profile, allowance, ConfigurationOf(parent),
            EngineeringApplications.Digest(now.AllowedFiles.Order(StringComparer.Ordinal)));
        return order with { Intent = intent with { Reservations = order.Jobs() } };
    }

    internal static string ConfigurationOf(EngineeringRun parent) => EngineeringApplications.Digest(new
    {
        parent.RunId, parent.RepoIdentity, parent.BaseCommit, parent.Checks, parent.Roles, parent.Limits, parent.AutoAssign,
        parent.Constraints, Examples = EngineeringBehaviour.Current(parent), Applications = EngineeringApplications.Configuration(parent)
    });

    private string[] Jobs()
    {
        var key = EngineeringApplications.Digest(new { Intent.Request, Repository, Lead, Expected, Profile, Allowance, Configuration, Files });
        return ["work-" + key, "check-" + key, "review-" + key, "combined-" + key];
    }

    internal bool Matches(RepairIntent intent) => Intent.Request == intent.Request && intent.Reservations.Order().SequenceEqual(Jobs().Order());

    internal void Confirm(EngineeringRun parent, RepairReading now, ProjectProtected protection)
    {
        var current = Propose(parent, Repository, Lead, Pins, now, Intent.Feedback[0], Intent.Scope, Expected, Allowance, Intent.Attempt);
        if (!Matches(Intent) || !current.Matches(Intent) || Intent.Scope.Any(path => Protected(path, protection)))
            throw new ArgumentException("The scope, requirements, finding or permission changed. Keep the work and make a fresh proposal.");
    }

    internal static bool Protected(string path, ProjectProtected? project = null)
    {
        if (PlanValidator.Scope(path, out _) != path || path.EndsWith('/') || PullRequestProtected.DisguisedFor(path, project) != null ||
            PullRequestProtected.GitFolder(path) || PullRequestProtected.Instructions(path) || PullRequestProtected.Ci(path, project) ||
            PullRequestProtected.Build(path, project)) return true;
        var parts = path.ToLowerInvariant().Split('/');
        return parts.Any(p => p is "grader" or "graders" or "evaluator" or "evaluators" or "credentials" or "secrets" or "testpolicy" ||
            p.StartsWith("grader.") || p.StartsWith("evaluator.") || p.StartsWith("credentials.") || p.StartsWith("secrets.") ||
            p.EndsWith(".runsettings") || p.EndsWith(".testsettings") || p.EndsWith(".pem") || p.EndsWith(".key") || p.EndsWith(".pfx"));
    }

    // Reserve the whole slice, even when a job is stopped or the watched head changes. Elapsed
    // time and counted tokens on the original run are charged once. A missing count isn't zero.
    internal static void CheckBudget(EngineeringRun parent, RepairAllowance next, string? reserved = null)
    {
        var limits = parent.Limits;
        var earlier = parent.References?.Children.Where(c => c.IntentId != reserved).ToArray() ?? [];
        if (next.Minutes is < RunBudget.MinMinutes or > RunBudget.MaxMinutes ||
            next.Tokens is < RunBudget.MinTokens or > RunBudget.MaxTokens || next.Sessions < 1 ||
            earlier.Any(c => c.Allowance == null) || RunBudget.Stopped(parent) != null ||
            next.Attempts < 1 || parent.FixRound + earlier.Sum(c => (long)c.Allowance!.Attempts) + next.Attempts > limits.FixRounds ||
            earlier.Sum(c => (long)c.Allowance!.Sessions) + next.Sessions > limits.MaxActive)
            throw new ArgumentException("The repair needs an available attempt, time, tokens and sessions from the original run.");
        if (limits.BudgetMinutes is { } minutes &&
            (parent.StartedAt is not { } began || parent.EndedAt is not { } ended || ended < began ||
                Math.Ceiling((ended - began).TotalMinutes) + earlier.Sum(c => c.Allowance!.Minutes) + next.Minutes > minutes))
            throw new ArgumentException("The original run hasn't enough unreserved time for this repair.");
        var used = RunBudget.Counted(parent);
        if (limits.TokenBudget is { } cap && (used.NotCounted != 0 || (used.Total ?? 0) > cap - earlier.Sum(c => c.Allowance!.Tokens) - next.Tokens))
            throw new ArgumentException("The original run hasn't enough known, unreserved tokens for this repair.");
    }

    internal bool Inherited(EngineeringRun parent, EngineeringRun child)
    {
        if (Configuration != ConfigurationOf(parent) || !child.Limits.IndependentReview ||
            EngineeringApplications.Digest(parent.Checks) != EngineeringApplications.Digest(child.Checks) ||
            EngineeringApplications.Digest(parent.Roles) != EngineeringApplications.Digest(child.Roles) ||
            EngineeringBehaviour.Current(parent)?.Identity != EngineeringBehaviour.Current(child)?.Identity) return false;
        if (!EngineeringApplications.Configured(parent)) return !EngineeringApplications.Configured(child);
        return parent.ApplicationChecks != null && child.ApplicationChecks != null &&
            parent.ApplicationChecks.SameRequirements(parent, child.ApplicationChecks, child);
    }

    internal static bool AttemptsSpent(EngineeringRun run) => run.Repair is { } repair &&
        run.Attempts.Count(a => run.TaskOf(a.TaskId)?.Kind is TaskKind.Implementation or TaskKind.Fix) >= repair.Allowance.Attempts;

    internal PlanProposal Plan(EngineeringRun run) => new()
    {
        Tasks = [new PlannedTask
        {
            Key = "repair", Title = "Correct the reproduced problem within the approved files",
            WriteScopes = [.. Intent.Scope], AllowedRoleIds = [.. run.Roles.Where(r => r.Writes).Select(r => r.Id)],
            Acceptance = [Expected]
        }]
    };
}
