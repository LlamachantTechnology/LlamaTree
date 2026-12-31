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
    public const string Pending = "pending", Done = "done", Failed = "failed";

    public string Id { get; set; } = "";
    /// <summary>
    /// Where this go at preparing it stands: <see cref="Pending"/> from before the work starts, then <see cref="Done"/>
    /// or <see cref="Failed"/>. Null in a run kept before this was noted, which kept one only once it was done.
    /// </summary>
    public string? State { get; set; }
    /// <summary>The plan it was prepared under. Null: not noted.</summary>
    public int? PlanRevision { get; set; }
    /// <summary>The run's checks as they stood when this go began, each as "id@version": what it came to is kept only while they are still that. Empty: not noted.</summary>
    public List<string> Profiles { get; set; } = [];
    /// <summary>The commit the person's branch was at: as seen when the go began, then as it was when what is offered was checked.</summary>
    public string Tip { get; set; } = "";
    public string? Branch { get; set; }
    /// <summary>The commit to take, when there is one.</summary>
    public string? Commit { get; set; }
    public string? Tree { get; set; }
    public string Outcome { get; set; } = LandingOutcome.Unknown;
    public string Note { get; set; } = "";
    public DateTime At { get; set; }
    /// <summary>The run's result this was prepared for, and its tree: what the reviews were of.</summary>
    public string? Result { get; set; }
    public string? ResultTree { get; set; }
    public string? RepairRequest { get; set; }
    public string? ApplicationBinding { get; set; }
    public ApplicationAssessment? Application { get; set; }
    /// <summary>The tree of the branch as it was: what a failure of the combination is compared with.</summary>
    public string? TipTree { get; set; }
    /// <summary>
    /// Whether what is offered is the very commit that reviews of the run were made of and settled for: every review
    /// asked for came to clean, or to a finding the person waived (<see cref="Reviews"/> says which). False when no
    /// review was made of it: none was requested, or it is a combination with a branch that moved, whose checks are
    /// its own and which nobody has reviewed. That the commit is the result's own doesn't make it true. Null when
    /// nothing is offered, and in a run kept before this was noted.
    /// </summary>
    public bool? Reviewed { get; set; }
    /// <summary>
    /// Where the reviews of what is offered stand (a <see cref="ReviewFact"/>), from the reviews there actually were:
    /// for the result itself, what the run's own reviews of that very commit came to (none requested, clean, a finding
    /// the person waived…); for a combination with a branch that moved, <see cref="ReviewFact.Pending"/> when the run
    /// has reviewers (nobody has read the two together) and <see cref="ReviewFact.NotRequested"/> when it has none.
    /// That the commit is the same as the result says only that it is unchanged. Null when nothing is offered, and in
    /// a run kept before this was noted.
    /// </summary>
    public string? Reviews { get; set; }
    /// <summary>
    /// What the checks say of what is offered (a <see cref="CheckFact"/>): the run's own for the result itself, which
    /// may be failed checks the person accepted; the combination's own when the branch moved. Null as <see cref="Reviews"/> is.
    /// </summary>
    public string? Checks { get; set; }
    /// <summary>For the result itself: the label the run gave it (a <see cref="ResultLabel"/>), which landing it unchanged doesn't raise. Null for a combination.</summary>
    public string? Label { get; set; }
    /// <summary>
    /// For a combination a fresh session reviewed clean: why it still isn't called verified (its own checks' tests are
    /// known by number only, where they took their code from wasn't observed strictly, the run's own result isn't
    /// verified), in words. Null when nothing keeps it from that, when no such review counts, and in a run kept before this was noted.
    /// </summary>
    public string? NotVerifiedWhy { get; set; }
    /// <summary>
    /// What the person's kept examples show of what is offered (an <see cref="OriginState"/>), and why in words: the
    /// same examples the result was held to, applied to this very tree. Null when the run keeps none, or nothing is offered.
    /// </summary>
    public string? Behaviour { get; set; }
    public string? BehaviourWhy { get; set; }
    /// <summary>
    /// The examples as they were applied while this was prepared, on their way into the run
    /// (<see cref="EngineeringRun.Behaviour"/>) with what the go came to. Never kept here.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<BehaviourEvidence>? Applied { get; set; }
    /// <summary>
    /// Each review that was asked for of this go's combined commit (<see cref="TaskKind.CombinedReview"/>), as it was
    /// given: which commit and tree, for the branch at which commit, in a session new for it or not, and whether it is
    /// in. Which of them counts is <see cref="CombinedReviewRules.Judge"/>'s to say.
    /// </summary>
    public List<CombinedReview> CombinedReviews { get; set; } = [];
    /// <summary>The commit the branch was later seen at, when it was seen to have moved on from <see cref="Tip"/>: a review given for the branch as it was is then of something that won't land.</summary>
    public string? MovedTo { get; set; }
    /// <summary>
    /// What the folder was later seen to have checked out, when that was another branch than <see cref="Branch"/> at
    /// the very commit of <see cref="Tip"/> (<see cref="MovedTo"/> is then that commit too): what was checked and
    /// reviewed was for the branch it was checked against, and no other. Null: not seen so, and in a run kept before this was noted.
    /// </summary>
    public string? MovedOn { get; set; }
    /// <summary>
    /// The go (<see cref="CombinedReview.AttemptId"/>) of the review of the combined commit after whose hand-in the
    /// branch was read again and found where this go at landing checked it: a review counts only with that
    /// (<see cref="EngineeringCombined.Sync"/>). Null: no such look has been made, as in a run kept before this was
    /// noted, whose review then waits for one.
    /// </summary>
    public string? Confirmed { get; set; }
    /// <summary>Why the branch couldn't be read the last time it was looked at for this go, in words; null once it was read. While it is set, no review of what was combined counts.</summary>
    public string? Unread { get; set; }
    /// <summary>
    /// Where the review of the combined commit stands (a <see cref="CombinedReviewState"/>), why in words, and what
    /// the review that counts found (clean or findings, with what it said). Null when none was ever asked for.
    /// </summary>
    public string? Combined { get; set; }
    public string? CombinedWhy { get; set; }
    public string? CombinedVerdict { get; set; }
    public string? CombinedSummary { get; set; }
    /// <summary>How the checks on the combination were held against the branch as it was and the run's result, a line each.</summary>
    public List<string> Compared { get; set; } = [];
    /// <summary>Tests of either that the combination no longer runs, by name where names are known.</summary>
    public List<string> Missing { get; set; } = [];
    /// <summary>How often the branch moved again while this was being checked, and it was begun again.</summary>
    public int MovedAgain { get; set; }

    /// <summary>Whether <see cref="Commit"/> can be taken as checked.</summary>
    public bool Takeable => Commit != null && Outcome is LandingOutcome.AsItIs or LandingOutcome.Passed;

    /// <summary>
    /// Where the go stands, for one kept before that was noted too: such a one was kept only once it was over, and
    /// had failed when it couldn't be prepared at all.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Stands => State ?? (Outcome == LandingOutcome.Unknown ? Failed : Done);

    /// <summary>Ends a go that came to nothing: it offers no commit, and says why.</summary>
    public void Abandon(string why) => (State, Outcome, Commit, Tree, Reviewed, Reviews, Checks, Label, Note, Behaviour, BehaviourWhy) = (Failed, LandingOutcome.Unknown, null, null, null, null, null, null, why, null, null);
}

