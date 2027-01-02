using System.Text.Json;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
using static LlamaTree.Teams.Engineering.WorkflowRequests;

namespace LlamaTree.Teams.Engineering.PullRequests;

internal sealed partial class DesktopPull
{
    private readonly PullRequestHeadsOptions git = PullRequestHeadsOptions.Default;
    private readonly CancellationTokenSource closed = new();
    private readonly SemaphoreSlim single = new(1, 1);
    // Stop bypasses the work queue, but must apply to the current side of a
    // draft handover. Never hold this across a network read or a delivery.
    private readonly SemaphoreSlim linking = new(1, 1);
    private sealed record Plan(string Kind, WorkflowChoice Options, object Value);
    private sealed record Publication(PublicationTarget Target, PublicationPreview Preview);
    private sealed record Reply(PrBinding Target, ResponsePreview Preview);
    private static string Id() => Guid.NewGuid().ToString("N");

    private object Status()
    {
        var key = Run.References?.Link;
        var state = Journal.Read().State;
        var entry = key == null ? null : state.Watch(key);
        var seen = watch?.Status;
        var actions = state.Actions.Where(a => key != null && state.Note(a.OperationId)?.Link == key).ToArray();
        return new
        {
            repository = binding?.BaseRepository, number = entry?.Link.Number, entry?.Policy, entry?.State,
            link = entry?.Link, head = seen?.Snapshot?.Head ?? binding?.Head, @base = seen?.Snapshot?.Base ?? binding?.Base,
            seen?.ObservedAt, ageSeconds = seen?.Age(time.GetUtcNow())?.TotalSeconds,
            checks = checks?.Checks.Take(100).Select(c => new { name = c.Shown, producer = c.ProducerShown, c.State, c.Standing?.Attempt, c.Standing?.RunId, c.Why }),
            decision = checks?.Why, reviews = seen?.Snapshot?.Approvals.Take(100), threads = seen?.Snapshot?.Threads.Take(100),
            repairs = Run.References?.Children.TakeLast(20).Select(c => new { c.ChildRunId, c.Outcome, c.Allowance }),
            grant = automation?.Status(), actions = actions.TakeLast(20).Select(a => new { a.Operation, a.OperationId, a.Status, a.Commit }),
            uncertain = actions.Any(a => a.Status is DispatchStatus.Dispatched or DispatchStatus.Unknown),
            message = seen?.Why ?? (entry == null ? "Link a pull request to observe checks." : "Refresh for current checks.")
        };
    }

