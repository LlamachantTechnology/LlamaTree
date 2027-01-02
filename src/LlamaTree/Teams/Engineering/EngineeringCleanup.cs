using LlamaTree.Git;
using LlamaTree.Platform;

namespace LlamaTree.Teams.Engineering;

/// <summary>One worktree a run made for a go at a task, and whether it can be removed.</summary>
/// <param name="Removable">False: it's left alone, and <paramref name="Note"/> says why.</param>
/// <param name="Note">Why it's kept; or, for one that can go, what to know first (work in it nobody recorded, which is kept as a commit before it goes).</param>
/// <param name="Ignored">Files Git ignores in it (a .env, build output): deleted with the folder, and kept nowhere.</param>
internal sealed record Leftover(string RunId, string AttemptId, string Task, string Folder, string Branch, bool Removable, string? Note, IReadOnlyList<string> Ignored);

/// <summary>What became of one worktree the person chose to remove.</summary>
internal sealed record Removed(string RunId, string AttemptId, bool Ok, string Message);

/// <summary>
/// Clearing up after a run that's over: the worktrees and branches it made for its workers. Nothing is removed by
/// itself; the person is shown what there is and picks. Only what the run made is ever touched: a folder at the path
/// the run recorded, still a worktree of the repository, still on the branch the run named for it. Before a folder
/// goes, everything in it that Git doesn't ignore is kept as a commit under the run's own refs, so no work is lost
/// with it; ignored files are kept nowhere, so a folder that has any goes only when the person has seen that.
/// </summary>
internal static class EngineeringCleanup
{
    public static string BranchOf(string runId, string attemptId) => $"team/eng-{runId}-{attemptId}";

    /// <summary>The name of the run's ref that keeps what was in a worktree when it was removed.</summary>
    public static string LeftName(string attemptId) => "left-" + attemptId;

    /// <summary>The worktrees <paramref name="run"/> made that are still there (or whose branch is), each with whether it can go. None while the run is under way.</summary>
    public static async Task<List<Leftover>> PreviewAsync(EngineeringRun run, ITeamChanges changes)
    {
        var found = new List<Leftover>();
        if (!RunStatus.Over(EngineeringScheduler.Status(run)) || !Directory.Exists(run.RepoIdentity)) return found;
        var listed = await GitService.GetWorktreesAsync(run.RepoIdentity);
        foreach (var a in run.Attempts.Where(a => a.Worktree != null))
            if (await LookAsync(run, a, listed, changes) is { } item) found.Add(item.Leftover);
        return found;
    }

    private sealed record Look(Leftover Leftover, string? Snapshot, string? Tip, bool Listed);

    private static async Task<Look?> LookAsync(EngineeringRun run, EngineeringAttempt a, List<WorktreeInfo> listed, ITeamChanges changes)
    {
        var (folder, branch) = (a.Worktree!, BranchOf(run.RunId, a.AttemptId));
        var title = run.TaskOf(a.TaskId)?.Title ?? "a task the plan no longer has";
        Look Kept(string why) => new(new Leftover(run.RunId, a.AttemptId, title, folder, branch, false, why, []), null, null, false);

        // A kept session's folder goes from task to task: it's the last one's to remove, and of the earlier only the branch is left.
        var passedOn = run.Attempts.Last(x => x.Worktree != null && PathText.SamePlace(x.Worktree, folder)).AttemptId != a.AttemptId;
        var at = passedOn ? -1 : listed.FindIndex(w => PathText.SamePlace(w.Path, folder));
        var tipOf = await GitService.RunAsync(run.RepoIdentity, ["rev-parse", "--verify", "-q", $"refs/heads/{branch}^{{commit}}"]);
        var tip = tipOf.Ok ? tipOf.Text.Trim() : null;
        if (passedOn || (at < 0 && !Directory.Exists(folder)))
            // The folder is gone already, or went on to a later task: only the branch may be left.
            return tip == null ? null : new(new Leftover(run.RunId, a.AttemptId, title, folder, branch, true,
                passedOn ? "Its folder went on to a later task of the same session; only the branch is left." : "Its folder is gone already; only the branch is left.", []), null, tip, false);
        if (at == 0) return Kept("This is the repository's own folder, not one the run made.");
        if (at < 0) return Kept("It isn't a worktree of this repository any more, so LlamaTree leaves it alone.");
        if (listed[at].Branch != branch) return Kept($"It's on another branch now ({listed[at].Branch ?? "none"}), so it isn't the run's to remove.");
        if (AttemptStatus.Active(a.Status)) return Kept("Someone is still at work in it.");
        if (!Directory.Exists(folder)) return new(new Leftover(run.RunId, a.AttemptId, title, folder, branch, true, "Its folder is gone already.", []), null, tip, true);

        if (await changes.SnapshotAsync(folder) is not { } now) return Kept("What's in it couldn't be read, so it was left alone.");
        if (await GitService.GetWorktreeContentsAsync(run.RepoIdentity, folder) is not { } contents) return Kept("It couldn't be checked for files Git ignores, so it was left alone.");
        // What LlamaTree recorded of it when it was handed in, if it was.
        var recorded = a.OutputCommit ?? await CandidateBuilder.RetainedAsync(run.RepoIdentity, run.RunId, a.AttemptId);
        var same = now == a.StartCommit || (recorded != null && await SameTreeAsync(run.RepoIdentity, now, recorded));
        return new(new Leftover(run.RunId, a.AttemptId, title, folder, branch, true,
            same ? null : $"It holds work that was never handed in. That is kept as commit {now[..12]} before the folder goes.", contents.Ignored), same ? null : now, tip, true);
    }

