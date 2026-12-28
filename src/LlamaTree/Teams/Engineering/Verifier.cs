namespace LlamaTree.Teams.Engineering;

/// <summary>
/// Every way a tree comes to be called checked goes through here: the checks tried on the commit a run started from,
/// a candidate (first, mended, or checked again by hand), and what would land on a branch that moved. Each runs the
/// commands with <see cref="CheckRunner"/> and is judged by <see cref="CheckPolicy"/>, on the same rules.
/// </summary>
internal sealed class Verifier(CheckRunner checks)
{
    public const string Start = "the commit the run started from";

    /// <summary>
    /// Tries <paramref name="profile"/> on the commit <paramref name="run"/> started from: every step, whether or not an
    /// earlier one fails, so that which tests it runs is known even where something already fails; then again with one
    /// source file broken, to see which steps notice. <paramref name="reuse"/>: an earlier trying for the same checks on
    /// this machine by the rules as they are now (<see cref="PreflightCheck.PolicyVersion"/>), whose plain result stands (the commit
    /// hasn't changed) and only the broken file is tried again.
    /// </summary>
    public async Task<PreflightCheck> BaselineAsync(EngineeringRun run, CheckProfile profile, IReadOnlyList<string> scopes, PreflightCheck? reuse, CancellationToken ct)
    {
        var environment = CheckRunner.EnvironmentOf(profile);
        PreflightCheck one;
        // One tried by earlier rules doesn't stand: what it read of the tests there may not be all of them, so it is tried afresh.
        if (reuse is { Unavailable: null, Steps: not null, Tree: not null } && reuse.Outcome != CheckOutcome.Incomplete && reuse.ProfileId == profile.Id && reuse.ProfileVersion == profile.Version && reuse.EnvironmentId == environment
            && reuse.PolicyVersion >= CheckPolicy.Version)
            one = new PreflightCheck
            {
                ProfileId = reuse.ProfileId, ProfileVersion = reuse.ProfileVersion, Outcome = reuse.Outcome, Note = reuse.Note, Tests = reuse.Tests, LogRef = reuse.LogRef,
                Steps = reuse.Steps, Tree = reuse.Tree, EnvironmentId = reuse.EnvironmentId, PolicyVersion = reuse.PolicyVersion,
            };
        else
        {
            var plain = await checks.RunAsync(run.RepoIdentity, run, profile, run.BaseCommit, ct: ct, everyStep: true);
            one = new PreflightCheck
            {
                ProfileId = profile.Id, ProfileVersion = profile.Version, Outcome = plain.Outcome, Note = plain.Note, Tests = plain.Tests, LogRef = plain.LogRef,
                Steps = plain.Steps, Tree = plain.TreeId, EnvironmentId = environment,
            };
        }
        // Only checks that pass can be seen to stop passing.
        if (one.Outcome != CheckOutcome.Passed || await CandidateBuilder.SourceToBreakAsync(run.RepoIdentity, run.BaseCommit, scopes) is not { } file) return one;
        if (await ProbeAsync(run, profile, run.BaseCommit, file, one.Steps, ct) is not { } probe) return one;
        (one.Broke, one.BrokenLogRef, one.NoticedSteps, one.Probes) = (file, probe.LogRef, probe.Noticed, [probe.Kept]);
        one.Noticed = probe.Noticed.Any(n => n == true) ? true : probe.Noticed.Any(n => n == false) ? false : null;
        return one;
    }

