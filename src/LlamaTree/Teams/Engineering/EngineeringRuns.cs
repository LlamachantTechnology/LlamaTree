using System.Collections.Concurrent;

namespace LlamaTree.Teams.Engineering;

/// <summary>Prepares what would land for a run's result <paramref name="candidate"/>, as the go with the id <paramref name="id"/>.</summary>
internal delegate Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> LandingWork(EngineeringRun run, string candidate, string id, CancellationToken ct);

/// <summary>What the person chose for a new run: its goal, who takes part, its limits and its checks. None of it comes from an agent.</summary>
/// <param name="WorkersChoose">Whether someone who writes and is free takes their next task themselves, rather than being given it.</param>
internal sealed record EngineeringStart(string Goal, IReadOnlyList<EngineeringRole> Roles, IReadOnlyList<CheckProfile> Checks, EngineeringLimits? Limits = null,
    IReadOnlyList<string>? Constraints = null, bool WorkersChoose = false, AcceptanceStart? Acceptance = null, bool Demo = false, ApplicationStart? Applications = null);

/// <summary>
/// The engineering runs of one profile: read from disk when LlamaTree starts (and what was under way then held, see
/// <see cref="Restarted"/>), each with the coordinator that takes its commands, and the one place that says which
/// session is in which run. A session is in one team at a time, of either kind, and that's decided here and in
/// <see cref="EngineeringFeature"/>, not by which tools an agent happens to see.
/// </summary>
/// <param name="teams">The fixed workflows' teams, so a session leading or working in one can't lead a run. Null: none (tests).</param>
/// <param name="attach">Called for each run as it's opened or started, to carry out what it needs done (<see cref="EngineeringDispatch"/>).</param>
/// <param name="save">Keeps a run in place of the store, for a test to refuse a save. Null: the store's own.</param>
/// <param name="time">The clock the runs are held to (when one began, what a command is applied at, what a tick looks at). Null: the system's.</param>
internal sealed partial class EngineeringRuns(string dataFolder, TeamStore? teams = null, Action<EngineeringCoordinator>? attach = null, Func<string>? newId = null, Func<EngineeringRun, Task>? save = null, TimeProvider? time = null)
{
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, EngineeringCoordinator> runs = new(StringComparer.Ordinal);
    private readonly Func<string> newId = newId ?? (() => Guid.NewGuid().ToString("N")[..12]);
    private readonly Lock starting = new();
    // The runs share this profile's sessions: one command at a time across them, so none reads another's count mid-change.
    private readonly SemaphoreSlim turn = new(1, 1);
    private readonly ConcurrentDictionary<string, int> lastBusy = new(StringComparer.Ordinal);

    /// <summary>How many sessions all the runs may have at work between them (see <see cref="EngineeringFeature.MaxSessions"/>).</summary>
    public int MaxSessions { get; } = EngineeringFeature.MaxSessions(dataFolder);

    /// <summary>How many sessions have work now, over all of this profile's runs: what is taken of <see cref="MaxSessions"/>.</summary>
    public int Busy => runs.Values.Sum(c => EngineeringScheduler.AtWork(c.Run));

    /// <summary>
    /// When a run lets a session go, the others that have work waiting are told to look again: a place may have come
    /// free for them. Only then, so two waiting runs don't keep waking each other.
    /// </summary>
    private void Freed(EngineeringRun run)
    {
        var busy = EngineeringScheduler.AtWork(run);
        var was = lastBusy.GetValueOrDefault(run.RunId, 0);
        lastBusy[run.RunId] = busy;
        if (busy >= was) return;
        foreach (var other in runs.Values.Where(c => c.Run.RunId != run.RunId && c.Run.Phase == RunPhase.Active && c.Run.Tasks.Any(t => t.Status == WorkStatus.Ready && !TaskKind.ByHost(t.Kind))))
            _ = other.SendAsync(new Tick());
    }

    public EngineeringStore Store { get; } = new(dataFolder);

    private readonly ConcurrentDictionary<string, CancellationTokenSource> landing = new(StringComparer.Ordinal);
    // By run, and never kept: the go at landing that was prepared (or seen to still hold for the branch) since
    // LlamaTree started, and why nothing is offered when what a go came to couldn't be kept.
    private readonly ConcurrentDictionary<string, string> offered = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> unoffered = new(StringComparer.Ordinal);
    // By run, and never kept: why the latest go isn't seen to hold for the branch as it is (read, and moved or not
    // readable), and the folder whose branch the run's result was last checked against or looked at in.
    private readonly ConcurrentDictionary<string, string> unseen = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> targets = new(StringComparer.Ordinal);

    /// <summary>Whether what would land on the person's branch is being prepared for this run now.</summary>
    public bool Landing(string runId) => landing.ContainsKey(runId);

    /// <summary>What is known of a run here and isn't in the run itself: every place that shows the run shows it with this (see <see cref="RunSight"/>).</summary>
    public RunSight Sight(string runId) => new(offered.GetValueOrDefault(runId), unoffered.GetValueOrDefault(runId), Landing(runId), HeldOf(runId), unseen.GetValueOrDefault(runId));