/// <summary>
/// How a prepared landing words what it found, and what the combination it makes says of itself. <see cref="Folder"/>
/// is for the branch checked out in a person's folder: the texts as they always were. Another target has words of its own.
/// </summary>
internal sealed record LandingWords
{
    /// <summary>For the branch checked out in a person's folder.</summary>
    public static readonly LandingWords Folder = new();

    /// <summary>What the combination's commit says of itself; null for a run's own ("combined").</summary>
    public string? Message { get; init; }
    /// <summary>A tree-ish the attributes of the merged files are read from (<see cref="CandidateBuilder.CombineAsync"/>); null for the folder's and the index's.</summary>
    public string? AttributeSource { get; init; }
    /// <summary>Variables the git commands that combine and keep are started with, beside their own; null for none.</summary>
    public IReadOnlyDictionary<string, string?>? Environment { get; init; }
    public string Unread { get; init; } = "LlamaTree couldn't read which commit your folder is at.";
    /// <summary>Given the files in conflict, already joined.</summary>
    public Func<string, string> Conflict { get; init; } = files => $"Your branch has moved since the run began, and it and the result change the same lines in {files}. Nothing checked can be offered: merge them yourself, and what you get is yours to check.";
    /// <summary>What git's own error follows.</summary>
    public string NotCombined { get; init; } = "The result couldn't be combined with your branch: ";
    public string TakenExactly { get; init; } = "Your branch already holds the result: it is at exactly the result's commit, so there is nothing to take.";
    public string Taken { get; init; } = "Your branch already holds the result. If it holds more besides, that as a whole is yours to check.";
    public Func<ResultDecision?, string> Unchanged { get; init; } = EngineeringLandings.Unchanged;
    public string KeptMoving { get; init; } = "Your branch kept moving while this was being checked, three times over, so nothing was checked against the branch as it is now. Try again when it rests.";
    public string NoChecks { get; init; } = "The run has no checks to run on the result combined with your branch.";
    public Func<EngineeringLanding, string> Combined { get; init; } = EngineeringLandings.Combined;
    /// <summary>Given the first ten characters of the commit the target was at, and what the check that didn't pass said.</summary>
    public Func<string, string?, string> NotPassed { get; init; } = (tip, note) => $"Your branch has moved since the run began, and the result combined with your branch as it was ({tip}) doesn't pass the run's checks: {note} Nothing is offered to take. The run's own result stands as it was.";
}