    /// <summary>
    /// The checks on a copy of <paramref name="commit"/> with <paramref name="file"/> made into nonsense, every step of
    /// them: for each step, whether it itself stopped ending well (or ran fewer tests than <paramref name="plain"/>
    /// says it does), and so reads the copy it is given. Fewer is said only of two numbers that can each be relied on:
    /// a step that ends well and shows nothing of its tests (no report, or one that can't be read) isn't known to have
    /// run none, so whether it noticed isn't known. A step that passes after an earlier one failed shows nothing
    /// about itself from that earlier failure, which is why each is run. Null when the copy couldn't be made.
    /// <c>Kept</c> is the try as it is kept with what it was made for: the file, the commit, what the go came to,
    /// what each step did and where its own output is.
    /// </summary>
    /// <param name="number">Which try this is for these checks on this commit: 1, then 2.</param>
    public async Task<(List<bool?> Noticed, string? LogRef, bool BeforeTests, EngineeringProbe Kept)?> ProbeAsync(EngineeringRun run, CheckProfile profile, string commit, string file, IReadOnlyList<StepEvidence>? plain, CancellationToken ct, int number = 1)
    {
        if (await CandidateBuilder.BrokenAsync(run.RepoIdentity, commit, file) is not { } broken) return null;
        var with = await checks.RunAsync(run.RepoIdentity, run, profile, broken, ct: ct, everyStep: true);
        var noticed = new List<bool?>();
        var beforeTests = false;
        var kept = new EngineeringProbe
        {
            Id = Guid.NewGuid().ToString("N")[..12], Number = number, File = file, Commit = commit, Outcome = with.Outcome, LogRef = with.LogRef, At = with.At,
            // Said only where there is nothing to read: why what it printed isn't there.
            Note = with.LogRef == null ? with.Note : null,
        };
        for (var i = 0; i < profile.Steps.Count; i++)
        {
            var did = with.Steps != null && i < with.Steps.Count ? with.Steps[i] : null;
            // Whether it failed is said as for every step: by its exit code and its report together.
            var failed = did is { Ran: true } && CheckPolicy.Step(profile.Steps[i], did).Outcome == StepOutcome.Failed;
            // Stopped with no test run: the command read the copy, and its tests themselves were never reached.
            if (profile.Steps[i].Tests && failed && (did!.Executed ?? did.Failed ?? 0) == 0) beforeTests = true;
            noticed.Add(did is not { Ran: true } ? null : failed ? true
                : !profile.Steps[i].Tests ? false
                // How many it ran with the file broken must be known, as must how many it runs as it is: unknown isn't none.
                : did is not { Executed: { } now, Counted: not null, Problem: null } ? null
                : plain != null && i < plain.Count && plain[i] is { Executed: { } before, Counted: not null, Problem: null } && now < before);
            kept.Steps.Add(new ProbeStep
            {
                Step = i, Command = EngineeringBoard.Line(profile.Steps[i]), CheckId = profile.Steps[i].Id, Ran = did is { Ran: true },
                Outcome = did is { Ran: true } ? CheckPolicy.Step(profile.Steps[i], did).Outcome : null, Noticed = noticed[i],
            });
        }
        kept.BeforeTests = beforeTests;
        return (noticed, with.LogRef, beforeTests, kept);
    }

    /// <summary>
    /// Which steps of a go that ended well on <paramref name="e"/>'s commit can be seen to test that very commit's
    /// files: a source file is broken in a copy of it and the checks run again, every step. It has to be this commit
    /// and not the one the run started from: the work may have changed what a test command reads. The file is one that
    /// differs from <paramref name="from"/> (what the work changed is the likeliest for its tests to cover), else one
    /// the plan's tasks may write, else a changed file of any kind (checks read data too), else any source file there
    /// is: the first of those there is, and only that one. Nothing is tried when no step is there to run tests. What was broken and what came of it are noted on
    /// <paramref name="e"/>.
    /// </summary>
    private async Task<List<bool?>> OriginAsync(EngineeringRun run, CheckProfile profile, EngineeringEvidence e, string from, IReadOnlyList<string> scopes, CancellationToken ct)
    {
        var noticed = Enumerable.Repeat<bool?>(null, profile.Steps.Count).ToList();
        var steps = e.Steps ?? [];
        // Asked of every step that runs tests, also one whose runner names a file inside the copy: where the tests are isn't where the code they test came from.
        bool Asked(int i) => profile.Steps[i].Tests && i < steps.Count && steps[i].Elsewhere == null;
        if (Enumerable.Range(0, profile.Steps.Count).Any(Asked))
        {
            var repo = run.RepoIdentity;
            var files = new List<string>();
            foreach (var found in new[]
            {
                await CandidateBuilder.ChangedSourceAsync(repo, from, e.CandidateCommit), await CandidateBuilder.SourceToBreakAsync(repo, e.CandidateCommit, scopes),
                await CandidateBuilder.ChangedSourceAsync(repo, from, e.CandidateCommit, anyKind: true), await CandidateBuilder.SourceToBreakAsync(repo, e.CandidateCommit, []),
            })
                if (found != null && !files.Contains(found)) files.Add(found);
            // The likeliest file. A step that doesn't notice what the work itself changed isn't shown to test the work
            // by noticing some file the work left alone, so none such is tried to make up for it. A second source file
            // the work changed is: the first may be one the tests don't cover, and either is the work's own code.
            if (files.FirstOrDefault() is { } file && await ProbeAsync(run, profile, e.CandidateCommit, file, steps, ct) is { } probe)
            {
                (noticed, e.Broke, e.BrokenLogRef, e.NoticedBeforeTests, e.Probes) = (probe.Noticed, file, probe.LogRef, probe.BeforeTests, [probe.Kept]);
                if (Enumerable.Range(0, profile.Steps.Count).Where(Asked).Any(i => noticed[i] != true)
                    && file == await CandidateBuilder.ChangedSourceAsync(repo, from, e.CandidateCommit)
                    && await CandidateBuilder.ChangedSourceAsync(repo, from, e.CandidateCommit, not: file) is { } other
                    && await ProbeAsync(run, profile, e.CandidateCommit, other, steps, ct, number: 2) is { } second)
                {
                    // Added to the first, never put in its place: each try keeps the file it broke and its own output.
                    e.Probes!.Add(second.Kept);
                    for (var i = 0; i < noticed.Count; i++) noticed[i] = noticed[i] == true || second.Noticed[i] == true ? true : noticed[i] ?? second.Noticed[i];
                    (e.Broke, e.BrokenLogRef, e.NoticedBeforeTests) = (file + ", then " + other, second.LogRef, probe.BeforeTests || second.BeforeTests);
                }
            }
        }
        e.NoticedSteps = noticed;
        return noticed;
    }