    /// <summary>
    /// Prepares what would land if the run's result were taken onto the branch checked out in <paramref name="folder"/>
    /// (see <see cref="EngineeringLandings"/>), in the background: its checks can take as long as the run's own. One at
    /// a time for a run. From the moment it is asked for, nothing offered before is offered any more: the go is noted
    /// in the run as begun before any of its work, and what it comes to is kept only as that go's. When something of
    /// that can't be kept, the person is still told (<see cref="RunSight.Unoffered"/>), and is offered nothing until
    /// they try again. Throws <see cref="ArgumentException"/> in words for the person when it can't begin. The task
    /// ends when the go is over, however it came out; it doesn't fail.
    /// </summary>
    /// <param name="prepare">Does the preparing, in place of <see cref="EngineeringLandings.PrepareAsync"/> (tests).</param>
    public Task Land(string runId, string folder, CheckRunner checks, LandingWork? prepare = null)
    {
        var coordinator = Of(runId) ?? throw new ArgumentException("That run isn't here any more.");
        if (HeldOf(runId) != null) throw new ArgumentException("This run is held until it can be saved, so nothing is prepared for it.");
        if (EngineeringBoard.Result(coordinator.Run) is not { } result) throw new ArgumentException("This run has no result to take yet.");
        prepare ??= (r, candidate, id, ct) => EngineeringLandings.PrepareAsync(r, candidate, folder, checks, id, DateTime.UtcNow, ct);
        var stop = new CancellationTokenSource();
        if (!landing.TryAdd(runId, stop))
        {
            stop.Dispose();
            throw new ArgumentException("That is already being prepared.");
        }
        // Asked for again, so the branch may not be where it was: what was offered for it is not offered from here on,
        // and no look at the branch that began before this puts anything back (it counts as begun after them all).
        var order = looks.GetOrAdd(runId, _ => new Looks());
        lock (order)
        {
            order.Stands = ++order.Begun;
            offered.TryRemove(runId, out _);
            unoffered.TryRemove(runId, out _);
            unseen.TryRemove(runId, out _);
        }
        targets[runId] = folder;
        Changed?.Invoke(coordinator.Run);
        return Task.Run(async () =>
        {
            string? untold = null;
            try
            {
                untold = await LandAsync(coordinator, result.Commit, folder, newId(), prepare, stop.Token);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                untold = "The result couldn't be checked against your branch, so nothing is offered to take: " + ex.Message + " Try again.";
            }
            finally
            {
                if (untold != null) unoffered[runId] = untold;
                landing.TryRemove(runId, out _);
                stop.Dispose();
                Changed?.Invoke(coordinator.Run);
            }
        });
    }