    public async Task<object> RequestAsync(EngineeringRuns runs, WorkflowActions controls, string type, JsonElement msg)
    {
        await CheckAsync();
        var run = Run;
        var options = new WorkflowOptions(store, Repo).Get();
        if (type is "engineering.pr.stop" or "engineering.pr.revoke")
        {
            await linking.WaitAsync();
            try
            {
                var key = Run.References?.Link ?? throw new ArgumentException("No current link.");
                var act = JournalPerson.AtControls("Stop pull request", JournalActs.EndWatch, JournalActs.Ending(key, false), time);
                if (automation != null) automation.Stop(act);
                else if (!Journal.EndWatch(key, "Stopped in the window.", act).Ok) throw new ArgumentException("Review the current watch.");
                watch?.Stop(PrWatchReason.Revoked);
                watch = null;
                checks = null;
                Run.Workflows.Reading = null;
                return Status();
            }
            finally { linking.Release(); }
        }
        if (!single.Wait(0)) throw new ArgumentException("Another action is in progress.");
        try
        {
            WorkflowPreview Show(string kind, object shown, object value) => controls.Show(run, kind, shown, new Plan(kind, options, value));
            switch (type)
            {
                case "engineering.pr.checkRepair":
                case "engineering.pr.assessRepair":
                    return await InspectRepair(runs, msg, type == "engineering.pr.checkRepair", closed.Token);
                case "engineering.pr.inspect": return Status();
                case "engineering.pr.link":
                    var found = await LookupAsync(Field(msg, "url", 600));
                    return Show("link", new { found.Lines, found.Head, found.Base, policy = "Observe only. Read GitHub using this installation." }, found);
                case "engineering.pr.refresh":
                    await RefreshAsync();
                    return Status();
                case "engineering.pr.pause": Pause(false); return Status();
                case "engineering.pr.resume": Pause(true); return Status();
                case "engineering.pr.confirm":
                    var plan = controls.Confirm<Plan>(run, msg);
                    if (plan.Kind != Field(msg, "action") || plan.Options != options) throw new ArgumentException("Review the current settings.");
                    return await Confirm(runs, plan, closed.Token);
                case "engineering.pr.recover":
                    return await Recover(runs, Field(msg, "operation"), closed.Token);
                case "engineering.pr.plan":
                    string action = Field(msg, "action");
                    if (action == "grant") throw new ArgumentException(GrantUse.Unavailable);
                    if (action == "branch")
                    {
                        var pending = await NewBranch(msg);
                        return Show(action, new { pending.BaseRepository, pending.Link.HeadRef, pending.Link.BaseRef, pending.Base,
                            policy = "Prepare a new branch for a draft. Pushing and opening the draft each require another approval." }, pending);
                    }
                    if (action == "policy")
                    {
                        var policy = Field(msg, "policy");
                        if (!PrPolicy.Repairs(policy) && policy != PrPolicy.Observe) throw new ArgumentException("Choose a watch policy.");
                        var asked = Open().Asks(PrActs.Policy, policy);
                        return Show(action, new { Open().Link, policy, note = "This alone starts no repair or publication." }, asked);
                    }
                    var target = await CurrentBinding(closed.Token);
                    if (action is "repair" or "grant")
                        return await PrepareRepair(runs, msg, target, Show, closed.Token);
                    if (action is "reply" or "retry")
                    {
                        using var api = Api(target);
                        var id = Id();
                        var cost = action == "retry" ? new RetryCost(id, Minutes(msg), time.GetUtcNow().UtcDateTime.AddMinutes(2)) : null;
                        var responses = Responses(target, api, cost);
                        var preview = action == "retry" ? await responses.RetryAsync(id, Field(msg, "workflow"), closed.Token) :
                            await responses.ReplyAsync(id, msg.TryGetProperty("thread", out var t) && t.GetString() is { Length: > 0 } tid ? tid : null,
                                new(Field(msg, "finding"), Field(msg, "change"), Field(msg, "checks"), Field(msg, "unsupported"), Field(msg, "remaining")), closed.Token);
                        return Show(action, new { preview.Url, preview.Body, preview.Workflow, preview.Cost, preview.Intent.Expected,
                            target.Head, target.Base }, new Reply(target, preview));
                    }
                    if (action is "push" or "createDraft")
                    {
                        var send = await Target(run, target, Scope(msg), closed.Token);
                        using var api = Api(target);
                        var preview = await Publisher(runs, run, send, api).PreviewAsync(action == "push" ? ActionOperation.Push
                            : ActionOperation.CreateDraft, action == "push" ? Id() : target.Link.PendingOperation ??
                                throw new ArgumentException("Choose the pending branch of a new draft."), closed.Token);
                        return Show(action, new { preview.Repository, preview.Base, preview.Tree, preview.Intent.Commit, preview.Intent.Destination,
                            preview.Intent.Expected, preview.Tests, preview.Parents, preview.Application, preview.Feedback, preview.Exceptions,
                            preview.Diff, preview.Draft, preview.MayStartWorkflow,
                            pushLimits = action == "push" ? GrantUse.Unavailable : null }, new Publication(send, preview));
                    }
                    throw new ArgumentException("Choose a supported pull request action.");
                default: throw new ArgumentException("Unknown pull request action.");
            }
        }
        finally { single.Release(); }
    }