/// <summary>Prepares an <see cref="EngineeringLanding"/>: all in Git's object store, so nobody's folder, index or branch is touched.</summary>
internal static class EngineeringLandings
{
    /// <summary>What begins the note of a go that found the branch where the result builds on it, and of one that combined the two and passed: what follows is said from the run as it is (<see cref="EngineeringCombined.Relabel"/>).</summary>
    public const string UnchangedBegins = "Your branch hasn't moved from what the result builds on, so the result itself is what lands, unchanged. That it is the same commit says only that: ",
        CombinedBegins = "Your branch has moved since the run began. The result combined with ";

    /// <summary>
    /// The note of a go whose branch hadn't moved: that the commit is the result's own, and what the run shows of the
    /// result (<paramref name="decision"/>; null when that isn't known for this commit). Written again whenever what
    /// the result is called changes, so it never says what was true only when the go was made.
    /// </summary>
    public static string Unchanged(ResultDecision? decision) => UnchangedBegins
        + (decision != null ? $"what the run showed of it stands as it was. {decision.Text}. Checks: {decision.ChecksText}. Reviews: {decision.ReviewsText}." : "what the run showed of it isn't known here.");

    /// <summary>
    /// The note of a go that combined the result with a branch that moved, and passed: what was checked, and where
    /// its review stands now. Nobody has reviewed a combination until a review of it was asked for; once one was,
    /// the note says what that came to (<see cref="EngineeringCombined.Text"/>), and no longer that nobody did.
    /// </summary>
    public static string Combined(EngineeringLanding l) =>
        $"{CombinedBegins}your branch as it was ({l.Tip[..Math.Min(10, l.Tip.Length)]}) passes the run's checks, held against the tests of both. "
        + (EngineeringCombined.Text(l) is { } review ? $"That combination is {(l.Label == ResultLabel.Verified ? "verified" : "checked, not verified")}: {review.TrimEnd('.')}."
            : "That combination is checked, not verified: " + (l.Reviews == ReviewFact.NotRequested
                ? "no review was requested for this run, and nobody has reviewed the combination either."
                : "the reviews were of the result alone, before the two were combined, and nobody has reviewed them together."));

    /// <summary>Where the person's branch is now: the commit <paramref name="folder"/> is at and the branch checked out there. Null for what can't be read (no commit yet, no branch checked out).</summary>
    /// <remarks>What <see cref="LookAsync"/> reads, with anything it couldn't read (Git failed, didn't answer in time, or the folder was switched each time it was read) given as nothing read: neither a commit nor a branch.</remarks>
    public static Task<(string? Tip, string? Branch)> WhereAsync(string folder, CancellationToken ct = default) => WhereAsync(folder, ct, GitWithin);