    /// <summary>
    /// One go at landing, from noting it as begun to keeping what it came to. Null when the run itself says how it came
    /// out; else what the person is to be told because the run couldn't be made to say it.
    /// </summary>
    private async Task<string?> LandAsync(EngineeringCoordinator coordinator, string candidate, string folder, string id, LandingWork prepare, CancellationToken ct)
    {
        var runId = coordinator.Run.RunId;
        var (tip, branch) = await EngineeringLandings.WhereAsync(folder, ct);
        var begun = await coordinator.SendAsync(new OfferLanding(id, candidate, branch, tip ?? ""));
        if (!begun.Ok)
            return $"LlamaTree couldn't note that it was about to check the result against your branch, so it didn't begin, and nothing is offered to take: {begun.Message} Try again once that is put right.";

        string failure;
        // Each go at the checks made for this is noted with what it was for: the branch as it stands first, then what would land.
        using var asked = CheckRunner.Begin(CheckPurpose.Landing, CheckPurpose.Target);
        try
        {
            var (made, evidence) = await prepare(coordinator.Run, candidate, id, ct);
            made.Id = id;
            // The branch once more, before anything is offered for it: what was prepared is for the branch as it was read then.
            var (now, on) = made.Takeable ? await EngineeringLandings.WhereAsync(folder, ct) : (made.Tip, made.Branch);
            if (now != made.Tip || on != made.Branch)
                failure = $"Your branch moved while this was being prepared (it was at {Short(made.Tip)} and is at {Short(now)} now), so what was prepared isn't offered. Check it against your branch again.";
            else
            {
                var kept = await coordinator.SendAsync(new RecordLanding(made, evidence, asked.Goes));
                if (kept.Ok)
                {
                    // Kept. The branch is looked at once more, now that nothing is left to be done for this go: it was
                    // last read before the save, which takes its time, and a command is given only for a branch seen
                    // where it was checked after that. Moved meanwhile or not readable: kept as what it came to, and not offered.
                    if (made.Takeable && coordinator.Run.Landings.LastOrDefault() is { State: EngineeringLanding.Done } last && last.Id == id)
                        await SeeAsync(runId, last, folder, own: true);
                    return null;
                }
                failure = (made.Outcome == LandingOutcome.Unknown ? made.Note + " " : "") + "What this check against your branch came to couldn't be kept, so it isn't offered: " + kept.Message;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure = "It couldn't be prepared: " + ex.Message;
        }
        // It failed, or what it came to wasn't kept. That much is kept when it can be, so that the run itself says
        // nothing is offered; when even that can't be, the person is told all the same.
        var ended = await coordinator.SendAsync(new RecordLanding(new EngineeringLanding { Id = id, State = EngineeringLanding.Failed, At = DateTime.UtcNow, Note = failure }, [], asked.Goes));
        return ended.Ok ? null : $"{failure} That couldn't be kept with the run either, so nothing is offered to take until it is tried again: {ended.Message}";
    }

    private static string Short(string? commit) => commit is { Length: > 0 } ? commit[..Math.Min(10, commit.Length)] : "no commit LlamaTree could read";

    /// <summary>
    /// Looks at the person's branch again for a go at landing that was kept as done: it is the one to take only once
    /// it is seen that the branch in <paramref name="folder"/> is still where that go checked it. Called when LlamaTree
    /// has started again and whenever the run is about to be shown to be acted on. It reads, and changes nothing kept.
    /// </summary>
    public async Task RevalidateAsync(string runId, string folder)
    {
        targets[runId] = folder;
        if (Of(runId) is not { } coordinator || Landing(runId) || HeldOf(runId) != null) return;
        if (coordinator.Run.Applications != null && coordinator.Run.Landings.Count == 0 && EngineeringBoard.Result(coordinator.Run) != null)
        {
            var run = coordinator.Run;
            var order = looks.GetOrAdd(runId, _ => new Looks());
            long at;
            lock (order) at = ++order.Begun;
            using var stop = new CancellationTokenSource(LookWithin);
            string? tip;
            try { tip = (await Where(folder, stop.Token).WaitAsync(stop.Token)).Tip; }
            catch (Exception ex) when (ex is not OutOfMemoryException) { tip = null; }
            const string moved = "Your branch moved or could not be read. Check the application against the branch again.";
            var changed = false;
            lock (order)
            {
                if (at < order.Stands || !ReferenceEquals(run, coordinator.Run) || Landing(runId)) return;
                order.Stands = at;
                if (tip == run.BaseCommit)
                    changed = unoffered.TryRemove(new KeyValuePair<string, string>(runId, moved));
                else if (!unoffered.ContainsKey(runId)) changed = unoffered.TryAdd(runId, moved);
            }
            if (changed) Changed?.Invoke(run);
            return;
        }
        if (EngineeringBoard.Offer(coordinator.Run) is not { Latest: { Takeable: true, Stands: EngineeringLanding.Done } latest }) return;
        var (was, why) = (offered.GetValueOrDefault(runId), unseen.GetValueOrDefault(runId));
        await SeeAsync(runId, latest, folder);
        if (offered.GetValueOrDefault(runId) != was || unseen.GetValueOrDefault(runId) != why) Changed?.Invoke(coordinator.Run);
    }

    /// <summary>
    /// The same look, at the branch the run's result was last checked against or looked at in: for whoever is about to
    /// say what there is to take without the window having asked (the lead's tool, the record). What was seen of the
    /// branch some time ago is never what they pass on.
    /// </summary>
    public Task RevalidateAsync(string runId) => targets.TryGetValue(runId, out var folder) ? RevalidateAsync(runId, folder) : Task.CompletedTask;

    /// <summary>
    /// Reads the branch in <paramref name="folder"/> and notes whether <paramref name="latest"/> holds for it as it is:
    /// the one to take when the branch is where that go checked it, and otherwise not, with why (it has moved, or it
    /// couldn't be read). A read that fails never leaves what was seen before standing.
    /// </summary>
    /// <param name="own">Whether this is the go itself looking, at its end; any other look gives way to a go that is under way.</param>
    /// <summary>Reads where a folder's branch is, in place of <see cref="EngineeringLandings.WhereAsync"/>: for a test whose folder can't be read.</summary>
    internal Func<string, CancellationToken, Task<(string? Tip, string? Branch)>> Where { get; set; } = (folder, ct) => EngineeringLandings.LookAsync(folder, ct);

    /// <summary>
    /// How long one look at a branch may take in all. Looks at a run's branch are made one at a time, and the run's
    /// status, its record and a request for a review each wait for theirs: a read that never came back (a Git that
    /// hangs on a lock, or on a drive that went away) would hold them all. Past this the look is one that couldn't
    /// read the branch: what it started is told to stop, nothing is offered, and the next look has its turn.
    /// The time a look waits for its turn behind another is part of it: a look whose time runs out before its turn
    /// comes has read nothing, and is one that couldn't read the branch too. Taken as it is when the look is asked for.
    /// </summary>
    internal TimeSpan LookWithin { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The looks at one run's branch. Two can be asked for at once (the window asks, the lead's tool asks, a review
    /// comes in), and they are made one at a time: a look begins, reads the branch and says what it found before the
    /// next begins, so the order they are numbered in is the order they read the branch in, and what stands is what
    /// the look that read it last found. Were a look numbered before it waited its turn, one asked for first could
    /// read the branch last and have what it read thrown away for what an earlier read had found.
    /// </summary>
    private sealed class Looks
    {
        /// <summary>How many looks have begun; a look's number is this as it began.</summary>
        public long Begun;
        /// <summary>The number of the look whose finding stands now.</summary>
        public long Stands;
        /// <summary>One look at a time, from before it reads the branch until it has said what it found: what it read, what it tells the run and what is offered here are of the same look.</summary>
        public readonly SemaphoreSlim Turn = new(1, 1);
    }

    private readonly ConcurrentDictionary<string, Looks> looks = new(StringComparer.Ordinal);

    private async Task SeeAsync(string runId, EngineeringLanding latest, string folder, bool own = false)
    {
        (string? Tip, string? Branch) where;
        string? trouble = null;
        var order = looks.GetOrAdd(runId, _ => new Looks());
        // The time this look has in all, from here: waiting for its turn counts as much as reading the branch does.
        var (within, began) = (LookWithin, time.GetTimestamp());
        TimeSpan Left() => within - time.GetElapsedTime(began);
        // One look at a time, from before it reads the branch to after it has said what it found: the look that reads
        // the branch last is then the one that says so last, whichever was asked for first. The read is short, and is
        // off the run's own turn.
        var mine = false;
        if (Left() is var wait && wait > TimeSpan.Zero)
        {
            using var patience = new CancellationTokenSource(wait, time);
            try
            {
                await order.Turn.WaitAsync(patience.Token);
                mine = true;
            }
            catch (OperationCanceledException) { /* its time ran out behind another look */ }
        }
        if (!mine)
        {
            // It never had its turn, so it read nothing: a look that couldn't read the branch, as one whose read
            // hangs is. It is numbered now, after the look it waited behind, and says so in that look's place:
            // nothing is offered until a look that reads the branch finds it where it was checked.
            long late;
            lock (order) late = ++order.Begun;
            await SawAsync(runId, latest, own, order, late, (null, null), $"another look at your branch was still under way after {within.TotalSeconds:0} s", null);
            return;
        }
        try
        {
            long number;
            lock (order) number = ++order.Begun;
            // A review of what this go combined that is in now, before the branch is read: the only one this look can make count.
            var review = Of(runId)?.Run.Landings.FirstOrDefault(l => l.Id == latest.Id)?.CombinedReviews.LastOrDefault(r => r.Finished)?.AttemptId;
            try
            {
                // A folder that isn't there any more has no branch to read: said, not left to Git to say or not.
                if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"The folder {folder} isn't there.");
                using var limit = new CancellationTokenSource();
                var reading = Where(folder, limit.Token);
                // What is left of its time after it waited for its turn; none left is a read that didn't answer.
                try { where = await reading.WaitAsync(Left() is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero, time); }
                catch (TimeoutException) when (!reading.IsCompleted)
                {
                    limit.Cancel();   // Git, if it is still there, is ended
                    _ = reading.ContinueWith(late => late.Exception, TaskScheduler.Default);   // whatever it comes to later is nobody's
                    throw new TimeoutException($"Git didn't answer within {within.TotalSeconds:0} s");
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { (where, trouble) = ((null, null), ex.Message); }
            await SawAsync(runId, latest, own, order, number, where, trouble, review);
        }
        finally
        {
            order.Turn.Release();
        }
    }

    /// <summary>
    /// What one look found, said: to the run (where a review of what was combined was asked for) and in what is
    /// offered here, as one. Nothing is said by a look that began before the one whose finding stands.
    /// </summary>
    private async Task SawAsync(string runId, EngineeringLanding latest, bool own, Looks order, long number, (string? Tip, string? Branch) where, string? trouble, string? review)
    {
        // Whether this look is still the latest to have said anything; it is from here on when it is.
        bool Latest()
        {
            if (order.Stands > number) return false;
            order.Stands = number;
            return true;
        }
        // Asked for anew meanwhile: that go decides, and its own look at its end is not put behind this one.
        if (!own && Landing(runId)) return;
        lock (order) if (!Latest()) return;
        // What was seen is kept with the run, whatever it was and whether or not a review of what was combined was
        // ever asked for: moved (to another commit, or to another branch at the same one), a review is of something
        // that won't land, and none is given out for it; not readable, a review isn't counted while that lasts; where
        // it was, a review that was in before this look counts from here on.
        var reviewed = Of(runId);
        if (trouble == null && where.Tip == latest.Tip && where.Branch == latest.Branch)
        {
            // The run is told first: until it is offered here nothing more is said than before. A go asked for
            // while the run was being told has taken back everything offered, and this doesn't put it there again.
            if (reviewed != null) await reviewed.SendAsync(new LandingSeen(latest.Id, where.Tip, where.Branch, null, review));
            lock (order)
            {
                if (!Latest()) return;
                offered[runId] = latest.Id;
                unseen.TryRemove(runId, out _);
            }
            return;
        }
        // Not offered any more from before the run is told: whoever is told the run changed (its review no longer
        // counts) is shown it with nothing to take, never with the command for the branch as it was.
        lock (order)
        {
            if (!Latest()) return;
            offered.TryRemove(runId, out _);
            unseen[runId] = trouble != null
                ? $"LlamaTree couldn't read your branch just now ({trouble}), so what was checked for it as it was at {Short(latest.Tip)} isn't offered. Check it against your branch again."
                : $"Your branch has moved since the result was checked against it (it was at {Short(latest.Tip)}{(latest.Branch != null ? " on " + latest.Branch : "")}, and is at {Short(where.Tip)}{(where.Branch != null ? " on " + where.Branch : "")} now), so what was checked for it as it was isn't offered. Check it against your branch again.";
        }
        if (reviewed != null) await reviewed.SendAsync(new LandingSeen(latest.Id, where.Tip, where.Branch, trouble ?? (where.Tip == null ? "no commit could be read there" : null), null));
    }

    // A displayed take is a snapshot. Re-read the branch before returning any command for the clipboard.
    public async Task<string> ConfirmTakeAsync(string runId, string folder, string shown)
    {
        var coordinator = Of(runId) ?? throw new ArgumentException("This run is no longer open.");
        using var stop = new CancellationTokenSource(LookWithin);
        var (tip, branch) = await Where(folder, stop.Token).WaitAsync(stop.Token);
        var run = coordinator.Run;
        if (!EngineeringApplications.Configured(run) || !EngineeringApplications.CanConfirm(run, shown, tip, branch) ||
            EngineeringBoard.Offer(run, Sight(runId))?.Command is not { } command || !ReferenceEquals(run, coordinator.Run))
            throw new ArgumentException("The branch, result or its application evidence changed. Check the branch again before taking the result.");
        return command;
    }

    private readonly ConcurrentDictionary<string, string> trouble = new(StringComparer.Ordinal);

    /// <summary>What is keeping a run from going on that isn't in the run itself (it can't be saved), in words for the person; null when nothing is.</summary>
    public string? TroubleOf(string runId) => trouble.GetValueOrDefault(runId);

    /// <summary>Notes, or with null clears, what is keeping a run from going on, and tells whoever shows it.</summary>
    public void Troubled(string runId, string? what)
    {
        if (what == null ? !trouble.TryRemove(runId, out _) : trouble.TryGetValue(runId, out var was) && was == what) return;
        if (what != null) trouble[runId] = what;
        if (Of(runId) is { } c) Changed?.Invoke(c.Run);
    }

    /// <summary>Whether the preview is on for this profile. Off, no run is started; those there already can still be read and stopped.</summary>
    public bool Enabled => EngineeringFeature.Enabled(dataFolder);

    /// <summary>The run as the window shows it: all of it, with what is known of it here and not in the run itself.</summary>
    public System.Text.Json.Nodes.JsonObject PageOf(EngineeringRun run)
    {
        var page = EngineeringBoard.Page(run, Sight(run.RunId));
        // The third number beside the run's own two: the sessions all of this profile's runs share, and how many have work now.
        (page["concurrency"]!["profileCapacity"], page["concurrency"]!["profileBusy"]) = (MaxSessions, Busy);
        if (TroubleOf(run.RunId) is { } trouble) page["trouble"] = trouble;
        if (Landing(run.RunId)) page["landing"] = true;
        if (HeldOf(run.RunId) == null && EngineeringApplications.Choices(run) is { } choices) page["applicationChoices"] = choices;
        if (run.ApplicationChecks?.Pending is { } ask)
            page["applicationPrompt"] = new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = ask.Id, ["commit"] = ask.Commit, ["scenario"] = ask.Scenario, ["purpose"] = ask.Purpose,
                ["browser"] = ask.Browser,
            };
        return page;
    }

    /// <summary>The lead's Run panel for the run, as <see cref="PageOf"/> is its page.</summary>
    public System.Text.Json.Nodes.JsonObject PanelOf(EngineeringRun run) => EngineeringBoard.Panel(run, Sight(run.RunId));

    /// <summary>The run's record as it is to be written down: the branch is looked at first, so what the record says there was to take is not what was last seen some time ago.</summary>
    public async Task<System.Text.Json.Nodes.JsonObject> RecordAsync(string runId, DateTime now)
    {
        var coordinator = Of(runId) ?? throw new ArgumentException("That run isn't here any more.");
        await RevalidateAsync(runId);
        return RecordOf(coordinator.Run, now);
    }

    /// <summary>As <see cref="RecordAsync(string, DateTime)"/>, for the branch in <paramref name="folder"/>: what is written down is the run as it is after that look, never as it was before it.</summary>
    public async Task<System.Text.Json.Nodes.JsonObject> RecordAsync(string runId, string folder, DateTime now)
    {
        var coordinator = Of(runId) ?? throw new ArgumentException("That run isn't here any more.");
        await RevalidateAsync(runId, folder);
        return RecordOf(coordinator.Run, now);
    }

    /// <summary>The run's record, as <see cref="PageOf"/> is its page.</summary>
    public System.Text.Json.Nodes.JsonObject RecordOf(EngineeringRun run, DateTime now) => EngineeringRecord.Build(run, reference => Store.ReadArtifact(run.RunId, reference), now, Sight(run.RunId));

    // ---------------------------------------------------------------- a run that couldn't be saved when it was opened

    private readonly ConcurrentDictionary<string, string> held = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim recovering = new(1, 1);

    /// <summary>
    /// Why a run is held, in words for the person; null when it isn't. A run is held when LlamaTree read it and then
    /// couldn't save that it had started again (<see cref="Restarted"/>): it stays known here exactly as it was kept,
    /// so its sessions are still its own and nobody else's, and it takes no command, has nothing carrying out its
    /// work and shows nothing to decide, until <see cref="RecoverAsync"/> gets it saved.
    /// </summary>
    public string? HeldOf(string runId) => held.GetValueOrDefault(runId);

    private void Hold(EngineeringCoordinator coordinator, string? why)
    {
        var text = "LlamaTree couldn't save this run when it opened it again, so it is held as it was kept: nothing is given out, nothing handed in is taken and nothing can be decided or taken from it until it can be saved. "
            + (why ?? "") + " Nothing of it was changed or lost. Once that is put right, have it tried again.";
        held[coordinator.Run.RunId] = text;
        coordinator.Hold(text);
    }

    /// <summary>
    /// Tries again to open a run that is held: once it can be saved it is opened as any run is, and what carries out
    /// its work is attached to it, once, however many ask at the same moment and however often it was tried before.
    /// Null when the run is open (now, or already); else why it is still held, in words for the person.
    /// </summary>
    public async Task<string?> RecoverAsync(string runId)
    {
        if (Of(runId) is not { } coordinator) return "That run isn't here any more.";
        await recovering.WaitAsync();
        try
        {
            if (HeldOf(runId) == null) return null;   // opened meanwhile: nothing is attached a second time
            var opened = await coordinator.SendAsync(new Restarted());
            if (!opened.Ok)
            {
                Hold(coordinator, opened.Message);
                Changed?.Invoke(coordinator.Run);
                return HeldOf(runId);
            }
            held.TryRemove(runId, out _);
            coordinator.Hold(null);
            attach?.Invoke(coordinator);
        }
        finally
        {
            recovering.Release();
        }
        Changed?.Invoke(coordinator.Run);
        return null;
    }

    public IReadOnlyList<EngineeringRun> All => [.. runs.Values.Select(c => c.Run)];

    public EngineeringCoordinator? Of(string runId) => runs.GetValueOrDefault(runId);

    /// <summary>Raised after any run changed, with the run as it now is.</summary>
    public event Action<EngineeringRun>? Changed;

    /// <summary>
    /// Opens every run kept on disk. Call once, before any agent's call is taken: until then nobody is known to be in
    /// a run. What couldn't be opened, in words for the person. A run that was read and then couldn't be saved is
    /// among them, and is held (<see cref="HeldOf"/>).
    /// </summary>
    public async Task<List<string>> OpenAsync()
    {
        var (found, problems) = Store.Load();
        foreach (var run in found)
        {
            // Between creation and the saved initial plan, only the fenced repair path can resume it.
            if (run.Repair != null && run.PlanRevision == 0) continue;
            if (run.Repair != null && !PullRequests.LinkedRepairs.Recorded(Store, run))
            {
                problems.Add($"Repair {run.RunId} has no matching recorded start. Its files were kept and no sessions were started.");
                continue;
            }
            var coordinator = Add(run);
            // It takes nothing from anyone until it has been told that LlamaTree started again, and that was saved.
            coordinator.Hold("LlamaTree is still opening this run.");
            // Whatever was under way when LlamaTree closed is held until someone has looked: nothing starts twice.
            var opened = await coordinator.SendAsync(new Restarted());
            if (opened.Ok)
            {
                coordinator.Hold(null);
                attach?.Invoke(coordinator);
                continue;
            }
            // Not saved, so not opened: it stays here as it was kept (its sessions are still its own), held, with
            // nothing attached to carry out its work, until it can be saved (RecoverAsync).
            Hold(coordinator, opened.Message);
            problems.Add($"The engineering run {run.RunId} couldn't be reopened: {opened.Message}");
        }
        return problems;
    }

    // ---------------------------------------------------------------- time

    /// <summary>How often the runs' clocks are looked at.</summary>
    public static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(30);

    private System.Threading.Timer? clock;

    /// <summary>Starts looking at the runs' clocks, so a worker past its time is stopped and its task held for the person. Call once.</summary>
    public void KeepTime() => clock ??= new System.Threading.Timer(_ => _ = TickAsync(), null, TickEvery, TickEvery);

    /// <summary>
    /// Tells each run under way whose worker is past its time that it is (see <see cref="Tick"/>), and each that has
    /// reached its budget by the clock or by what is counted with nothing else happening in it: a writer that is
    /// quietly at work sends no command, and the budget is the run's, not a command's. For a run with a token budget
    /// what its sessions used is read again first (at most once in <see cref="SampleEvery"/>). A run that is over is
    /// asked the same while someone has a review of what would land for it. A run with none of these is left alone:
    /// nothing is saved for it.
    /// </summary>
    public async Task TickAsync(DateTime? now = null)
    {
        var at = now ?? time.GetUtcNow().UtcDateTime;
        var readings = new List<Task>();
        foreach (var c in runs.Values.ToList())
        {
            var run = c.Run;
            // A token budget is held against what was last read of what the sessions used, and a writer quietly at
            // work has nothing read by handing in or ending: read again here, at most once in SampleEvery, off this
            // loop and outside the run's turn. What is new comes back as a command, and the budget is asked after it.
            // A run that is over is read so too while someone has a review of what would land for it: that is work under way (BudgetAsked).
            if (run.Limits.TokenBudget != null && HeldOf(run.RunId) == null && EngineeringScheduler.BudgetAsked(run) && c.Sample is { } sample
                && (!sampled.TryGetValue(run.RunId, out var last) || at - last >= SampleEvery || at < last))
            {
                sampled[run.RunId] = at;
                readings.Add(Task.Run(sample));
            }
            // A run held because it couldn't be saved is tried again by the clock too: a file another program had open is free again soon.
            if (HeldOf(run.RunId) != null)
            {
                await RecoverAsync(run.RunId);
                continue;
            }
            if (run.Phase == RunPhase.Cancelled) continue;
            var late = run.Attempts.Any(a => AttemptStatus.Active(a.Status) && !a.Overdue && a.Deadline is { } due && due <= at);
            // A task left for a free worker to take, which nobody took: given out after all.
            var untaken = !run.AutoAssign && run.Phase == RunPhase.Active && run.Tasks.Any(t => t.Status == WorkStatus.Ready && !TaskKind.ByHost(t.Kind) && !EngineeringScheduler.Claimable(run, t, at));
            // At its budget, and not yet told so: the rule that says so is asked here as the scheduler asks it after a change.
            var spent = EngineeringScheduler.BudgetAsked(run) && RunBudget.Reached(run, at) != null;
            if (!late && !untaken && !spent) continue;
            try { await c.SendAsync(new Tick()); }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { /* the app is closing */ }
        }
        // The readings begun above, to their end: each has told its run what was new by then, and a run that is at its budget with it has noted so.
        try { await Task.WhenAll(readings); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* numbers: read again at the next look */ }
    }

    /// <summary>How often, at most, the clock has what the sessions of a run with a token budget used read again (<see cref="RunBudget.TokensRead"/> says so to the person).</summary>
    public static readonly TimeSpan SampleEvery = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, DateTime> sampled = new(StringComparer.Ordinal);

    /// <summary>
    /// A worker's session can't be started until LlamaTree's window is open (<paramref name="held"/>), or now has been:
    /// its task's time stands still meanwhile, and the task says why.
    /// </summary>
    public async Task HeldAsync(string session, bool held)
    {
        foreach (var c in runs.Values)
            if (c.Run.ActiveIn(session) is { } attempt)
            {
                await c.SendAsync(held ? new Hold(attempt.AttemptId, "Its session starts once LlamaTree's window is open: this AI's first prompt has to be typed for it there.") : new Unhold(attempt.AttemptId));
                return;
            }
    }

    /// <summary>
    /// LlamaTree has started a process of <paramref name="session"/>: its first, or one more after the person started
    /// it again. Told to the run the session has a task of under way, whose go may count on what its session is
    /// started with (<see cref="EngineeringDispatch.StartedAsync"/>). A session with no task under way is nobody's to tell.
    /// </summary>
    public Task StartedAsync(string session, SessionStart start) =>
        runs.Values.FirstOrDefault(c => c.Run.ActiveIn(session) != null)?.Started?.Invoke(session, start) ?? Task.CompletedTask;

    /// <summary>Whether the session has a task of a run under way.</summary>
    public bool Working(string session) => runs.Values.Any(c => c.Run.ActiveIn(session) != null);

    /// <summary>
    /// A review of what would land has come in, and the branch hasn't been read since: it is read now, by LlamaTree
    /// itself and outside the run's turn, in the folder the result was last checked against. Until that look is kept
    /// the review counts for nothing (<see cref="EngineeringCombined.Unconfirmed"/>). With no folder known (LlamaTree
    /// started again since) it waits for whoever looks at the run next.
    /// </summary>
    private void Confirm(EngineeringRun run)
    {
        if (run.Landings.LastOrDefault() is not { Combined: EngineeringCombined.Unconfirmed, Unread: null }) return;
        _ = Task.Run(async () =>
        {
            try { await RevalidateAsync(run.RunId); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { /* not looked at: it stays not counted, and the next look tries again */ }
        });
    }

    private EngineeringCoordinator Add(EngineeringRun run)
    {
        var id = run.RunId;
        var scheduler = new EngineeringScheduler(elsewhere: _ => (runs.Values.Where(c => c.Run.RunId != id).Sum(c => EngineeringScheduler.AtWork(c.Run)), MaxSessions));
        var coordinator = new EngineeringCoordinator(run, scheduler, time, save: save ?? Store.SaveAsync, turn: turn);
        if (run.ApplicationChecks is { } apps)
        {
            apps.Coordinator = coordinator;
            if (Enabled && attach != null) apps.AskFromWindow(() => Changed?.Invoke(coordinator.Run));
        }
        lastBusy[id] = EngineeringScheduler.AtWork(run);
        coordinator.Committed += r =>
        {
            Changed?.Invoke(r);
            Freed(r);
            Confirm(r);
        };
        runs[run.RunId] = coordinator;
        return coordinator;
    }

    /// <summary>
    /// Starts a run led by <paramref name="lead"/> in the repository at <paramref name="directory"/>, from its current
    /// commit. Throws <see cref="ArgumentException"/> in words for the person when it can't: the preview is off, the
    /// session is in another team, or there's nothing to start from. Local work not committed is left alone and left
    /// out; <see cref="CandidateBuilder.BaseAsync"/> lists it for whoever asks first.
    /// </summary>
    public async Task<EngineeringRun> StartAsync(string lead, string directory, EngineeringStart start)
    {
        ValidateStart(start);
        var from = await CandidateBuilder.BaseAsync(directory);
        if (from.Commit == null) throw new ArgumentException(from.Problem);
        var root = await Git.GitService.GetTopLevelAsync(directory) ?? throw new ArgumentException("This folder isn't in a Git repository.");
        EngineeringCoordinator coordinator;
        lock (starting)
        {
            var run = NewRun(lead, directory, Path.GetFullPath(root), from.Commit, null, start);
            try { Store.Save(run); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new ArgumentException("The run couldn't be saved, so it wasn't started: " + ex.Message); }
            coordinator = Add(run);
        }
        return Attach(coordinator);
    }

    private void ValidateStart(EngineeringStart start)
    {
        if (!Enabled) throw new ArgumentException("Engineering runs are a preview that's off for this profile.");
        if (string.IsNullOrWhiteSpace(start.Goal)) throw new ArgumentException("Say what the run is to do.");
        if (start.Roles.Count == 0 || !start.Roles.Any(r => r.Writes)) throw new ArgumentException("A run needs someone who writes.");
        if (start.Roles.Select(r => r.Id).Distinct().Count() != start.Roles.Count || start.Roles.Any(r => string.IsNullOrWhiteSpace(r.Id) || LlamaTree.Sessions.Agents.For(r.Command) == null))
            throw new ArgumentException("Each role needs a name of its own and an AI agent LlamaTree can start.");
    }

    // Called under starting. A pin is chosen only by the repair host, never from an agent's start request.
    private EngineeringRun NewRun(string lead, string directory, string root, string commit, string? id, EngineeringStart start)
    {
        ValidateStart(start);
        if (EngineeringFeature.WhyNotLead(lead, teams ?? new TeamStore(null), All) is { } why) throw new ArgumentException(why);
        var run = new EngineeringRun
        {
            RunId = id ?? newId(), LeadSessionId = lead, RepoIdentity = root, BaseCommit = commit, Goal = start.Goal.Trim(), StartedAt = time.GetUtcNow().UtcDateTime,
            AutoAssign = !start.WorkersChoose,
            // Only the demonstration starts a run so (EngineeringDemo); no message from the window or an agent can.
            Demo = start.Demo ? EngineeringDemo.Notice : null,
            Constraints = [.. start.Constraints ?? []], Limits = start.Limits ?? new EngineeringLimits(), Roles = [.. start.Roles], Checks = [.. start.Checks],
        };
        // The person's examples are kept before anyone can act: outside the repository and every worktree, or the run isn't started.
        if (start.Applications is { } applications) new ApplicationTests.ApplicationChecks(Store, run).Start(run, applications);
        if (start.Acceptance is { } given) run.Acceptance.Add(KeepExamples(run, directory, given, null));
        return run;
    }

    private EngineeringRun Attach(EngineeringCoordinator coordinator)
    {
        attach?.Invoke(coordinator);
        Changed?.Invoke(coordinator.Run);
        return coordinator.Run;
    }

    /// <summary>
    /// Keeps <paramref name="given"/> as the next version of <paramref name="run"/>'s examples
    /// (<see cref="AcceptanceStore.Keep"/>). The files are those given in full; or those named, read from
    /// <paramref name="directory"/> as they are now; or, for a version after the first that names none, the files of
    /// <paramref name="current"/> as they were kept, unless those have changed since. Throws
    /// <see cref="ArgumentException"/> in words for the person, and keeps nothing then.
    /// </summary>
    private AcceptanceSet KeepExamples(EngineeringRun run, string directory, AcceptanceStart given, AcceptanceSet? current)
    {
        var sets = new AcceptanceStore(Store);
        try
        {
            var (evaluator, examples) = (given.Evaluator?.ToList() ?? [], given.ExampleFiles?.ToList() ?? []);
            foreach (var path in given.Paths ?? [])
            {
                var full = Path.GetFullPath(path, directory);
                if (!File.Exists(full)) throw new ArgumentException($"There is no file {path} to keep with the examples (looked for {full}).");
                if (new FileInfo(full).Length > EngineeringBehaviour.MaxFile) throw new ArgumentException($"{path} is larger than a file kept with the examples can be ({EngineeringBehaviour.MaxFile / 1024} KB).");
                evaluator.Add((Path.GetFileName(full), File.ReadAllText(full)));
            }
            if (current != null && given.Evaluator == null && given.ExampleFiles == null && given.Paths is not { Count: > 0 })
            {
                if (sets.Changed(run.RunId, current) is { } changed) throw new ArgumentException(changed + " Name the files to keep again, so that what is kept is what you mean.");
                foreach (var f in current.Files) (f.Evaluator ? evaluator : examples).Add((f.Name, File.ReadAllText(Path.Combine(sets.FolderOf(run.RunId, current.Version), f.Name))));
            }
            return sets.Keep(run.RunId, given.Kind, run.BaseCommit, given.Command, given.Examples, evaluator, examples, [run.RepoIdentity, .. run.Attempts.Select(a => a.Worktree).OfType<string>()], given.Why);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("The examples couldn't be kept: " + ex.Message);
        }
    }

    /// <summary>
    /// Keeps a new version of a run's examples, given by the person, and holds the result to it from now on. The
    /// earlier versions stay where they are; what was shown under them no longer counts, and the new version is applied
    /// to whatever it is needed on (the dispatcher does that as soon as the run says so). Throws
    /// <see cref="ArgumentException"/> in words for the person when it can't be kept or the run won't take it.
    /// </summary>
    /// <param name="read">Reads what the person sent, given the version the run holds now (null: it holds none).</param>
    public async Task<AcceptanceSet> KeepExamplesAsync(string runId, string directory, Func<AcceptanceSet?, AcceptanceStart?> read)
    {
        var coordinator = Of(runId) ?? throw new ArgumentException("That run isn't here any more.");
        if (HeldOf(runId) != null) throw new ArgumentException("This run is held until it can be saved, so nothing is changed in it.");
        var run = coordinator.Run;
        if (run.Phase == RunPhase.Cancelled) throw new ArgumentException("This run was stopped.");
        var current = EngineeringBehaviour.Current(run);
        var given = read(current) ?? throw new ArgumentException("Say what the examples are: the kind of work, the evaluator's command, and each example.");
        var set = KeepExamples(run, directory, given, current);
        var result = await coordinator.SendAsync(new KeepAcceptance(set));
        if (!result.Ok) throw new ArgumentException(result.Message ?? "The run didn't take the new examples.");
        return set;
    }

    /// <summary>
    /// "Review combined result", as the window's button asks for it: a review of exactly what the latest check against
    /// the branch combined. The branch is looked at first. Throws <see cref="ArgumentException"/> with why, in words
    /// for the person, when there is nothing combined to review, nobody who reviews, or one is asked for already.
    /// </summary>
    public async Task<string> ReviewLandingAsync(string runId, string folder)
    {
        var coordinator = Of(runId) ?? throw new ArgumentException("That run isn't here any more.");
        if (HeldOf(runId) != null) throw new ArgumentException("This run is held until it can be saved, so nothing is asked of it.");
        await RevalidateAsync(runId, folder);
        if (EngineeringCombined.WhyNot(coordinator.Run, sight: Sight(runId)) is var (_, why)) throw new ArgumentException(why);
        var asked = await coordinator.SendAsync(new RequestLandingReview(coordinator.Run.Landings[^1].Id));
        return asked.Ok ? asked.TaskId! : throw new ArgumentException(asked.Message ?? "The review couldn't be asked for.");
    }

    /// <summary>The live run <paramref name="session"/> leads or works in, or null.</summary>
    public EngineeringRun? RunOf(string session) => EngineeringFeature.RunOf(session, All);

    /// <summary>Why <paramref name="session"/> can't start a workflow now; null when no run has it.</summary>
    public string? WhyNotWorkflow(string session) => EngineeringFeature.WhyNotWorkflow(session, All);

    /// <summary>Who is who among the sessions, for telling a name from an id; set by the app.</summary>
    public Func<IReadOnlyList<(string Id, string Name)>> Known { get; set; } = () => [];

    /// <summary>
    /// Why <paramref name="caller"/>'s call of <paramref name="tool"/> (on the session <paramref name="target"/>, by name or
    /// id, when it names one) isn't made, in words for the agent; null when engineering runs have nothing against it.
    /// </summary>
    public string? Refusal(string caller, string tool, string? target) => EngineeringPolicy.Refusal(caller, tool, target, All, Known());

    /// <summary>
    /// Why a message from the session <paramref name="from"/> to the session <paramref name="to"/> isn't carried, as
    /// the runs stand, in words for the sender; null when none has anything against it (see <see cref="ReviewContact"/>).
    /// What the relay asks before it carries anything, and again before it delivers what waited.
    /// </summary>
    public string? Contact(string from, string to) => ReviewContact.Refusal(All, from, to, run => run.Limits.IndependentReview);
}

/// <summary>
/// What an engineering run closes off in the tools every session has. A run's workers are given their work by LlamaTree,
/// one task each, from an exact commit: anyone prompting, answering for, stopping or closing one of them by another way
/// would be driving it round that, so nobody does, the lead included. And nobody in a run starts sessions of their own:
/// who takes part is the person's choice, made when the run started. Messages between sessions stay as they are, but for
/// two reviewers of one candidate: each review is made on its own, so nothing passes between them until both are in.
/// </summary>
internal static class EngineeringPolicy
{
    private static readonly HashSet<string> Drives = new(StringComparer.Ordinal) { "send_prompt", "answer_prompt", "interrupt_session", "stop_session", "close_session" };

    /// <summary>Whether one of <paramref name="run"/>'s workers that <paramref name="who"/> picks is there to review.</summary>
    private static bool Reviewer(EngineeringRun run, Func<EngineeringWorker, bool> who) => run.Workers.Where(who).Any(w => run.Role(w.RoleId)?.Reviews == true);

    public static string? Refusal(string caller, string tool, string? target, IReadOnlyList<EngineeringRun> runs, IReadOnlyList<(string Id, string Name)> sessions)
    {
        if (tool == "start_session")
            return EngineeringFeature.RunOf(caller, runs) is { } mine
                ? mine.LeadSessionId == caller
                    ? "This session is leading an engineering run, and who takes part in it was the person's choice when it started: put work that needs doing in the plan as a task instead. For anything else, ask the person."
                    : "This session is working on a task of an engineering run, and doesn't start sessions of its own. If the task needs more than you can do, say so in your result or ask a question."
                : null;
        // The workflows' tools are for a workflow's team: a session in a run is pointed at its own, and nothing changes.
        if (tool.StartsWith("team_", StringComparison.Ordinal) || tool == "workflow_design")
            return EngineeringFeature.RunOf(caller, runs) is { } theirs
                ? $"This session is in an engineering run ({theirs.RunId}), not a workflow, so the team_ tools aren't for it. Call engineering_status for where the run stands and what you do next."
                : null;
        if (string.IsNullOrWhiteSpace(target)) return null;
        // A name or an id: whichever sessions it could mean, one of them at work in a run is enough to refuse.
        var meant = sessions.Where(s => s.Id == target || string.Equals(s.Name, target.Trim(), StringComparison.OrdinalIgnoreCase)).Select(s => s.Id).Append(target).ToHashSet();
        if (tool == "send_message")
        {
            // Each review of a candidate is made on its own: two at work on one don't compare notes until both are handed in.
            foreach (var run in runs.Where(EngineeringFeature.Live))
                if (run.Tasks.Any(t => t.Kind == TaskKind.Review && t.Status != WorkStatus.Accepted) &&
                    Reviewer(run, w => w.SessionId == caller) && Reviewer(run, w => w.SessionId != null && w.SessionId != caller && meant.Contains(w.SessionId)))
                    return ReviewContact.Reviewers;
            // And what a run that keeps its reviews independent closes besides: an author or the lead writing to a
            // reviewer. Said here, by name, before the message is tried; the relay refuses it again when it is sent.
            return meant.Select(to => ReviewContact.Refusal(runs, caller, to, run => run.Limits.IndependentReview)).FirstOrDefault(why => why != null);
        }
        if (!Drives.Contains(tool)) return null;
        // A run's workers while it is live; and, when it is over, whoever is reviewing what would land for it, until that review is in or taken back.
        foreach (var run in runs)
            if (EngineeringFeature.Live(run) ? run.Workers.Any(w => w.SessionId != null && meant.Contains(w.SessionId))
                : run.Phase == RunPhase.Active && run.Attempts.Any(a => a.SessionId != null && meant.Contains(a.SessionId) && AttemptStatus.Active(a.Status) && run.TaskOf(a.TaskId)?.Kind == TaskKind.CombinedReview))
                return tool == "answer_prompt"
                    ? "That session is working on a task of an engineering run, and what it's allowed is the person's to decide: they answer its prompt in its own session."
                    : "That session is working on a task of an engineering run. LlamaTree gives it its work and stops it; to ask it something, send it a message (send_message).";
        return null;
    }
}
