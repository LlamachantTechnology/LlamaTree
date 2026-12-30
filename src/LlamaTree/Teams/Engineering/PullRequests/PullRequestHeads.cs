using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// Brings a pull request's head H and base B into the repository, exactly as they were observed, without touching
/// anything of the person's: not the folder, the index, a stash, a branch, a remote-tracking branch, FETCH_HEAD, a
/// hook or a setting. The fetch goes through a remote the checkout's own settings name, only once the person trusts
/// those settings, with every name checked before git is given it, and writes only refs of LlamaTree's own
/// (<see cref="PullRequestRefs"/>). What came is then held against the observation by full object id; where a ref
/// had moved meanwhile nothing is kept, and whatever was reserved on the observation no longer stands.
/// <para>
/// One of these is one window's. A preparation it is at is held (<see cref="Hold"/>) by a lock file in
/// <paramref name="folder"/>, which every window of the project shares and which is never inside a checkout: a sweep
/// (<see cref="SweepAsync"/>) by another window, or by this one, leaves a held preparation's refs alone.
/// </para>
/// </summary>
/// <param name="folder">Where the locks are kept: the same folder for every window, outside any checkout.</param>
internal sealed partial class PullRequestHeads(string folder, JournalFiles? files = null)
{
    private readonly JournalFiles files = files ?? new JournalFiles();
    private readonly Dictionary<string, IDisposable> held = new(StringComparer.Ordinal);

    private static readonly TimeSpan FetchWithin = TimeSpan.FromMinutes(5);

    /// <summary>
    /// What every git command here is started without: the variables that would point git at another repository than
    /// the folder it is started in, or add settings (<see cref="GitService.RepositoryVariables"/>).
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string?> Here = GitService.RepositoryVariables.ToDictionary(name => name, _ => (string?)null);

    /// <summary>Git in <paramref name="repo"/> and nowhere else, whatever started LlamaTree.</summary>
    internal static Task<GitResult> GitAsync(string repo, IEnumerable<string> args, CancellationToken ct = default, TimeSpan? timeout = null, int? max = null,
        IReadOnlyDictionary<string, string?>? environment = null, string? stdin = null)
    {
        var env = new Dictionary<string, string?>(Here, StringComparer.Ordinal);
        foreach (var (name, value) in environment ?? new Dictionary<string, string?>()) env[name] = value;
        return GitService.RunAsync(repo, args, stdin, ct, max, env, timeout ?? TimeSpan.FromMinutes(2));
    }

