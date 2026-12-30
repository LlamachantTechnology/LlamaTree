using LlamaTree.Git;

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
            var plain = await checks.RunAsync(run.RepoIdentity, run, profile, run.BaseCommit, ct: ct, everyStep: true, origin: false);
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
    /// what each step did (for each, also whether it stopped before any test ran) and where its own output is.
    /// <c>BeforeTests</c>: whether any step that runs tests stopped so.
    /// </summary>
    /// <param name="number">Which try this is for these checks on this commit: 1, then 2.</param>
    public async Task<(List<bool?> Noticed, string? LogRef, bool BeforeTests, EngineeringProbe Kept)?> ProbeAsync(EngineeringRun run, CheckProfile profile, string commit, string file, IReadOnlyList<StepEvidence>? plain, CancellationToken ct, int number = 1)
    {
        if (await CandidateBuilder.BrokenAsync(run.RepoIdentity, commit, file, checks.Checkout) is not { } broken) return null;
        var with = await checks.RunAsync(run.RepoIdentity, run, profile, broken, ct: ct, everyStep: true, origin: false);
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
            var stopped = profile.Steps[i].Tests && failed && (did!.Executed ?? did.Failed ?? 0) == 0;
            beforeTests |= stopped;
            noticed.Add(did is not { Ran: true } ? null : failed ? true
                : !profile.Steps[i].Tests ? false
                // How many it ran with the file broken must be known, as must how many it runs as it is: unknown isn't none.
                : did is not { Executed: { } now, Counted: not null, Problem: null } ? null
                : plain != null && i < plain.Count && plain[i] is { Executed: { } before, Counted: not null, Problem: null } && now < before);
            kept.Steps.Add(new ProbeStep
            {
                Step = i, Command = EngineeringBoard.Line(profile.Steps[i]), CheckId = profile.Steps[i].Id, Ran = did is { Ran: true },
                Outcome = did is { Ran: true } ? CheckPolicy.Step(profile.Steps[i], did).Outcome : null, Noticed = noticed[i], BeforeTests = stopped,
            });
        }
        kept.BeforeTests = beforeTests;
        return (noticed, with.LogRef, beforeTests, kept);
    }

    /// <summary>
    /// Which steps of a go that ended well on <paramref name="e"/>'s commit can be seen to test that very commit's
    /// files: a file is broken in a copy of it and the checks run again, every step. It has to be this commit and not
    /// the one the run started from: the work may have changed what a test command reads. Which files, and in what
    /// order, is <see cref="ProbeChoice"/>'s to say, from what differs from <paramref name="from"/> and how, what
    /// breaking a file showed <paramref name="before"/> (on the starting commit), and the source files there are:
    /// the work's own code where it changed any, and nothing else to make up for that; else a file the tests were
    /// seen to cover, then a few likely ones. One file after another is tried until a step's tests themselves come
    /// out differently or the plan has no more, and every try is kept (<see cref="EngineeringEvidence.Probes"/>).
    /// A step isn't asked when something that watched it already says where its tests took their code from
    /// (<see cref="StepOrigin.IsSettled"/>), nor one whose runner names a file outside the copy; nothing is tried
    /// when no step is left to ask.
    /// </summary>
    private async Task<List<bool?>> OriginAsync(EngineeringRun run, CheckProfile profile, EngineeringEvidence e, string from, IReadOnlyList<ProbeTried> before, CancellationToken ct)
    {
        var noticed = Enumerable.Repeat<bool?>(null, profile.Steps.Count).ToList();
        var steps = e.Steps ?? [];
        // Asked of every step that runs tests, also one whose runner names a file inside the copy: where the tests are isn't where the code they test came from.
        var asked = Enumerable.Range(0, profile.Steps.Count).Where(i => profile.Steps[i].Tests && i < steps.Count && steps[i].Elsewhere == null && steps[i].Origin?.IsSettled() != true).ToList();
        var repo = run.RepoIdentity;
        if (asked.Count > 0 && await CandidateBuilder.ChangesAsync(repo, from, e.CandidateCommit, checks.Reading) is { } changed && await CandidateBuilder.SourcesAsync(repo, e.CandidateCommit, checks.Reading) is { } sources)
        {
            var plan = ProbeChoice.Plan(changed, before, sources);
            var tried = asked.ToDictionary(i => i, _ => new List<ProbeTried>());
            var tries = new List<EngineeringProbe>();
            while (asked.Select(i => ProbeChoice.Next(plan, tried[i])).FirstOrDefault(f => f != null) is { } file)
            {
                var probe = await ProbeAsync(run, profile, e.CandidateCommit, file, steps, ct, number: tries.Count + 1);
                // A copy that couldn't be made is a try all the same: it is kept, and says nothing of any step.
                tries.Add(probe?.Kept ?? new EngineeringProbe
                {
                    Id = Guid.NewGuid().ToString("N")[..12], Number = tries.Count + 1, File = file, Commit = e.CandidateCommit, Note = "The copy with this file broken couldn't be made.",
                });
                foreach (var i in asked) tried[i].Add(CheckPolicy.Tried(tries[^1], i));
                if (probe is not { } did) continue;
                for (var i = 0; i < noticed.Count; i++) noticed[i] = noticed[i] == true || did.Noticed[i] == true ? true : noticed[i] ?? did.Noticed[i];
                e.BrokenLogRef = did.LogRef;
            }
            if (tries.Count > 0)
            {
                // Each try keeps the file it broke and its own output: a later one is added, never put in an earlier one's place.
                (e.Probes, e.Broke, e.NoticedBeforeTests) = (tries, string.Join(", then ", tries.Select(t => t.File)), tries.Any(t => t.BeforeTests));
                (e.Reasons ??= []).Add("Which file was broken in a copy, to see whether the checks read it: " + plan.Outcome);
            }
        }
        e.NoticedSteps = noticed;
        return noticed;
    }

    /// <summary>
    /// What breaking a file on the starting commit showed (<paramref name="tried"/>, the checks as they were tried
    /// there), one entry a file, for the steps that run tests taken together: noticed when any of them did, and
    /// before any test only when every one that noticed stopped so.
    /// </summary>
    private static IReadOnlyList<ProbeTried> Before(CheckProfile profile, PreflightCheck? tried, string commit) => tried == null ? [] :
    [
        .. EngineeringLogs.Probes(tried, commit).Select(t =>
        {
            var steps = t.Steps.Where(s => s.Step < profile.Steps.Count && profile.Steps[s.Step].Tests).ToList();
            var hit = steps.Where(s => s.Noticed == true).ToList();
            return new ProbeTried(t.File, hit.Count > 0 ? true : steps.Any(s => s.Noticed == false) ? false : null, hit.Count > 0 && hit.All(s => s.BeforeTests ?? t.BeforeTests), t.LogRef);
        }),
    ];

    /// <summary>
    /// What the work between <paramref name="from"/> and <paramref name="to"/> does to the tests that judge it
    /// (<see cref="PatchFlags"/>): a test file deleted, an assertion rewritten, a test skipped, a filter put in. Null
    /// when Git couldn't give the difference whole.
    /// </summary>
    private async Task<IReadOnlyList<PatchFlag>?> FlagsAsync(string repo, string from, string to, CancellationToken ct)
    {
        var diff = await GitService.RunAsync(repo, FlagsDiff(from, to), maxOutputBytes: 32 << 20, environment: checks.Reading, ct: ct);
        return diff.Ok && !diff.Truncated ? PatchFlags.Classify(PatchFlags.Parse(diff.Text)) : null;
    }

    /// <summary>The git command <see cref="FlagsAsync"/> reads the work's difference with, between <paramref name="from"/> and <paramref name="to"/>. With "--text": an attribute of the folder's that calls a file a binary ("-diff", "binary", a driver marked so) would leave of it only that it differs, and a rewritten assertion in it would be flagged by nothing.</summary>
    internal static string[] FlagsDiff(string from, string to) => ["diff", "--no-color", "--text", "--no-ext-diff", "--no-textconv", "--src-prefix=a/", "--dst-prefix=b/", "-M", from, to, "--"];

    /// <summary>Notes on a go what the work's diff was flagged for (<see cref="EngineeringEvidence.Flags"/>); null when the diff couldn't be read.</summary>
    private static EngineeringEvidence Flagged(EngineeringEvidence e, IReadOnlyList<PatchFlag>? flags)
    {
        e.Flags = flags == null ? null : [.. flags];
        return e;
    }

    /// <summary>
    /// A pass whose tests are known by number only stands while the work left its tests alone. When what the work
    /// changed couldn't be read (<paramref name="flags"/> is null), that isn't known, and the pass isn't one.
    /// </summary>
    private static EngineeringEvidence Unread(EngineeringEvidence e, IReadOnlyList<PatchFlag>? flags)
    {
        if (flags != null || e.Outcome != CheckOutcome.Passed || e.CountOnly != true) return e;
        (e.Outcome, e.Note) = (CheckOutcome.Incomplete, "The tests are known by how many ran, not which, and Git couldn't give what the work changed, so nothing shows that it left its tests alone: the same number can be other tests. "
            + "Run the checks again, have the step name its tests (a report file), or accept it as it is with the reason.");
        (e.Reasons ??= []).Add(e.Note);
        return e;
    }

    /// <summary>
    /// A candidate's checks, judged: run on <paramref name="candidate"/>; a failure compared with the starting commit;
    /// a go that ends well held against <paramref name="baseline"/> (the checks as tried on the starting commit, or
    /// null with <paramref name="unavailable"/> saying why there is none). Where each of its steps that run tests took
    /// its code from is what the step's own processes showed (<see cref="StepEvidence.Origin"/>), else seen on the
    /// candidate itself with a file broken (<see cref="OriginAsync"/>). <paramref name="scopes"/> chose the file broken
    /// on the starting commit, which is the first tried here when the work left it alone.
    /// </summary>
    /// <param name="decided">
    /// Another of the run's sets of checks that already failed on this very commit in the same go, with its output kept:
    /// what the checks come to is "failed" whatever this set shows, so the copies with a file broken on purpose aren't
    /// made for it (each is a whole go at the checks), and that they weren't is kept with why. Null: nothing has
    /// decided it, and everything is tried as ever. Nothing is carried over from another run or another commit.
    /// </param>
    public async Task<EngineeringEvidence> CandidateAsync(EngineeringRun run, CheckProfile profile, string candidate, PreflightCheck? baseline, string? unavailable, IReadOnlyList<string> scopes, CancellationToken ct, EngineeringEvidence? decided = null)
    {
        var e = await checks.RunAsync(run.RepoIdentity, run, profile, candidate, run.BaseCommit, ct);
        // What the work changes of its own tests is listed on every go, for the person and the reviewer: a go that
        // didn't end well is the more worth reading with it. It decides nothing here but what CheckPolicy makes of it below.
        var flags = await FlagsAsync(run.RepoIdentity, run.BaseCommit, candidate, ct);
        if (e.Outcome != CheckOutcome.Passed || e.Steps is null) return Flagged(e, flags);
        List<bool?> noticed;
        if (Decides(decided, candidate))
        {
            noticed = [.. Enumerable.Repeat<bool?>(null, profile.Steps.Count)];
            e.NoticedSteps = noticed;
            e.ProbesSkipped = $"No copy with a file broken on purpose was made for these checks: another set had already failed on this very commit (result {decided!.EvidenceId}, with its output kept), so the checks come to \"failed\" whatever these would have shown. Whether these read the work's own files was therefore not looked into here.";
        }
        else noticed = await OriginAsync(run, profile, e, run.BaseCommit, Before(profile, baseline, run.BaseCommit), ct);
        var skipped = e.ProbesSkipped;
        var judged = Flagged(Unread(CheckPolicy.Assess(profile, e, [new Expected(Start, unavailable ?? baseline?.Unavailable ?? (baseline == null ? "the checks weren't tried there" : null), baseline?.Steps)], noticed, checks.NamesOf(run), flags: flags), flags), flags);
        // Said with the result itself, wherever its reasons are shown (the window, the Run panel, the record).
        if (skipped != null && (judged.ProbesSkipped = skipped) != null && judged.Reasons?.Contains(skipped) != true) (judged.Reasons ??= []).Add(skipped);
        return judged;
    }

    /// <summary>Whether <paramref name="earlier"/> is a failure that decides what the checks on <paramref name="commit"/> come to, with enough kept to show it: a failed go on that very commit, with its id and its output.</summary>
    internal static bool Decides(EngineeringEvidence? earlier, string commit) =>
        earlier is { Outcome: CheckOutcome.Failed or CheckOutcome.ExistingFailure or CheckOutcome.UnclassifiedFailure, EvidenceId.Length: > 0, LogRef: not null } && earlier.CandidateCommit == commit;

    /// <summary>
    /// The checks on <paramref name="merged"/>, the run's result combined with a branch that moved to <paramref name="tip"/>,
    /// judged as a candidate is: a failure compared with the branch as it was, and a go that ends well held against
    /// the tests of both the branch as it was (run here, every step) and the run's result (<paramref name="result"/>, the
    /// go that checked it). Gives the evidence for the merged commit, and what the branch as it was came to.
    /// </summary>
    public async Task<(EngineeringEvidence Merged, EngineeringEvidence Tip)> LandingAsync(EngineeringRun run, CheckProfile profile, string merged, string tip, EngineeringEvidence? result, IReadOnlyList<string> scopes, CancellationToken ct)
    {
        var where = $"your branch as it was ({tip[..Math.Min(10, tip.Length)]})";
        var branch = await checks.RunAsync(run.RepoIdentity, run, profile, tip, ct: ct, everyStep: true, origin: false);
        var e = await checks.RunAsync(run.RepoIdentity, run, profile, merged, tip, ct, there: where);
        if (e.Outcome != CheckOutcome.Passed) return (e, branch);
        var start = run.Preflight?.Checks.FirstOrDefault(p => p.ProfileId == profile.Id && p.ProfileVersion == profile.Version);
        var noticed = await OriginAsync(run, profile, e, tip, Before(profile, start, run.BaseCommit), ct);
        // What is merged differs from each side by the other's work: a test either took out is one the same number could hide.
        var flags = await FlagsAsync(run.RepoIdentity, tip, merged, ct);
        if (flags != null && result is { CandidateCommit.Length: > 0 } && result.CandidateCommit != merged)
            flags = await FlagsAsync(run.RepoIdentity, result.CandidateCommit, merged, ct) is { } other ? [.. flags, .. other.Where(o => !flags.Contains(o))] : null;
        return (Flagged(Unread(CheckPolicy.Assess(profile, e,
        [
            new Expected(where, branch.Steps is { Count: > 0 } ? null : "the checks couldn't be run there (" + (branch.Note ?? "").TrimEnd('.') + ")", branch.Steps),
            new Expected("the run's result", result?.Steps == null ? "what each step did when it was checked wasn't kept" : null, result?.Steps),
        ], noticed, checks.NamesOf(run), start?.Steps, flags), flags), flags), branch);
    }
}
