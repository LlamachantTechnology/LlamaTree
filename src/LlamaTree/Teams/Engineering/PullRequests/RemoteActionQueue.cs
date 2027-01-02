using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

// Only an unambiguous rejection, such as the host declining the request before
// applying it, is Refused. An exit code, timeout, 5xx or lost response is Unknown.
internal enum HostDelivery { Sent, Unknown, Refused }

/// <summary>
/// The only turn which can initiate an outward write. The caller prepares the
/// exact transport under the lease, then Dispatching fences the last step.
/// Even a normal transport return needs an independent read of the host.
/// </summary>
internal sealed class RemoteActionQueue(EngineeringJournal journal, PrLink link)
{
    private static void Require(JournalAnswer answer)
    {
        if (!answer.Ok) throw new ArgumentException(answer.Message);
    }

    internal JournalState State()
    {
        var view = journal.Read();
        if (view.Problem != null || view.State.Unreconciled || view.State.Recovered != null)
            throw new ArgumentException("Reconcile the project journal before continuing.");
        return view.State;
    }

    internal ActionIntent? Find(string id)
    {
        var state = State();
        if (state.Action(id) is not { } action) return null;
        if (state.Note(id)?.Link != link.Fingerprint)
            throw new ArgumentException("That operation belongs to another link.");
        return action;
    }

    internal async Task DispatchAsync(ActionIntent intent, JournalPerson? by,
        Func<Task<Func<Task<HostDelivery>>>> prepare, CancellationToken ct, GrantUse? permit = null)
    {
        if (permit == null ? intent.Authorization.Kind != AuthorizationKind.Confirmation || by?.Act != JournalActs.Dispatching ||
            by.Subject != JournalActs.Sending(intent.OperationId, intent.Payload)
            : by != null || intent.Authorization != permit.Authorization || intent.Operation != ActionOperation.Push)
            throw new ArgumentException("Confirm the exact action shown in the window.");
        var acquired = journal.Acquire(JournalLeases.Sender, Guid.NewGuid().ToString("N"), TimeSpan.FromMinutes(2));
        Require(acquired);
        var lease = acquired.Lease!;
        var write = new JournalWrite(Under: lease);
        var id = intent.OperationId;
        try
        {
            Require(journal.Prepare(intent, write, link.Fingerprint));
            if (Find(id) is not { Status: DispatchStatus.Prepared } kept) return;
            if (kept.Payload != intent.Payload) throw new ArgumentException("The approved operation changed.");
            Func<Task<HostDelivery>> send;
            try
            {
                send = await prepare();
                ct.ThrowIfCancellationRequested();
            }
            catch (ArgumentException)
            {
                Require(journal.Settle(id, DispatchStatus.Superseded, how: write));
                throw;
            }
            JournalAnswer Handoff() => journal.Dispatching(id, write with { Watch = link.Fingerprint, By = by });
            var dispatched = permit == null ? Handoff() : permit.Dispatch(intent, Handoff);
            Require(dispatched);
            if (dispatched.Replayed || dispatched.Token == null) return;
            HostDelivery outcome;
            try { outcome = await send(); }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException or HttpRequestException
                or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                outcome = HostDelivery.Unknown;
            }
            if (outcome == HostDelivery.Refused)
                Require(journal.Settle(id, DispatchStatus.Failed, how: write, token: dispatched.Token, hostAnswer: "Host refused"));
            else if (outcome == HostDelivery.Unknown)
                Require(journal.Settle(id, DispatchStatus.Unknown, how: write));
        }
        finally { journal.Release(lease); }
    }

    // Recovery never acquires permission to send. A miss cannot prove refusal.
    internal ActionIntent Reconcile(ActionIntent kept, RemoteReceipt? receipt)
    {
        if (kept.Status is not (DispatchStatus.Dispatched or DispatchStatus.Unknown)) return kept;
        var id = kept.OperationId;
        Require(journal.Settle(id, receipt == null ? DispatchStatus.Unknown : DispatchStatus.Confirmed, receipt));
        return Find(id)!;
    }
}