    public static async Task<(string? Tip, string? Branch)> WhereAsync(string folder, CancellationToken ct, TimeSpan within)
    {
        try { return await LookAsync(folder, ct, null, within); }
        catch (Exception ex) when (ex is IOException or TimeoutException) { return (null, null); }
    }

    /// <summary>How many times a folder's branch is read before it is given up as one that won't hold still.</summary>
    internal const int Reads = 3;
    /// <summary>How long each of Git's commands of a look has to answer.</summary>
    internal static readonly TimeSpan GitWithin = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The branch checked out in <paramref name="folder"/> and the commit that branch is at, read so that the two are
    /// of one moment. Git gives them in separate commands, and the person can switch branches between two of them: so
    /// the branch's name is read, then that branch's own commit by its full name (never through HEAD, which may be
    /// somewhere else by then), then the name again. Where the name changed meanwhile it is all read again, a few
    /// times (<see cref="Reads"/>). With no branch checked out, the commit the folder is at and no branch.
    /// </summary>
    /// <param name="between">For a test: called after the commit is read and before the name is read again.</param>
    /// <param name="within">How long each of Git's commands has (<see cref="GitWithin"/> when null).</param>
    /// <exception cref="TimeoutException">A command of Git's didn't answer in that time; it was stopped.</exception>
    /// <exception cref="IOException">Git couldn't say (not a repository, say), or the folder was switched to another branch each time it was read.</exception>
    public static async Task<(string? Tip, string? Branch)> LookAsync(string folder, CancellationToken ct = default, Func<Task>? between = null, TimeSpan? within = null)
    {
        var limit = within ?? GitWithin;
        // "-q" makes both commands answer "no" (no branch checked out; no commit yet) with exit code 1 and nothing said. Anything else is Git failing.
        async Task<string?> Git(params string[] arguments)
        {
            var result = await GitService.RunAsync(folder, arguments, ct: ct, timeout: limit);
            if (result.Ok) return result.Text.Trim() is { Length: > 0 } text ? text : null;
            if (result.TimedOut) throw new TimeoutException(result.Error);
            if (result.ExitCode == 1 && result.Error.Length == 0) return null;
            throw new IOException(result.Error.Length > 0 ? result.Error : $"git {arguments[0]} ended with {result.ExitCode}");
        }
        for (var read = 0; read < Reads; read++)
        {
            var name = await Git("symbolic-ref", "-q", "HEAD");
            var tip = await Git("rev-parse", "--verify", "-q", (name ?? "HEAD") + "^{commit}");
            if (between != null) await between();
            if (await Git("symbolic-ref", "-q", "HEAD") != name) continue;
            const string Heads = "refs/heads/";
            return (tip is { Length: >= 40 } ? tip : null, name == null ? null : name.StartsWith(Heads, StringComparison.Ordinal) ? name[Heads.Length..] : name);
        }
        throw new IOException($"the branch checked out there changed while it was being read, each of {Reads} times");
    }

    /// <summary>
    /// What would land if the result <paramref name="candidate"/> of <paramref name="run"/> were taken onto the branch
    /// checked out in <paramref name="folder"/> as it is now, with the evidence of the checks run for it (none when the
    /// branch hasn't moved: the result was checked as it is). Never throws for what Git or the checks do.
    /// </summary>
    public static Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> PrepareAsync(
        EngineeringRun run, string candidate, string folder, CheckRunner checks, string id, DateTime now, CancellationToken ct = default, Func<Task>? checkedOnce = null) =>
        PrepareAtAsync(run, candidate, () => WhereAsync(folder, ct), checks, id, now, ct, checkedOnce);