    private async Task<object> Confirm(EngineeringRuns runs, Plan plan, CancellationToken ct)
    {
        JournalPerson Clicked(ActionIntent intent) => JournalPerson.AtControls("Confirm " + plan.Kind, JournalActs.Dispatching,
            JournalActs.Sending(intent.OperationId, intent.Payload), time);
        switch (plan.Value)
        {
            case PrBinding b when plan.Kind == "link":
                await LinkAsync(b);
                return Status();
            case PrBinding b when plan.Kind == "branch":
                await KeepPending(b);
                return Status();
            case PrAsk p when p.Policy != null:
                var current = Open();
                var act = PrPersonAct.ByThePerson(JournalPerson.AtControls("Change watch policy", p.Act, p.Subject, time, p.Seen), p);
                Summarize(current.SetPolicy(act, p.Policy));
                return Status();
            case Publication pub:
                using (var api = Api(pub.Target.Binding))
                    return await Published(pub.Target.Binding.Link,
                        await Publisher(runs, Run, pub.Target, api).SendAsync(pub.Preview, Clicked(pub.Preview.Intent), ct));
            case Reply response:
                using (var api = Api(response.Target))
                    return Result(await Responses(response.Target, api, response.Preview.Cost)
                        .SendAsync(response.Preview, Clicked(response.Preview.Intent), ct));
            default: return await ConfirmRepair(runs, plan.Value, ct);
        }
    }

    private object Result(object result)
    {
        var (state, message) = result switch
        {
            PublicationResult p => (p.Status, p.Message),
            ResponseResult r => (r.Status, r.Message),
            _ => throw new ArgumentException("No result.")
        };
        bool uncertain = state is DispatchStatus.Unknown or DispatchStatus.Dispatched;
        if (Run.References?.Link is { } link)
            Run.Workflows.Reading = new(link, HostedFact.Unknown, "Refresh after the operation.", message,
                uncertain ? "Read the operation again." : "Refresh the pull request.", Uncertain: uncertain);
        return new { state, message, uncertain };
    }

    private async Task<object> Recover(EngineeringRuns runs, string id, CancellationToken ct)
    {
        var b = await CurrentBinding(ct);
        using var api = Api(b);
        var intent = new RemoteActionQueue(Journal, b.Link).Find(id) ?? throw new ArgumentException("Select a saved operation.");
        if (intent.Operation is ActionOperation.Reply or ActionOperation.RetryWorkflow)
            return Result(await Responses(b, api, null).RecoverAsync(id, ct));
        return await Published(b.Link, await Publisher(runs, Run, new(b, "origin", [], null, null), api).RecoverAsync(id, ct));
    }

    private async Task<object> Published(PrLink pending, PublicationResult result)
    {
        if (!result.Confirmed || result.MatchedDraft is not { } confirmed) return Result(result);
        await linking.WaitAsync();
        try
        {
            var run = Run;
            if (!Enabled || run.Repair != null || run.Phase == RunPhase.Cancelled ||
                run.References?.Link != pending.Fingerprint || pending.RunId != run.RunId)
                throw new ArgumentException("Read the draft on its original run.");
            var saved = Journal.ConfirmDraft(pending, confirmed);
            if (!saved.Ok)
                return Result(result with { Message = "Draft recorded. Check the watch before linking. " + saved.Message });
            var linked = await coordinator.SendAsync(new LinkPullRequest(Id(), ReferenceActor.Host,
                run.References.Revision, confirmed.Fingerprint, pending.Fingerprint));
            if (!linked.Ok) throw new ArgumentException("Read back the draft again. " + linked.Message);
            watch?.Shutdown();
            watch = null;
            binding = null;
            checks = null;
            return Result(result with { Message = $"Draft #{confirmed.Number} linked for observation. Refresh for current checks." });
        }
        finally { linking.Release(); }
    }