    /// <summary>
    /// Why nothing is run in <paramref name="repo"/> for <paramref name="action"/>, or null when it may be: asked
    /// before the first git command that reads the repository's settings, of every operation here that fetches.
    /// </summary>
    internal static async Task<(string? Status, string? Why)> GateAsync(string repo, string action)
    {
        try
        {
            return await RepoTrust.RefusalAsync(repo, action) is { } refusal ? (HeadsStatus.Untrusted, refusal) : (null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return (HeadsStatus.Failed, "Git couldn't be started here.");
        }
    }

    // ---------------------------------------------------------------- which remote

    /// <summary>
    /// The checkout's remote that is the repository <paramref name="binding"/>'s pull request is into: the one whose
    /// address, as git would use it, names that repository on that host. Origin when several do, else the first by
    /// name. Null, with why, when none does, or while the checkout's settings aren't trusted. Nothing is ever fetched
    /// from an address that isn't a remote of the checkout's own.
    /// </summary>
    public static async Task<(string? Remote, string? Why)> RemoteOfAsync(string repo, PrBinding binding, CancellationToken ct = default)
    {
        var gate = await GateAsync(repo, "fetch the pull request's commits");
        if (gate.Status != null) return (null, gate.Why);
        var listed = await GitAsync(repo, ["remote"], ct);
        if (!listed.Ok) return (null, "Git couldn't list this checkout's remotes: " + listed.Error.Trim());
        var fits = new List<string>();
        foreach (var name in listed.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(n => PullRequestRefs.RemoteProblem(n) == null))
        {
            var urls = await GitAsync(repo, ["remote", "get-url", "--all", "--end-of-options", name], ct);
            if (!urls.Ok || urls.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is not [var url]) continue;
            if (PullRequestService.ParseRemote(url) is { IsGitHub: true } host && host.Host == binding.Address.Host
                && GitHubNames.Same(host.Owner, binding.Address.Owner) && GitHubNames.Same(host.Repo, binding.Address.Repo)) fits.Add(name);
        }
        return fits.Count == 0 ? (null, $"No remote of this checkout is {binding.BaseRepository} on {binding.Address.Host}, the repository the pull request is into, so its commits aren't fetched.")
            : (fits.Contains("origin") ? "origin" : fits.Order(StringComparer.Ordinal).First(), null);
    }

    // ---------------------------------------------------------------- a preparation that is being worked at

    private string LockOf(string runId, string id) => Path.Combine(folder, $"pr-{runId}.{id}.lock");

    /// <summary>
    /// Holds the preparation <paramref name="id"/> of <paramref name="runId"/> as one this window is at, until what
    /// is returned is disposed (or the process ends). Null when a window holds it already, this one included.
    /// </summary>
    public IDisposable? Hold(string runId, string id)
    {
        if (!PullRequestRefs.Run(runId) || !PullRequestRefs.Id(id)) throw new ArgumentException("A preparation is named by the app's own ids.");
        var key = runId + "/" + id;
        lock (held)
        {
            if (held.ContainsKey(key)) return null;
            Directory.CreateDirectory(folder);
            if (files.Lock(LockOf(runId, id)) is not { } taken) return null;
            var mine = new Holding(this, key, taken);
            held[key] = mine;
            return mine;
        }
    }

    private bool HeldHere(string runId, string id)
    {
        lock (held) return held.ContainsKey(runId + "/" + id);
    }

    private sealed class Holding(PullRequestHeads owner, string key, IDisposable file) : IDisposable
    {
        private int let;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref let, 1) != 0) return;
            lock (owner.held) owner.held.Remove(key);
            file.Dispose();
        }
    }

    // ---------------------------------------------------------------- fetching

    /// <summary>
    /// Fetches the head and base <paramref name="source"/> names into refs of LlamaTree's own and confirms them: each
    /// ref is at exactly the commit that was observed, each is a commit, and its tree and parents are read. Kept then
    /// as the run's own (<see cref="CandidateBuilder.RetainAsync"/>, under <see cref="PullRequestRefs.HeadName"/> and
    /// <see cref="PullRequestRefs.BaseName"/>), and the refs the fetch wrote are removed again, each only while it is
    /// still what this fetch made it. Never throws for what git does.
    /// </summary>
    /// <param name="id">The preparation's id (<see cref="PullRequestRefs.Id"/>), new for each go.</param>
    /// <param name="beforeFetch">For a test: called after everything was checked and before git fetches.</param>
    public async Task<HeadsFetch> FetchAsync(string repo, string runId, string id, PullRequestSource source, CancellationToken ct = default, Func<Task>? beforeFetch = null)
    {
        static HeadsFetch Not(string status, string message, string? head = null, string? @base = null) => new(status, message, null, head, @base);

        // Names first: nothing is started for one that isn't a name.
        if (!PullRequestRefs.Run(runId) || !PullRequestRefs.Id(id)) return Not(HeadsStatus.Refused, "A preparation is named by the app's own ids.");
        if (source.Problem is { } problem) return Not(HeadsStatus.Refused, problem);
        // Then trust: before the first command that reads this repository's settings.
        var gate = await GateAsync(repo, "fetch the pull request's commits");
        if (gate.Status != null) return Not(gate.Status, gate.Why!);

        var mine = HeldHere(runId, id) ? null : Hold(runId, id);
        if (mine == null && !HeldHere(runId, id)) return Not(HeadsStatus.Busy, "Another window is at this very preparation.");
        try
        {
            // The remote is one the checkout's settings name, with one address: a name they don't have would be taken by git for an address.
            var remotes = await GitAsync(repo, ["remote"], ct);
            if (!remotes.Ok) return Not(HeadsStatus.Failed, "Git couldn't list this checkout's remotes: " + remotes.Error.Trim());
            if (!remotes.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(source.Remote, StringComparer.Ordinal))
                return Not(HeadsStatus.NoRemote, $"This checkout has no remote named {source.Remote}.");
            var urls = await GitAsync(repo, ["remote", "get-url", "--all", "--end-of-options", source.Remote], ct);
            if (!urls.Ok || urls.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length != 1)
                return Not(HeadsStatus.NoRemote, $"The remote {source.Remote} doesn't have exactly one address to fetch from.");
            foreach (var name in new[] { source.HeadRef, source.BaseRef })
                if (!(await GitAsync(repo, ["check-ref-format", name], ct)).Ok) return Not(HeadsStatus.Refused, "Git doesn't take that for a ref's name.");

            if (beforeFetch != null) await beforeFetch();

            var (inHead, inBase) = (PullRequestRefs.Incoming(runId, id, "head"), PullRequestRefs.Incoming(runId, id, "base"));
            // Only the two refs named, into the two refs named, both or neither. Nothing else of the checkout's is
            // written: no FETCH_HEAD, no tag, no remote-tracking branch (an empty --refmap leaves the remote's own
            // refspecs out), nothing pruned, no submodule fetched, no cleanup started. Each source begins "refs/" and
            // follows --end-of-options, so whatever a branch is called, it is a ref's name to git.
            var fetched = await GitAsync(repo,
            [
                "fetch", "--quiet", "--no-tags", "--no-write-fetch-head", "--no-recurse-submodules", "--no-auto-maintenance", "--no-prune", "--no-show-forced-updates",
                "--atomic", "--refmap=", "--end-of-options", source.Remote, $"+{source.HeadRef}:{inHead}", $"+{source.BaseRef}:{inBase}",
            ], ct, FetchWithin, environment: PullRequestService.CredentialEnvironment);
            if (!fetched.Ok)
            {
                if (fetched.TimedOut) return Not(HeadsStatus.TimedOut, fetched.Error);
                // Whether a ref is no longer there is asked of the remote itself, not read out of what git printed.
                var there = await GitAsync(repo, ["ls-remote", "--refs", "--end-of-options", source.Remote, source.HeadRef, source.BaseRef], ct, FetchWithin, environment: PullRequestService.CredentialEnvironment);
                var names = there.Ok ? there.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('\t') is [_, var name] ? name.Trim() : "").ToHashSet(StringComparer.Ordinal) : null;
                return names != null && (!names.Contains(source.HeadRef) || !names.Contains(source.BaseRef))
                    ? Not(HeadsStatus.Gone, $"{(names.Contains(source.HeadRef) ? source.BaseRef : source.HeadRef)} is no longer on {source.Remote}: nothing was fetched, and what was observed of the pull request no longer stands.")
                    : Not(HeadsStatus.Failed, "Git couldn't fetch the pull request's commits: " + fetched.Error.Trim());
            }

            // What the fetch made, read as it is: the object each ref names, before anything is made of it.
            var (rawHead, rawBase) = (await ObjectAtAsync(repo, inHead, ct), await ObjectAtAsync(repo, inBase, ct));
            try
            {
                if (rawHead == null || rawBase == null) return Not(HeadsStatus.Failed, "Git fetched, and what it fetched can't be read back.", rawHead, rawBase);
                if (rawHead != source.Head || rawBase != source.Base)
                    return Not(HeadsStatus.Moved, $"{(rawHead != source.Head ? "The pull request's branch" : "The branch it is into")} moved after it was observed ({GitIds.Short(rawHead != source.Head ? source.Head : source.Base)} then, {GitIds.Short(rawHead != source.Head ? rawHead : rawBase)} now). Nothing is kept of this fetch, and what was reserved on the observation no longer stands: observe the pull request again.", rawHead, rawBase);
                foreach (var commit in new[] { rawHead, rawBase })
                    if ((await GitAsync(repo, ["cat-file", "-t", commit], ct)) is not { Ok: true } type || type.Text.Trim() != "commit")
                        return Not(HeadsStatus.NotCommit, $"{GitIds.Short(commit)} is not a commit.", rawHead, rawBase);

                if (await PinWas(repo, runId, PullRequestRefs.HeadName(id), rawHead, ct) is not { } head || await PinWas(repo, runId, PullRequestRefs.BaseName(id), rawBase, ct) is not { } @base)
                    return Not(HeadsStatus.Failed, "The pull request's commits are here, and couldn't be confirmed and kept for the run.", rawHead, rawBase);
                var common = await GitAsync(repo, ["merge-base", rawHead, rawBase], ct);
                if (common.ExitCode is not (0 or 1)) return Not(HeadsStatus.Failed, "Git couldn't say what the two commits build on: " + common.Error.Trim(), rawHead, rawBase);
                var pins = new PullRequestPins(runId, id, source, head, @base, common.Ok && GitIds.Full(common.Text.Trim()) ? common.Text.Trim() : null);
                return new HeadsFetch(HeadsStatus.Fetched, $"The pull request's head {GitIds.Short(rawHead)} and base {GitIds.Short(rawBase)} are here as they were observed.", pins, rawHead, rawBase);
            }
            finally
            {
                // The fetch's own refs go again, each only while it is still what this fetch made it.
                if (rawHead != null) await GitAsync(repo, ["update-ref", "--no-deref", "-d", inHead, rawHead], CancellationToken.None);
                if (rawBase != null) await GitAsync(repo, ["update-ref", "--no-deref", "-d", inBase, rawBase], CancellationToken.None);
            }
        }
        finally
        {
            mine?.Dispose();
        }
    }

    /// <summary>The object <paramref name="name"/> names, as it is (a tag stays a tag); null when it can't be read.</summary>
    private static async Task<string?> ObjectAtAsync(string repo, string name, CancellationToken ct) =>
        await GitAsync(repo, ["rev-parse", "--verify", "-q", name], ct) is { Ok: true } r && GitIds.Full(r.Text.Trim()) ? r.Text.Trim() : null;

    /// <summary>The parents of <paramref name="commit"/>, in order; null when git can't say.</summary>
    internal static async Task<IReadOnlyList<string>?> ParentsAsync(string repo, string commit, CancellationToken ct = default)
    {
        if (!GitIds.Full(commit)) return null;
        var r = await GitAsync(repo, ["rev-list", "--parents", "-n", "1", commit, "--"], ct);
        return r.Ok && r.Text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var self, .. var parents] && self == commit && parents.All(GitIds.Full) ? parents : null;
    }

    /// <summary>Keeps <paramref name="commit"/> as the run's own under <paramref name="name"/>, with its tree and parents read; null when any of that can't be done.</summary>
    internal static async Task<PinnedCommit?> PinWas(string repo, string runId, string name, string commit, CancellationToken ct = default)
    {
        if (await CandidateBuilder.TreeOfAsync(repo, commit) is not { } tree || await ParentsAsync(repo, commit, ct) is not { } parents) return null;
        var kept = await CandidateBuilder.RetainedAsync(repo, runId, name);
        if (kept != commit && await CandidateBuilder.RetainAsync(repo, runId, name, commit, kept) != null) return null;
        return new PinnedCommit(commit, tree, parents, CandidateBuilder.RefOf(runId, name));
    }

    // ---------------------------------------------------------------- clearing up

    /// <summary>
    /// The commits that <paramref name="run"/>, the <paramref name="actions"/> that were approved and the evidence that is
    /// kept still name, with whatever else is given (<paramref name="more"/>: commits or refs' names): what a sweep is
    /// to leave. Everything a run names counts, whatever became of the go that named it: what is history is still named.
    /// </summary>
    public static IReadOnlySet<string> ReferencedWas(EngineeringRun? run, IEnumerable<ActionIntent>? actions = null, IEnumerable<string>? more = null)
    {
        var named = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? commit) { if (!string.IsNullOrEmpty(commit)) named.Add(commit); }
        if (run != null)
        {
            Add(run.BaseCommit);
            foreach (var t in run.Tasks) Add(t.OutputCommit);
            foreach (var a in run.Attempts) { Add(a.StartCommit); Add(a.OutputCommit); Add(a.FrozenCommit); Add(a.PreparedCommit); }
            foreach (var e in run.Evidence) { Add(e.CandidateCommit); Add(e.BaselineCommit); }
            foreach (var l in run.Landings) { Add(l.Commit); Add(l.Result); Add(l.Tip); Add(l.MovedTo); }
        }
        foreach (var action in actions ?? []) Add(action.Commit);
        foreach (var other in more ?? []) Add(other);
        return named;
    }

    /// <summary>
    /// Removes the refs made here for <paramref name="runId"/> that nothing needs any more, and says of each what
    /// was done. A ref is removed only when all of this holds, looked at again at the moment it goes:
    /// <list type="bullet">
    /// <item>it is one of this code's own for that run, by its whole name (<see cref="PullRequestRefs.Owner"/>): any other ref is not looked at;</item>
    /// <item>no window is at its preparation (<see cref="Hold"/>): the preparation's lock is taken for as long as its refs are gone through;</item>
    /// <item>neither its name nor the commit it points at is in <paramref name="referenced"/>: what a run, an approved action or kept evidence still names;</item>
    /// <item>it still points at the commit it was seen at.</item>
    /// </list>
    /// </summary>
    /// <param name="referenced">Full commit ids and refs' names that are still relied on.</param>
    public async Task<IReadOnlyList<RefSwept>> SweepWas(string repo, string runId, IReadOnlyCollection<string> referenced, CancellationToken ct = default)
    {
        var swept = new List<RefSwept>();
        if (!PullRequestRefs.Run(runId)) return swept;
        var listed = await GitAsync(repo, ["for-each-ref", "--format=%(objectname) %(refname)", PullRequestRefs.IncomingRoot + runId + "/", PullRequestRefs.DisposableRoot + runId + "/", CandidateBuilder.RefRoot + runId + "/"], ct, max: 4 << 20);
        if (!listed.Ok || listed.Truncated) return swept;
        var mine = listed.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim().Split(' ', 2))
            .Where(p => p.Length == 2 && GitIds.Full(p[0])).Select(p => (Commit: p[0], Ref: p[1], Id: PullRequestRefs.Owner(runId, p[1]))).Where(r => r.Id != null);
        foreach (var preparation in mine.GroupBy(r => r.Id!, StringComparer.Ordinal))
        {
            var taken = HeldHere(runId, preparation.Key) ? null : Hold(runId, preparation.Key);
            if (taken == null)
            {
                swept.AddRange(preparation.Select(r => new RefSwept(r.Ref, r.Commit, false, "A window is still at that preparation.")));
                continue;
            }
            using (taken)
                foreach (var r in preparation)
                {
                    if (referenced.Contains(r.Ref) || referenced.Contains(r.Commit)) { swept.Add(new(r.Ref, r.Commit, false, "It is still referenced.")); continue; }
                    var gone = await GitAsync(repo, ["update-ref", "--no-deref", "-d", r.Ref, r.Commit], ct);
                    swept.Add(new(r.Ref, r.Commit, gone.Ok, gone.Ok ? "Nothing needed it any more." : "It was no longer what it was seen to be, so it was left."));
                }
        }
        return swept;
    }
}