    private static async Task<bool> SameTreeAsync(string repo, string a, string b)
    {
        var trees = await GitService.RunAsync(repo, ["rev-parse", "-q", a + "^{tree}", b + "^{tree}"]);
        return trees.Ok && trees.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var x, var y] && x == y;
    }

    /// <summary>
    /// Removes the worktrees of <paramref name="run"/> the person picked (by attempt), each looked at again first: one
    /// that isn't the run's to remove any more is left, and said to be. <paramref name="withIgnored"/> says the person
    /// has seen that a folder's ignored files go with it.
    /// </summary>
    public static async Task<List<Removed>> RemoveAsync(EngineeringRun run, IReadOnlyCollection<string> attempts, bool withIgnored, ITeamChanges changes)
    {
        var done = new List<Removed>();
        if (!RunStatus.Over(EngineeringScheduler.Status(run))) return done;
        foreach (var a in run.Attempts.Where(a => a.Worktree != null && attempts.Contains(a.AttemptId)))
        {
            Removed Say(bool ok, string message) => new(run.RunId, a.AttemptId, ok, $"{Path.GetFileName(a.Worktree!.TrimEnd('\\', '/'))}: {message}");
            var listed = await GitService.GetWorktreesAsync(run.RepoIdentity);
            if (await LookAsync(run, a, listed, changes) is not { } look) { done.Add(Say(true, "It was gone already.")); continue; }
            var item = look.Leftover;
            if (!item.Removable) { done.Add(Say(false, item.Note ?? "It was left alone.")); continue; }
            if (item.Ignored.Count > 0 && !withIgnored) { done.Add(Say(false, $"It has {item.Ignored.Count} file{(item.Ignored.Count == 1 ? "" : "s")} or folder{(item.Ignored.Count == 1 ? "" : "s")} Git ignores, which would be deleted with it.")); continue; }
            // Kept first: nothing a worker wrote goes with the folder.
            if (look.Snapshot != null)
            {
                var had = await CandidateBuilder.RetainedAsync(run.RepoIdentity, run.RunId, LeftName(a.AttemptId));
                if (had != look.Snapshot && await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, LeftName(a.AttemptId), look.Snapshot, had) is { } notKept)
                {
                    done.Add(Say(false, "What's in it couldn't be kept first, so it was left alone: " + notKept));
                    continue;
                }
            }
            if (look.Listed)
            {
                // Forced only because what it holds was just recorded (or was recorded when it was handed in).
                var gone = await GitService.RunAsync(run.RepoIdentity, Directory.Exists(item.Folder)
                    ? ["worktree", "remove", "--force", "--end-of-options", item.Folder]
                    : ["worktree", "remove", "--end-of-options", item.Folder], timeout: TimeSpan.FromMinutes(2));
                if (!gone.Ok) { done.Add(Say(false, "Git couldn't remove the folder: " + (string.IsNullOrWhiteSpace(gone.Error) ? "no reason given" : gone.Error.Trim()))); continue; }
            }
            // The branch goes only as it was seen: one that moved meanwhile stays.
            var branch = look.Tip == null ? null : await GitService.RunAsync(run.RepoIdentity, ["update-ref", "-d", "refs/heads/" + item.Branch, look.Tip]);
            done.Add(Say(true, branch is { Ok: false } ? $"The folder is removed; the branch {item.Branch} couldn't be: {branch.Error.Trim()}"
                : look.Snapshot != null ? $"Removed. What was in it is kept as commit {look.Snapshot[..12]}." : "Removed."));
        }
        return done;
    }
}
