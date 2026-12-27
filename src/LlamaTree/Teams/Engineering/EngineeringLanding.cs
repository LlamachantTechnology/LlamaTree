using LlamaTree.Git;

namespace LlamaTree.Teams.Engineering;

/// <summary>How a go at preparing what would land on the person's branch came out.</summary>
internal static class LandingOutcome
{
    /// <summary>The branch hasn't moved from what the result builds on: the result itself is what lands.</summary>
    public const string AsItIs = "asItIs";
    /// <summary>The branch moved; the result combined with it passed the run's checks.</summary>
    public const string Passed = "passed";
    /// <summary>The branch moved, and the combination doesn't pass (or the checks couldn't say).</summary>
    public const string NotPassed = "notPassed";
    /// <summary>The branch moved, and the two change the same lines.</summary>
    public const string Conflict = "conflict";
    /// <summary>The branch already holds the result.</summary>
    public const string Taken = "taken";
    /// <summary>It couldn't be prepared at all.</summary>
    public const string Unknown = "unknown";
}

/// <summary>
/// What would land on the person's branch as it stood at one moment: the run's result when the branch hadn't moved,
/// else the result combined with the branch, a commit of its own that the run's checks were run on. What is offered is
/// always a commit whose exact files were checked, taken with a merge that can only fast-forward.
/// </summary>
internal sealed class EngineeringLanding
{
    public string Id { get; set; } = "";
    /// <summary>The commit the person's branch was at.</summary>
    public string Tip { get; set; } = "";
    public string? Branch { get; set; }
    /// <summary>The commit to take, when there is one.</summary>
    public string? Commit { get; set; }
    public string? Tree { get; set; }
    public string Outcome { get; set; } = LandingOutcome.Unknown;
    public string Note { get; set; } = "";
    public DateTime At { get; set; }

    /// <summary>Whether <see cref="Commit"/> can be taken as checked.</summary>
    public bool Takeable => Commit != null && Outcome is LandingOutcome.AsItIs or LandingOutcome.Passed;
}

/// <summary>Prepares an <see cref="EngineeringLanding"/>: all in Git's object store, so nobody's folder, index or branch is touched.</summary>
internal static class EngineeringLandings
{
    /// <summary>
    /// What would land if the result <paramref name="candidate"/> of <paramref name="run"/> were taken onto the branch
    /// checked out in <paramref name="folder"/> as it is now, with the evidence of the checks run for it (none when the
    /// branch hasn't moved: the result was checked as it is). Never throws for what Git or the checks do.
    /// </summary>
    public static async Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> PrepareAsync(
        EngineeringRun run, string candidate, string folder, CheckRunner checks, string id, DateTime now, CancellationToken ct = default)
    {
        var landing = new EngineeringLanding { Id = id, At = now };
        var evidence = new List<EngineeringEvidence>();
        (EngineeringLanding, List<EngineeringEvidence>) As(string outcome, string note)
        {
            (landing.Outcome, landing.Note) = (outcome, note);
            return (landing, evidence);
        }

        var head = await GitService.RunAsync(folder, ["rev-parse", "--verify", "-q", "HEAD^{commit}"], ct: ct);
        if (!head.Ok || head.Text.Trim() is not { Length: >= 40 } tip) return As(LandingOutcome.Unknown, "LlamaTree couldn't read which commit your folder is at.");
        landing.Tip = tip;
        var branch = await GitService.RunAsync(folder, ["symbolic-ref", "-q", "--short", "HEAD"], ct: ct);
        landing.Branch = branch.Ok && branch.Text.Trim().Length > 0 ? branch.Text.Trim() : null;

        var combined = await CandidateBuilder.CombineAsync(run.RepoIdentity, [tip, candidate]);
        if (combined.Status == CombineStatus.Conflict)
            return As(LandingOutcome.Conflict, $"Your branch has moved since the run began, and it and the result change the same lines in {string.Join(", ", combined.Conflicts.Take(10))}. Nothing checked can be offered: merge them yourself, and what you get is yours to check.");
        if (combined.Status != CombineStatus.Clean || combined.Commit is not { } commit)
            return As(LandingOutcome.Unknown, "The result couldn't be combined with your branch: " + combined.Error);
        (landing.Commit, landing.Tree) = (commit, combined.Tree);

        if (commit == candidate) return As(LandingOutcome.AsItIs, "Your branch hasn't moved from what the result builds on, so the result itself is what lands: the very files the checks ran on.");
        if (commit == tip)
        {
            landing.Commit = null;
            return As(LandingOutcome.Taken, "Your branch already holds the result. If it holds more besides, that as a whole is yours to check.");
        }

        // The branch moved. What would land is the two together, which nobody has checked yet: kept, then checked.
        if (await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, "landing-" + id, commit) is { } notKept) return As(LandingOutcome.Unknown, notKept);
        foreach (var profile in run.Checks)
            evidence.Add(await checks.RunAsync(run.RepoIdentity, run, profile, commit, baseline: tip, ct));
        var bad = evidence.FirstOrDefault(e => e.Outcome != CheckOutcome.Passed);
        var where = $"your branch as it was ({tip[..10]})";
        return evidence.Count == 0 ? As(LandingOutcome.NotPassed, "The run has no checks to run on the result combined with your branch.")
            : bad == null ? As(LandingOutcome.Passed, $"Your branch has moved since the run began. The result combined with {where} passes the run's checks. The reviews were made before they were combined.")
            : As(LandingOutcome.NotPassed, $"Your branch has moved since the run began, and the result combined with {where} doesn't pass the run's checks: {bad.Note} Nothing is offered to take.");
    }
}
