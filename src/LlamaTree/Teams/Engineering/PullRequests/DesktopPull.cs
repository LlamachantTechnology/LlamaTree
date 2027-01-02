using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

// One local run in one window. Creating a watch never links a run or grants write access.
internal sealed partial class DesktopPull(EngineeringStore store, EngineeringCoordinator coordinator,
    GitHubClient client, TimeProvider time, Func<HttpMessageHandler>? writes = null, IGitCredentials? account = null) : IDisposable
{
    private EngineeringRun Run => coordinator.Run;
    private string Repo => Run.RepoIdentity;
    private EngineeringJournal Journal
    {
        get
        {
            var project = new JournalProjects(store.DataFolder).For(Repo, Repo);
            return new(store.DataFolder, project.Key ?? throw new ArgumentException(project.Why), time);
        }
    }
    private PrLocal Local => new(Repo, null, EngineeringJournal.ProjectKey(Repo, Repo), Run.Repair?.Intent.ParentRunId ?? Run.RunId);
    private PullRequestWatch? watch;
    private PrBinding? binding;
    private PrChecksDecision? checks;
    private bool disposed;
    private bool observing;

    private bool Enabled => !disposed && EngineeringFeature.Enabled(store.DataFolder) &&
        new WorkflowOptions(store, Repo).Get().PullRequests;
    private async Task CheckAsync()
    {
        if (!Enabled || Run.Demo != null || Run.Phase == RunPhase.Cancelled)
            throw new ArgumentException("Enable pull requests for this trusted local run.");
        if (await RepoTrust.RefusalAsync(Repo, "read the linked pull request") is { } why)
            throw new ArgumentException(why);
    }

    public async Task<PrBinding> LookupAsync(string url)
    {
        await CheckAsync();
        var answer = await new PullRequestLinker(client).FromUrlAsync(Local, url);
        return answer.Binding ?? throw new ArgumentException(answer.Message);
    }

    private async Task<PrBinding> Resolve(PrLink link, CancellationToken ct)
    {
        await CheckAsync();
        var answer = await new PullRequestLinker(client).ValidateAsync(Local with { LocalRepository = link.LocalRepository }, link, ct);
        return answer.Binding is { } b && b.Link == link ? b : throw new ArgumentException(answer.Message);
    }

    public async Task LinkAsync(PrBinding shown)
    {
        var run = Run;
        if (run.Repair != null || run.References?.Link != null && run.References.Link != shown.Link.Fingerprint)
            throw new ArgumentException("Stop and unlink the existing watch before changing pull requests.");
        var fresh = await Resolve(shown.Link, default);
        if (fresh with { ReadAt = shown.ReadAt } != shown || Run.Version != run.Version)
            throw new ArgumentException("The pull request changed since the preview. Read it again.");
        var journal = Journal;
        var state = journal.Read().State;
        if (state.WatchesLostAt != null || state.Unreconciled || state.Recovered != null)
            throw new ArgumentException("Reconcile the project journal before linking.");
        if (state.Unbegun && !journal.WatchesKnown(JournalPerson.AtControls("Link and observe", JournalActs.WatchesKnown, null, time)).Ok)
            throw new ArgumentException("Acknowledge the initial watch in this project.");
        var done = await coordinator.SendAsync(new LinkPullRequest(Guid.NewGuid().ToString("N"), ReferenceActor.Person,
            run.References?.Revision ?? 0, fresh.Link.Fingerprint, run.References?.Link));
        if (!done.Ok) throw new ArgumentException(done.Message);
        binding = fresh;
        var current = Open();
        if (current.Status.State == PrWatchState.NotStarted) current.Start();
        Summarize(current.Status);
        BeginPolling();
    }

    private PullRequestWatch Open()
    {
        if (!Enabled || Run.References?.Link is not { } key) throw new ArgumentException("Link a pull request first.");
        if (watch != null && watch.Link.Fingerprint == key) return watch;
        var journal = Journal;
        var link = binding?.Link ?? journal.Read().State.Watch(key)?.Link;
        if (link == null || link.Fingerprint != key) throw new ArgumentException("Confirm the original pull request again.");
        var owner = new PullRequestWatchOwner(journal, Guid.NewGuid().ToString("N"));
        var cache = new JournalPageStore(journal, new EngineeringTempStore(store.DataFolder, time), owner);
        watch = new(link, new LinkedPullRequest(new(client), Local with { LocalRepository = link.LocalRepository }),
            new GitHubReads(client, cache, secret: GitHubHostSecret.Kept(store.DataFolder)), owner: owner, time: time);
        return watch;
    }

    private void Summarize(PrWatchStatus status)
    {
        if (Run.References?.Link is not { } key || watch?.Link.Fingerprint != key) return;
        var snapshot = status.Snapshot;
        checks = PullRequestChecks.Decide(PrChecksAsk.Of(status, watch.Link, binding?.Head, binding?.Base, time.GetUtcNow()));
        var journal = Journal.Read().State;
        var uncertain = journal.Actions.Any(a => journal.Note(a.OperationId)?.Link == key &&
            a.Status is DispatchStatus.Dispatched or DispatchStatus.Unknown);
        Run.Workflows.Reading = new(key, checks.State, status.Why ?? checks.Why,
            binding?.Fork == true ? "Publishing is blocked on a fork." :
            "Review the exact change and branch before publishing.", checks.Next,
            snapshot?.Head, snapshot?.Base, status.ObservedAt, uncertain);
    }

    public async Task<PrWatchStatus> RefreshAsync(bool manual = true, CancellationToken ct = default)
    {
        await CheckAsync();
        var current = Open();
        if (current.Status.State == PrWatchState.NotStarted) current.Start();
        var status = await current.RefreshAsync(manual, ct);
        if (status.Snapshot != null && Enabled) binding = await Resolve(current.Link, ct);
        Summarize(status);
        if (manual) BeginPolling();
        return status;
    }

    private void BeginPolling()
    {
        if (observing || !Enabled) return;
        observing = true;
        _ = ObserveUntilClosed(closed.Token);
    }

    private async Task ObserveUntilClosed(CancellationToken ct)
    {
        try
        {
            while (Enabled && watch != null && !ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), time, ct);
                if (!single.Wait(0)) continue;
                try { await PollAsync(ct); }
                finally { single.Release(); }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or HttpRequestException or TimeoutException)
        {
            if (Run.References?.Link is { } key)
                Run.Workflows.Reading = new(key, HostedFact.Unknown, "Refresh unavailable.", "Publishing is blocked.", "Check trust and refresh.");
        }
        finally { observing = false; }
    }

    public async Task PollAsync(CancellationToken ct = default)
    {
        if (!Enabled || watch?.Status is not { State: PrWatchState.Watching, NextRefreshAt: { } due } || due > time.GetUtcNow()) return;
        await RefreshAsync(false, ct);
    }

    private PrPersonAct Click(string act, string? policy = null)
    {
        var ask = Open().Asks(act, policy);
        return PrPersonAct.ByThePerson(JournalPerson.AtControls("Pull request", ask.Act, ask.Subject, time, ask.Seen), ask);
    }

    public void Pause(bool resume)
    {
        var current = Open();
        if (current.Status.State == PrWatchState.NotStarted) current.Start();
        Summarize(resume ? current.Resume(Click(PrActs.Resume)) : current.Pause(Click(PrActs.Pause)));
    }

    public void Dispose()
    {
        disposed = true;
        closed.Cancel();
        activeApi?.Dispose();
        closed.Dispose();
        watch?.Shutdown();
        client.Dispose();
    }
}