    /// <summary>
    /// A candidate's checks, judged: run on <paramref name="candidate"/>; a failure compared with the starting commit;
    /// a go that ends well held against <paramref name="baseline"/> (the checks as tried on the starting commit, or
    /// null with <paramref name="unavailable"/> saying why there is none). Whether its steps that run tests read the
    /// candidate's own files is seen on the candidate itself (<see cref="OriginAsync"/>).
    /// </summary>
    public async Task<EngineeringEvidence> CandidateAsync(EngineeringRun run, CheckProfile profile, string candidate, PreflightCheck? baseline, string? unavailable, IReadOnlyList<string> scopes, CancellationToken ct)
    {
        var e = await checks.RunAsync(run.RepoIdentity, run, profile, candidate, run.BaseCommit, ct);
        if (e.Outcome != CheckOutcome.Passed || e.Steps is not { } steps) return e;
        var noticed = await OriginAsync(run, profile, e, run.BaseCommit, scopes, ct);
        return CheckPolicy.Assess(profile, e, [new Expected(Start, unavailable ?? baseline?.Unavailable ?? (baseline == null ? "the checks weren't tried there" : null), baseline?.Steps)], noticed, checks.NamesOf(run));
    }

    /// <summary>
    /// The checks on <paramref name="merged"/>, the run's result combined with a branch that moved to <paramref name="tip"/>,
    /// judged as a candidate is: a failure compared with the branch as it was, and a go that ends well held against
    /// the tests of both the branch as it was (run here, every step) and the run's result (<paramref name="result"/>, the
    /// go that checked it). Gives the evidence for the merged commit, and what the branch as it was came to.
    /// </summary>
    public async Task<(EngineeringEvidence Merged, EngineeringEvidence Tip)> LandingAsync(EngineeringRun run, CheckProfile profile, string merged, string tip, EngineeringEvidence? result, IReadOnlyList<string> scopes, CancellationToken ct)
    {
        var where = $"your branch as it was ({tip[..Math.Min(10, tip.Length)]})";
        var branch = await checks.RunAsync(run.RepoIdentity, run, profile, tip, ct: ct, everyStep: true);
        var e = await checks.RunAsync(run.RepoIdentity, run, profile, merged, tip, ct, there: where);
        if (e.Outcome != CheckOutcome.Passed) return (e, branch);
        var start = run.Preflight?.Checks.FirstOrDefault(p => p.ProfileId == profile.Id && p.ProfileVersion == profile.Version);
        var noticed = await OriginAsync(run, profile, e, tip, scopes, ct);
        return (CheckPolicy.Assess(profile, e,
        [
            new Expected(where, branch.Steps is { Count: > 0 } ? null : "the checks couldn't be run there (" + (branch.Note ?? "").TrimEnd('.') + ")", branch.Steps),
            new Expected("the run's result", result?.Steps == null ? "what each step did when it was checked wasn't kept" : null, result?.Steps),
        ], noticed, checks.NamesOf(run), start?.Steps), branch);
    }
}