    private async Task<PrBinding> CurrentBinding(CancellationToken ct)
    {
        var entry = Run.References?.Link is { } key ? Journal.Read().State.Watch(key) : null;
        if (entry == null) throw new ArgumentException("Link a pull request or prepare a draft branch first.");
        return binding = entry.Link.Number == null ? await Pending(entry.Link) : await Resolve(entry.Link, ct);
    }

    private async Task<PrBinding> Pending(PrLink link)
    {
        var remote = await PullRequestLinker.RemoteAsync(Repo, null);
        if (remote.Host is not { Host: "github.com" } h ||
            (await client.RepositoryAsync(h.Host, h.Owner, h.Repo)).Value?.Ref is not { } r ||
            r.NodeId != link.BaseRepositoryId || link.RunId != Run.RunId || link.Problem != null)
            throw new ArgumentException("Check the original GitHub repository and draft branch.");
        return new(link, new(h.Host, h.Owner, h.Repo, 0), "Draft", "", Run.BaseCommit,
            r.FullName, r.FullName, h.Owner, false, false, PrRelation.Base, time.GetUtcNow());
    }

    private async Task<PrBinding> NewBranch(JsonElement msg)
    {
        var remote = await PullRequestLinker.RemoteAsync(Repo, null);
        if (Run.References?.Link != null || Run.Repair != null || remote.Host is not { Host: "github.com" } h ||
            (await client.RepositoryAsync(h.Host, h.Owner, h.Repo)).Value is not { Fork: false } repository)
            throw new ArgumentException("Choose a new feature branch in the original GitHub repository.");
        var repo = repository.Ref.NodeId;
        var link = new PrLink(h.Host, repo, repo, "refs/heads/" + Field(msg, "baseBranch"),
            "refs/heads/" + Field(msg, "featureBranch"), Local.LocalRepository, Run.RunId, null, null, Id());
        if (link.HeadRef == link.BaseRef || link.Problem != null) throw new ArgumentException("Choose a different feature branch.");
        return await Pending(link);
    }

    private async Task KeepPending(PrBinding shown)
    {
        var link = shown.Link;
        var b = await Pending(link);
        if (b with { ReadAt = shown.ReadAt } != shown || Run.References?.Link != null)
            throw new ArgumentException("The draft destination changed.");
        var journal = Journal;
        var state = journal.Read().State;
        if (state.WatchesLostAt != null || state.Unreconciled || state.Recovered != null ||
            state.Unbegun && !journal.WatchesKnown(JournalPerson.AtControls("Prepare branch", JournalActs.WatchesKnown, null, time)).Ok)
            throw new ArgumentException("Review the project journal.");
        var subject = JournalActs.WatchTo(link.Fingerprint, WatchState.Watching, PrPolicy.PublishRepairs);
        var kept = journal.Watch(link, WatchState.Watching, PrPolicy.PublishRepairs,
            how: JournalWrite.ByPerson(JournalPerson.AtControls("Prepare branch", JournalActs.Watch, subject, time)));
        if (!kept.Ok) throw new ArgumentException(kept.Message);
        var done = await coordinator.SendAsync(new LinkPullRequest(Id(), ReferenceActor.Person, Run.References?.Revision ?? 0, link.Fingerprint));
        if (!done.Ok) throw new ArgumentException(done.Message);
        binding = b;
    }

    private static int Minutes(JsonElement msg) => int.TryParse(Field(msg, "minutes", 6), out int n) &&
        n is > 0 and <= RunBudget.MaxMinutes ? n : throw new ArgumentException("Set an explicit time limit in minutes.");

    private static string[] Scope(JsonElement msg)
    {
        var files = Field(msg, "files", 12000).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (files.Length is 0 or > PlanValidator.MaxScopes || files.Any(p => RepairOrder.Protected(p)) || files.Distinct().Count() != files.Length)
            throw new ArgumentException("Choose individual unprotected files, one per line.");
        return [.. files.Order(StringComparer.Ordinal)];
    }
}