    /// <summary>
    /// <see cref="PrepareAsync"/> for a target that is given and not read from a folder: <paramref name="target"/> says,
    /// each time it is asked, the commit the target is at and the branch that is (null for what can't be read). It is
    /// asked when a round begins and again once that round's checks are in, exactly as the folder is.
    /// </summary>
    /// <param name="words">How what is found is worded, and what the combination says of itself, for a target that is not a folder's branch; null for the folder's own, as it always was.</param>
    public static async Task<(EngineeringLanding Landing, List<EngineeringEvidence> Evidence)> PrepareAtAsync(
        EngineeringRun run, string candidate, Func<Task<(string? Tip, string? Branch)>> target, CheckRunner checks, string id, DateTime now, CancellationToken ct = default, Func<Task>? checkedOnce = null,
        LandingWords? words = null)
    {
        using var scope = CheckRunner.ForLanding();
        words ??= LandingWords.Folder;
        var landing = new EngineeringLanding { Id = id, At = now, ApplicationBinding = EngineeringApplications.Binding(run) };
        var evidence = new List<EngineeringEvidence>();
        (EngineeringLanding, List<EngineeringEvidence>) As(string outcome, string note)
        {
            (landing.Outcome, landing.Note) = (outcome, note);
            return (landing, evidence);
        }

        var verifier = new Verifier(checks);
        Task<(string? Tip, string? Branch)> WhereAsync() => target();
        async Task<string?> TreeAsync(string commit) =>
            await GitService.RunAsync(run.RepoIdentity, ["rev-parse", "--verify", "-q", "--end-of-options", commit + "^{tree}"], environment: words.Environment, ct: ct) is { Ok: true } t && t.Text.Trim().Length >= 40 ? t.Text.Trim() : null;

        (landing.Result, landing.ResultTree) = (candidate, await TreeAsync(candidate));
    again:
        landing.Application = null;
        // Nothing of an earlier round, made against the branch as it was then, is left to be taken for this one's.
        evidence.Clear();
        landing.Compared.Clear();
        landing.Missing.Clear();
        (landing.Commit, landing.Tree, landing.Reviewed, landing.Reviews, landing.Checks, landing.Label, landing.Behaviour, landing.BehaviourWhy, landing.Applied) = (null, null, null, null, null, null, null, null, null);
        var (at, branch) = await WhereAsync();
        if (at is not { } tip) return As(LandingOutcome.Unknown, words.Unread);
        (landing.Tip, landing.Branch, landing.TipTree) = (tip, branch, await TreeAsync(tip));

        var combined = await CandidateBuilder.CombineAsync(run.RepoIdentity, [tip, candidate], message: words.Message, attributeSource: words.AttributeSource, environment: words.Environment);
        if (combined.Status == CombineStatus.Conflict)
            return As(LandingOutcome.Conflict, words.Conflict(string.Join(", ", combined.Conflicts.Take(10))));
        if (combined.Status != CombineStatus.Clean || combined.Commit is not { } commit)
            return As(LandingOutcome.Unknown, words.NotCombined + combined.Error);
        (landing.Commit, landing.Tree) = (commit, combined.Tree);

        // The branch holds the result already, so taking it would apply nothing: said as that, and told apart from a
        // branch the result still has to be put on. Looked at first, since a branch that is at the very commit of
        // the result is both, and nothing is to be offered for it.
        if (commit == tip)
        {
            landing.Commit = null;
            return As(LandingOutcome.Taken, tip == candidate
                ? words.TakenExactly
                : words.Taken);
        }
        if (commit == candidate)
        {
            // The same commit: that shows it is unchanged, and nothing else. What its checks and its reviews came to is
            // read from the run, from the reviews there actually were, and landing it raises none of that: a result
            // nobody was asked to review is not reviewed here, and one accepted with a failed check still has it.
            var decision = ResultDecision.Of(run);
            if (decision.Commit == candidate)
            {
                (landing.Reviews, landing.Checks, landing.Label) = (decision.Reviews, decision.Checks, decision.Label);
                landing.Reviewed = decision.Reviews is ReviewFact.Clean or ReviewFact.Waived;
            }
            if (run.ApplicationChecks is { } original && tip != run.BaseCommit)
            {
                landing.Application = await original.LandingAsync(run, landing, run.Evidence.Where(e => decision.Evidence.Contains(e.EvidenceId)).ToList(), ct);
                if (await WhereAsync() != (tip, branch))
                {
                    if (++landing.MovedAgain <= 2) goto again;
                    return As(LandingOutcome.Unknown, words.KeptMoving);
                }
                if (!landing.Application.Passed) return As(LandingOutcome.NotPassed, landing.Application.Why);
            }
            return As(LandingOutcome.AsItIs, words.Unchanged(decision.Commit == candidate ? decision : null));
        }

        // The branch moved. What would land is the two together, which nobody has checked yet: kept, then checked by
        // the rules the result itself was checked by, and held against the tests of both the branch and the result.
        // It starts with nothing shown of it: its own checks are run below, and no review of the result is a review of it.
        (landing.Reviewed, landing.Reviews, landing.Checks) = (false, run.Roles.Any(r => r.Reviews) ? ReviewFact.Pending : ReviewFact.NotRequested, CheckFact.Pending);
        if (await CandidateBuilder.RetainAsync(run.RepoIdentity, run.RunId, "landing-" + id + (landing.MovedAgain > 0 ? "-" + landing.MovedAgain : ""), commit, environment: words.Environment) is { } notKept) return As(LandingOutcome.Unknown, notKept);
        evidence.Clear();
        landing.Compared.Clear();
        foreach (var profile in run.Checks)
        {
            var result = run.Evidence.LastOrDefault(e => e.ProfileId == profile.Id && e.ProfileVersion == profile.Version && e.CandidateCommit == candidate && e.Steps != null && e.AttemptId?.StartsWith("landing:", StringComparison.Ordinal) != true);
            var (merged, _) = await verifier.LandingAsync(run, profile, commit, tip, result, EngineeringDispatch.Scopes(run), ct);
            evidence.Add(merged);
            landing.Compared.AddRange(merged.Reasons ?? []);
            landing.Missing.AddRange(merged.Missing ?? []);
        }
        // The person's examples, applied to the combination itself in a copy of its own: the same ones the result was
        // held to. A combination they don't hold on is a failed check, as it is for the result.
        landing.Applied = null;
        if (EngineeringBehaviour.Current(run) is { } examples && evidence.Count > 0 && evidence.All(e => e.Outcome == CheckOutcome.Passed))
        {
            var applied = await new BehaviourRunner(checks.Store, checks.Temp) { Checkout = checks.Checkout }.ApplyAsync(run, examples, commit, BehaviourRole.Landing, ct);
            landing.Applied = [applied];
            var shown = AcceptanceRules.Judge(examples, [.. run.Behaviour, applied], applied.Tree, BehaviourRole.Landing);
            (landing.Behaviour, landing.BehaviourWhy) = (shown.State, shown.Why);
            foreach (var e in evidence) EngineeringBehaviour.Fail(run, e, shown);
        }
        if (run.ApplicationChecks is { } apps)
            landing.Application = await apps.LandingAsync(run, landing, evidence, ct);
        if (checkedOnce != null) await checkedOnce();   // for a test to move the branch at this very moment
        // What was checked is offered only for the branch it was checked against: if that moved meanwhile, begin again.
        var (still, on) = await WhereAsync();
        if (still != tip || on != branch)
        {
            if (++landing.MovedAgain <= 2) goto again;
            evidence.Clear();
            landing.Compared.Clear();
            landing.Missing.Clear();
            (landing.Commit, landing.Tree, landing.Reviewed, landing.Reviews, landing.Checks, landing.Label, landing.Behaviour, landing.BehaviourWhy, landing.Applied) = (null, null, null, null, null, null, null, null, null);
            return As(LandingOutcome.Unknown, words.KeptMoving);
        }
        var bad = evidence.FirstOrDefault(e => e.Outcome != CheckOutcome.Passed);
        landing.Checks = evidence.Count == 0 ? CheckFact.None
            : evidence.Any(e => e.Outcome is CheckOutcome.Failed or CheckOutcome.ExistingFailure or CheckOutcome.UnclassifiedFailure) ? CheckFact.Failed
            : bad != null ? CheckFact.Inconclusive : CheckFact.Passed;
        return evidence.Count == 0 ? As(LandingOutcome.NotPassed, words.NoChecks)
            : landing.Application is { Passed: false } app ? As(LandingOutcome.NotPassed, app.Why)
            : bad == null ? As(LandingOutcome.Passed, words.Combined(landing))
            : As(LandingOutcome.NotPassed, words.NotPassed(tip[..10], bad.Note));
    }
}
