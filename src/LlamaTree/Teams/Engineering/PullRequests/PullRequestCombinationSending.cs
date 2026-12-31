using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// Where a push goes and what the git that sends it is started with, as <see cref="PullRequestHeads.PushTargetAsync"/> found it at one look.
/// </summary>
/// <param name="Address">The remote's own push address as git resolved it; it may carry a credential, so it is shown nowhere.</param>
/// <param name="Shown">The same for a person to read: without what stands before the host of an https address.</param>
/// <param name="Form">"https" or "ssh": which credential of the person's it is sent with.</param>
/// <param name="Stand">The stand-in the sending git is given in place of the address, made for this one answer.</param>
/// <param name="Settings">The settings the sending git is started with, which turn <paramref name="Stand"/> into <paramref name="Address"/> and nothing into anything else.</param>
/// <param name="Remarks">What was seen that is the person's own way to their host and is not refused (a proxy, an ssh command of their own), what this repository's own settings say of that way and is not used, and which form the address has.</param>
/// <param name="Format">How the repository names its objects ("sha1", "sha256"): the repository the push is started in names them the same way.</param>
/// <param name="Objects">The folders the repository keeps its objects in, which the repository the push is started in reaches them through.</param>
/// <param name="Repository">The person's repository the look was made in: asked again, when the push is given, whether the person's own settings point into it (<see cref="PullRequestHeads.PointsBackAsync"/>).</param>
internal sealed record PushTarget(string Address, string Shown, string Form, string Stand, IReadOnlyList<(string Key, string Value)> Settings, IReadOnlyList<string> Remarks, string Format, IReadOnlyList<string> Objects, string Repository)
{
    // A record prints what it has: never the address or the settings that hold it.
    public override string ToString() => $"PushTarget {{ {Shown}, {Form} }}";
}

/// <summary>
/// One git command, whole: where it is started, what it is started with, and nothing else. Made only by
/// <see cref="MaySend.PushAsync"/>. Disposed once git has ended, whatever it said, and also where git was never
/// started: that removes the folder it was started in, which was made for it alone.
/// <para>
/// What git is started with holds the address, and an address may carry a credential. So it is not something
/// this can be asked for: it is no property and no public field, and this is no record, so nothing that prints
/// an object or writes one down (a log line, a serializer, a debugger's display of properties) comes by it.
/// It is put where it is used, onto the process that is about to be started (<see cref="Apply"/>), and
/// nowhere else. Whoever starts git never copies that process's variables anywhere either.
/// </para>
/// </summary>
internal sealed class PushCommand : IDisposable
{
    private readonly IReadOnlyDictionary<string, string?> environment;
    private readonly IDisposable? made;

    internal PushCommand(IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, string folder, IDisposable? made) =>
        (Arguments, this.environment, Folder, this.made) = (arguments, environment, folder, made);

    /// <summary>Every argument after "git", in order. The address is not among them: a stand-in is.</summary>
    public IReadOnlyList<string> Arguments { get; }

    /// <summary>The folder git is started in: a repository of the app's own, never the person's checkout (<see cref="PullRequestHeads.SendingAsync"/>).</summary>
    public string Folder { get; }

    /// <summary>
    /// Makes <paramref name="start"/> this command and nothing else, but for the program's own path, which is
    /// the caller's: the folder, exactly these arguments (whatever was there is taken out), and the variables,
    /// on top of the process's own, a variable that is to be absent taken away. Whoever sends adds nothing after.
    /// </summary>
    public void Apply(System.Diagnostics.ProcessStartInfo start)
    {
        ArgumentNullException.ThrowIfNull(start);
        (start.UseShellExecute, start.WorkingDirectory, start.Arguments) = (false, Folder, "");
        start.ArgumentList.Clear();
        foreach (var argument in Arguments) start.ArgumentList.Add(argument);
        foreach (var (name, value) in environment)
            if (value == null) start.Environment.Remove(name);
            else start.Environment[name] = value;
    }

    public void Dispose() => made?.Dispose();

    public override string ToString() => "PushCommand { " + string.Join(" ", Arguments) + " }";
}

/// <summary>
/// That one commit may be sent to one branch, as it stood at one look: the only thing whoever publishes goes by.
/// There is one way to come by one, <see cref="PullRequestCombinations.BeforePublicationAsync"/>, which looks at
/// everything again in git and at the pull request as it was just read; nothing else can make one, and nothing
/// written down earlier (a combination's state, whether a source said it could be sent to) is taken on its word.
/// <para>
/// It permits, and it does nothing: it is not a push. But where a push made by it goes, and what the git that
/// sends reads, is not left to whoever sends: <see cref="PushAsync"/> gives the one command there is, whole and
/// once, started in a repository of the app's own, so that no setting of the person's repository is read by it
/// whatever is written there a moment later. What it says is of the moment it was made; the host is held to
/// <see cref="ExpectedOld"/> by that command's lease.
/// </para>
/// </summary>
internal sealed class MaySend
{
    // A new feature branch has no H or pull number. Its reviewed candidate
    // must descend from B. The empty lease expects the ref to be absent.
    internal static async Task<MaySend> NewBranchAsync(PullRequestHeadsOptions options, string repo,
        string remote, PrBinding binding, string runId, string candidate, IReadOnlyList<string> scope,
        CandidateTerms? terms, CancellationToken ct)
    {
        var link = binding.Link;
        if (link.Problem != null || link.Number != null || link.RunId != runId ||
            link.HeadRepositoryId != link.BaseRepositoryId || binding.Fork || link.HeadRef == link.BaseRef ||
            !link.HeadRef.StartsWith("refs/heads/", StringComparison.Ordinal) || PullRequestRefs.RefProblem(link.HeadRef) != null ||
            !link.BaseRef.StartsWith("refs/heads/", StringComparison.Ordinal) || PullRequestRefs.RefProblem(link.BaseRef) != null ||
            !PullRequestRefs.Run(runId) || candidate == binding.Base)
            throw new ArgumentException("Name one new feature branch in the reviewed repository.");
        var (push, why) = await PullRequestHeads.PushTargetAsync(options, repo, remote, binding, ct);
        if (push == null) throw new ArgumentException(why);
        async Task<string?> Still(CancellationToken at)
        {
            var gate = await PullRequestHeads.GateAsync(options, repo, "publish a new branch");
            if (gate.Status != null) return gate.Why ?? "The repository is no longer trusted.";
            var (problem, chain) = await PullRequestCombinations.HistoryAsync(options, repo, runId, binding.Base, candidate, terms, at);
            return problem ?? await PullRequestCombinations.ScopeProblemAsync(options, repo, chain, scope, at);
        }
        if (await Still(ct) is { } problem) throw new ArgumentException(problem);
        return new MaySend(candidate, link.HeadRef, "", remote, push, binding, runId, options, Still);
    }

    private readonly TimeProvider time;
    private readonly long made;
    private readonly PushTarget target;
    private readonly PullRequestHeadsOptions options;
    private readonly Func<CancellationToken, Task<string?>> still;
    private int asked;

    private MaySend(string commit, string branch, string expectedOld, string remote, PushTarget target, PrBinding binding, string runId, PullRequestHeadsOptions options, Func<CancellationToken, Task<string?>> still)
    {
        (time, this.target, this.options, this.still) = (options.Time, target, options, still);
        // The count of time passed, which only goes forward: what the permit's life is measured by.
        made = time.GetTimestamp();
        (Commit, Branch, ExpectedOld, Remote, PushAddress, Form, Host, Owner, Repository, Number, RunId, At) =
            (commit, branch, expectedOld, remote, target.Shown, target.Form, binding.Address.Host, binding.Address.Owner, binding.Address.Repo, binding.Address.Number, runId, time.GetUtcNow().UtcDateTime);
    }

    /// <summary>How long one stands: long enough to send at once, too short to wait on anything with.</summary>
    public static readonly TimeSpan Life = TimeSpan.FromMinutes(2);

    /// <summary>The candidate, by its full id: this commit and no other.</summary>
    public string Commit { get; }
    /// <summary>The pull request's branch, written in full (refs/heads/…).</summary>
    public string Branch { get; }
    /// <summary>Where that branch has to be still for the commit to be sent: the pull request's head as pinned and as just read.</summary>
    public string ExpectedOld { get; }
    /// <summary>
    /// The checkout's remote the pull request was fetched through, which at this look was a remote whose one address
    /// is <see cref="Owner"/>/<see cref="Repository"/> on <see cref="Host"/>, and every push address of which was
    /// that repository too. Said for the record: the push is not sent to this name, which the checkout's settings
    /// can point somewhere else a moment later.
    /// </summary>
    public string Remote { get; }
    /// <summary>
    /// Where the commit is sent, for a person to read: the remote's own push address as git resolved it at this
    /// look, in its own form (<see cref="Form"/>), without what stands before the host of an https address (a
    /// name, a password). It is said, and it is not what is sent to by whoever holds this: <see cref="PushAsync"/> is.
    /// </summary>
    public string PushAddress { get; }
    /// <summary>"https" or "ssh": the form of the remote's own push address, and so which credential of the person's the push is sent with.</summary>
    public string Form { get; }
    /// <summary>The host of the repository the pull request is into.</summary>
    public string Host { get; }
    /// <summary>The owner of the repository the pull request is into.</summary>
    public string Owner { get; }
    /// <summary>The repository the pull request is into.</summary>
    public string Repository { get; }
    /// <summary>The pull request's number there.</summary>
    public int Number { get; }
    /// <summary>The run this was asked for.</summary>
    public string RunId { get; }
    /// <summary>When it was made (UTC), by the clock the preparation was given and by nobody's word. For the record: how long it stands is not measured by the time of day (<see cref="StillGood"/>).</summary>
    public DateTime At { get; }

    /// <summary>
    /// Whether this may still be gone by: no more than <see cref="Life"/> has passed since it was made, by the
    /// count of time passed of the clock it was made with (<see cref="TimeProvider.GetTimestamp"/>), which only
    /// goes forward. The time of day is not asked: setting it back gives no time back, and setting it forward
    /// takes none away. Past that it is asked again.
    /// </summary>
    public bool StillGood() => time.GetElapsedTime(made) is var passed && passed >= TimeSpan.Zero && passed <= Life;

    /// <summary>Why <see cref="PushAsync"/> gave nothing, the last time it was asked; null while it has not been asked, and when it gave the command.</summary>
    public string? NotGiven { get; private set; }

    /// <summary>
    /// The one push this permits, whole: the folder git is started in, every argument, and the variables it is
    /// started with. Given once: whoever asks again is given nothing, so one permit is one push. Null too once it
    /// is no longer good (<see cref="StillGood"/>), where the person's repository is no longer what it was looked
    /// at as, and where what git is started with can't be made ready; <see cref="NotGiven"/> then says why.
    /// Whoever sends starts git with exactly this and adds nothing: no other argument, no setting, no variable
    /// that adds settings, no other folder; asks <see cref="StillGood"/> once more immediately before git is
    /// started; and disposes the command always, also where git was never started, failed or was cancelled.
    /// What git is started with is put onto the process (<see cref="PushCommand.Apply"/>) and is recorded nowhere.
    /// <para>
    /// Asked again in the person's repository, at this moment and before anything is given: that its settings
    /// are still ones the person trusts (<see cref="PullRequestHeads.GateAsync"/>), that the candidate is still
    /// kept there under its ref and is this commit, and that the commits and files the look went by are still
    /// what their ids say, in a repository that has its whole history
    /// (<see cref="PullRequestCombinations.HistoryAsync"/>), that what each of its commits changes is still within
    /// what may be changed (<see cref="PullRequestCombinations.ScopeProblemAsync"/>, every folder it reads held
    /// to its id again), and that the person's own settings name no file and no folder of hooks inside the
    /// repository (<see cref="PullRequestHeads.PointsBackAsync"/>). Not asked again: where the remote points and what
    /// the repository's settings say of addresses, because none of that is read by the git that sends.
    /// </para>
    /// <para>
    /// Where git is started. In a bare repository of the app's own, made for this one push in a folder for this
    /// account alone and removed when the command is disposed (<see cref="PullRequestHeads.SendingAsync"/>). It
    /// reaches the candidate's objects in the person's repository and has nothing else of it: no settings, no
    /// worktree's settings, no included file, no remote, no hook. The person's own settings (git's global file)
    /// and the system's are read: their credential helper, proxy, certificates and ssh command are theirs.
    /// </para>
    /// <para>
    /// The address is not among the arguments. Git is given the stand-in of this permit and the settings that turn
    /// it into the address found at the look (<see cref="PullRequestHeads.PushTargetAsync"/>). It is kept, though
    /// no setting of the repository's is read any more, for three things: an address may carry a credential, and
    /// an argument is seen by every program that lists processes; a rule the person writes into their own file
    /// after the look can't move a push given the stand-in, which no rule was written for; and the person's own
    /// rules for the address are then no reason to refuse. Exactly <see cref="Commit"/> goes to exactly
    /// <see cref="Branch"/>, and only while the branch is still at <see cref="ExpectedOld"/>; no hook, no tags, no
    /// submodule, no push option, no signing; the variables are those of every git command here
    /// (<see cref="PullRequestHeads.SafeEnvironment"/>), but that what is missing may be read, that a host's
    /// certificate is checked whatever a variable says, and that the repository is named (GIT_DIR).
    /// </para>
    /// </summary>
    public async Task<PushCommand?> PushAsync(CancellationToken ct = default)
    {
        PushCommand? No(string why) { NotGiven = why; return null; }
        if (Interlocked.Exchange(ref asked, 1) != 0) return No("This permit's push was asked for already, and a permit is one push. Observe the pull request again and ask for a permit again.");
        NotGiven = null;
        const string Late = "The permit is no longer good: it stands for a short time only. Observe the pull request again and ask for a permit again.";
        if (!StillGood()) return No(Late);
        string? moved;
        try { moved = await still(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { moved = "Whether the repository is still what the permit was given on couldn't be asked: " + ex.Message; }
        if (moved != null) return No(moved);
        if (!StillGood()) return No(Late);

        // Where the person's repository keeps its objects is asked again: the push reads them from the folders that were looked at, and a folder it borrows from since (which git would follow from there) was not.
        var (formatNow, objectsNow, borrows) = await PullRequestHeads.ObjectsAsync(options, target.Repository, ct);
        if (objectsNow == null) return No(borrows ?? "Where this repository keeps its objects can't be said now, so nothing is sent.");
        if (formatNow != target.Format || !objectsNow.SequenceEqual(target.Objects, StringComparer.Ordinal))
            return No("This repository keeps its objects in other folders than when the permit was given (objects/info/alternates in its git folder was changed), so nothing is sent from it. Observe the pull request again and ask for a permit again.");
        var (host, unmade) = await PullRequestHeads.SendingAsync(options, target.Format, target.Objects, ct);
        if (host == null) return No(unmade ?? "A repository to start the push in couldn't be made.");
        try
        {
            // The person's own settings, read by the git that sends, name nothing inside the person's repository (asked again: they may have changed since the look).
            if (await PullRequestHeads.PointsBackAsync(options, target.Repository, host, ct) is { } back)
            {
                host.Dispose();
                return No(back);
            }
            var environment = new Dictionary<string, string?>(PullRequestHeads.SafeEnvironment(options, network: true, settings: target.Settings), StringComparer.Ordinal)
            {
                ["GIT_SSL_NO_VERIFY"] = null, ["GIT_PUSH_OPTION_COUNT"] = null, ["GIT_DIR"] = host.Folder.Replace('\\', '/'),
            };
            // Git there still turns the stand-in into the address and nothing else (the person's own settings are read, and may have changed since the look).
            // (That the candidate is read from there is not asked on its own: it was just read from the same folders, and a push of a commit that can't be read sends nothing.)
            if (await PullRequestHeads.StandsAsync(options, host.Folder, target.Settings, target.Stand, target.Address, ct, host.Named) is { } not)
            {
                host.Dispose();
                return No("The push can no longer be pinned to its address: " + not);
            }
            return new PushCommand([
                "push", "--porcelain", "--no-verify", "--no-follow-tags", "--recurse-submodules=no", "--no-signed",
                $"--force-with-lease={Branch}:{ExpectedOld}", "--end-of-options", target.Stand, $"{Commit}:{Branch}",
            ], environment, host.Folder, host);
        }
        catch (Exception ex)
        {
            host.Dispose();
            if (ex is OperationCanceledException) throw;
            return No("What git is started with couldn't be made ready: " + ex.Message);
        }
    }

    /// <summary>What whoever sends still has to do, because nothing here can.</summary>
    private static readonly string[] Left =
    [
        "Send with the one command the permit gives (PushAsync), whole and with nothing added: the folder it says git is started in, its arguments, and the variables it puts onto the process that is about to be started (Apply), which are copied nowhere, logged nowhere and written into no record: they hold the address, which may carry a credential. Ask whether the permit is still good (StillGood) immediately before git is started, and start nothing when it is not. Dispose the command always: when git has ended, and also when git was never started, failed to start or was cancelled. It is given once. The folder is a repository of LlamaTree's own, made for this one push, that reaches the candidate's objects and has none of this repository's settings: nothing written into the repository's or a worktree's settings (a push address, a rewriting of addresses, a remote, an included file, a command for ssh, a credential helper) is read by the git that sends. The person's own settings (git's global file) and the system's are read. The address is not among the arguments: git is given a stand-in made for this permit and the settings that turn it into the remote's push address as it was found at this look.",
        "The address shown (PushAddress) is for a person to read, and is in the remote's own form (Form): over ssh where the remote's address or the person's rewriting makes it ssh, over https where it is https, so that it is sent with the credential the person has.",
        "That command sends exactly this commit to exactly this branch, and only while the branch is still at the expected commit (a lease on that value): never forced without it, and never from a ref of LlamaTree's own.",
        "Whether the account may push there, and what the host's rules for the branch require, are asked of the host by the sender.",
        "Whether the pull request is still open, and whether it is a draft, is not looked at here.",
        "This is of one moment, and says which (At): whoever sends asks for the command at the moment of sending, and where there is none any more (StillGood), or anything was waited for, the pull request is observed again and this is asked again.",
        "The remote was, at this look, one whose single address is the repository named here (host, owner, repository). A fork's branch is not in that repository: sending to one is not prepared by this.",
    ];

    /// <summary>The whole of <see cref="PullRequestCombinations.BeforePublicationAsync"/>.</summary>
    internal static async Task<PublicationCheck> AskAsync(PullRequestHeadsOptions options, string repo, PullRequestPins pins, PullRequestCombination combination, string publish, IReadOnlyList<string> scope, PrBinding binding,
        HeadsObservation now, CandidateTerms? terms, CancellationToken ct)
    {
        const string Never = "A commit made to be tested is never published: only a candidate is.";
        IReadOnlyList<string> remarks = now.Merge == null && now.MergeKnown ? [.. Left, "GitHub named no test merge of its own at this look, so none could be told apart from the candidate by its id."] : Left;
        PublicationCheck No(string why) => new(new Revalidation(RevalidationStage.Publication, RevalidationState.Refused, false, why), null, remarks);

        if (!GitIds.Full(publish)) return No("What is published is named by its full commit id.");
        if (!PullRequestRefs.Run(pins.RunId) || !PullRequestRefs.Id(pins.Id) || !PullRequestRefs.Id(combination.Id)) return No("Pins and a combination are named by the app's own ids.");
        if (await PullRequestHeads.GateAsync(options, repo, "prepare publication") is var gate && gate.Status != null) return No(gate.Why!);
        // What was read of the pull request has to say what GitHub's own merge is: without that it can't be told apart.
        if (!now.MergeKnown)
            return No("What was read of the pull request doesn't say what GitHub's own test merge is, so nothing could be told apart from it. Publication is prepared only on a snapshot of the pull request that says.");
        if (binding.Head != now.Head || binding.Base != now.Base) return No("The pull request as it was linked and as it was just read are not at the same head and base: observe it again.");
        if (await PullRequestCombinations.MovedAsync(RevalidationStage.Publication, options, repo, pins, now, combination, ct) is { } moved) return new(moved, null, remarks);

        // Whose the branch is, from what was just read of the pull request, not from what was written down when it was pinned.
        var source = PullRequestSource.Of(binding, pins.Source.Remote);
        if (!source.Publishable) return No(source.NotPublishable ?? "Nothing can be sent to this pull request's branch.");
        if (source.Problem is { } unnamed) return No(unnamed);
        if (binding.Link.RunId != pins.RunId || source.HeadRef != pins.Source.HeadRef || source.BaseRef != pins.Source.BaseRef || source.Kind != pins.Source.Kind)
            return No("The pull request as it was just read is not the one these pins are of (another run, branch or base).");

        // The remote the commits came through is, by its address now, the repository the pull request is into: a
        // name the pins carry is not taken on its word.
        // And a push through it would go to that repository and nowhere else, read as git resolves it; and the
        // git that sends is given what keeps it at that address (PushTargetAsync).
        var (pushTo, noRemote) = await PullRequestHeads.PushTargetAsync(options, repo, pins.Source.Remote, binding, ct);
        if (pushTo == null)
            return No(noRemote ?? $"The remote these pins were fetched through ({pins.Source.Remote}) is not {binding.BaseRepository} on {binding.Address.Host}, the repository the pull request is into, by the address this checkout has for it now. Nothing is prepared to be sent through it.");

        // The pins and the candidate, as git keeps them.
        if (await PullRequestHeads.ObjectAtAsync(options, repo, CandidateBuilder.RefOf(pins.RunId, PullRequestRefs.HeadName(pins.Id)), ct) != pins.Head.Commit
            || await PullRequestHeads.ObjectAtAsync(options, repo, CandidateBuilder.RefOf(pins.RunId, PullRequestRefs.BaseName(pins.Id)), ct) != pins.Base.Commit)
            return No("What git keeps as the pinned head and base is not what these pins say, so nothing is published on them.");
        if (combination.State == CombinationState.Superseded) return No("That combination no longer stands: " + combination.SupersededWhy);
        if (combination.Head != pins.Head.Commit || combination.Target != pins.Base.Commit || combination.RunId != pins.RunId) return No("That combination was made for another head or base than the ones pinned.");
        if (publish == now.Merge?.Commit) return No("That is GitHub's own test merge of the pull request. " + Never);
        var candidate = await PullRequestHeads.ObjectAtAsync(options, repo, CandidateBuilder.RefOf(pins.RunId, PullRequestRefs.CandidateName(combination.Id)), ct);
        var tested = await PullRequestHeads.ObjectAtAsync(options, repo, PullRequestRefs.Disposable(pins.RunId, combination.Id), ct);
        if (publish == tested || publish == combination.Commit) return No("That is the combination that was made to be tested, not the candidate. " + Never);
        if (candidate == null || publish != candidate || publish != combination.Candidate) return No("What is to be published is not the candidate that was combined with the target: only the commit this combination keeps as its candidate is.");

        // The base, like every commit this goes by, is read as its own bytes and held to its id.
        if ((await PullRequestHeads.CommitAsync(options, repo, pins.Base.Commit, ct)).Problem is { } untrue) return No(untrue);

        // What the candidate would bring with it, and what it changes.
        var (apart, chain) = await PullRequestCombinations.HistoryAsync(options, repo, pins.RunId, pins.Head.Commit, publish, terms, ct);
        if (apart != null) return No(apart);
        if (now.Merge != null && chain.Any(c => c.Commit == now.Merge.Commit)) return No("That commit holds GitHub's own test merge of the pull request. " + Never);
        if (await PullRequestCombinations.ScopeProblemAsync(options, repo, chain, scope, ct) is { } outside) return No(outside);

        // Where the two stand to each other, asked of git now: the candidate holds the base, or there is a
        // combination of exactly these two here that is what git makes of them by itself.
        if (!await PullRequestCombinations.HoldsAsync(options, repo, pins.Base.Commit, publish, ct))
        {
            const string Conflict = "The candidate and the target are in conflict. A resolution is a proposal: to bring the target into the pull request's branch it is approved as a merge, which is a new candidate and is tested as one.";
            if (tested == null) return No((await PullRequestCombinations.MergesAsync(options, repo, pins.Base.Commit, publish, ct)).Conflict ? Conflict : "There is no combination of that candidate with the target that could have been tested.");
            if (await PullRequestHeads.ParentsAsync(options, repo, tested, ct) is not [var first, var second] || first != pins.Base.Commit || second != publish)
                return No("What git keeps as that combination is not of the pinned base and this candidate.");
            var merges = await PullRequestCombinations.MergesAsync(options, repo, pins.Base.Commit, publish, ct);
            if (merges.Problem != null) return No("Whether the candidate and the target merge by themselves couldn't be asked again: " + merges.Problem);
            if (merges.Conflict || merges.Tree != await PullRequestHeads.TreeAsync(options, repo, tested, ct)) return No(Conflict);
        }

        return new(new Revalidation(RevalidationStage.Publication, RevalidationState.Current, true, "The pull request is where it was pinned, and the candidate is the one that was combined with its target: a change to its head and nothing else, within what it may change."),
            new MaySend(publish, source.HeadRef, pins.Head.Commit, pins.Source.Remote, pushTo, binding, pins.RunId, options, StillAsync), [.. remarks, .. pushTo.Remarks]);

        // What the permit's push asks of the person's repository at the moment it is given (MaySend.PushAsync): null when it is still what was looked at.
        async Task<string?> StillAsync(CancellationToken at)
        {
            if (await PullRequestHeads.GateAsync(options, repo, "send what was prepared") is var trusted && trusted.Status != null) return trusted.Why ?? "This repository's settings are not trusted now, so nothing is sent from it.";
            var kept = await PullRequestHeads.ObjectAtAsync(options, repo, CandidateBuilder.RefOf(pins.RunId, PullRequestRefs.CandidateName(combination.Id)), at);
            if (kept != publish)
                return kept == null ? "The candidate is no longer kept in this repository (its ref is gone), so nothing is sent. Prepare it again." : "What this repository keeps as the candidate is another commit than the one that was permitted, so nothing is sent.";
            if ((await PullRequestHeads.CommitAsync(options, repo, pins.Base.Commit, at)).Problem is { } untrueNow) return untrueNow;
            // History and what each commit changes, both from bytes held to their ids at this moment: a folder of a commit in the middle is read again like any other.
            var (apartNow, chainNow) = await PullRequestCombinations.HistoryAsync(options, repo, pins.RunId, pins.Head.Commit, publish, terms, at);
            return apartNow ?? await PullRequestCombinations.ScopeProblemAsync(options, repo, chainNow, scope, at);
        }
    }
}

internal static partial class PullRequestCombinations
{
    /// <summary>Whether <paramref name="commit"/> holds <paramref name="ancestor"/>.</summary>
    internal static Task<bool> HoldsAsync(PullRequestHeadsOptions options, string repo, string ancestor, string commit, CancellationToken ct) => InsideAsync(options, repo, ancestor, commit, ct);

    /// <summary>What git makes of <paramref name="ours"/> and <paramref name="theirs"/> by its own rules alone, asked now: a tree, a conflict, or why it can't be asked.</summary>
    internal static async Task<(string? Problem, bool Conflict, string? Tree)> MergesAsync(PullRequestHeadsOptions options, string repo, string ours, string theirs, CancellationToken ct)
    {
        var common = await Git(options, repo, ["merge-base", ours, theirs], ct);
        var attributes = await MergeAttributesAsync(options, repo, ours, theirs, common.Ok && GitIds.Full(common.Text.Trim()) ? common.Text.Trim() : null, ct);
        if (attributes.Problem != null) return (attributes.Problem, false, null);
        if (attributes.OwnFile || attributes.Custom.Count > 0) return (null, true, null);
        if (await EmptyTreeAsync(options, repo, ct) is not { } empty) return ("git couldn't be told to merge without attributes.", false, null);
        var merged = await MergeTreeAsync(options, repo, empty, ours, theirs, null, ct);
        return merged.Exit switch { 0 => (null, false, merged.Tree), 1 => (null, true, null), _ => (merged.Error, false, null) };
    }

    // ---------------------------------------------------------------- what is never published

    /// <summary>
    /// A question, and no more than that: why <paramref name="commit"/> is not what the combination
    /// <paramref name="combinationId"/> of <paramref name="runId"/> could ever have published onto a branch at
    /// <paramref name="head"/>; null when it is. It keeps nothing from being pushed, and a null permits nothing by
    /// itself: what permits is <see cref="BeforePublicationAsync"/>, which asks this and more. The rule is said by
    /// what may be published, not by a list of what may not: exactly the commit this combination keeps as its
    /// candidate, with a history that is a change to the head and nothing else (<see cref="HistoryAsync"/>). So
    /// GitHub's test merge, a combination made to be tested, what a landing was checked as, anything kept here for
    /// another purpose, and any commit made on one of those, is refused, as is whatever can't be checked.
    /// </summary>
    public static async Task<string?> PublishRefusalAsync(PullRequestHeadsOptions options, string repo, string runId, string combinationId, string commit, string head, PrTestMerge? testMerge = null, CandidateTerms? terms = null, CancellationToken ct = default)
    {
        const string Never = "A commit made to be tested is never published: only a candidate is.";
        if (!GitIds.Full(commit) || !GitIds.Full(head)) return "What is published, and what it is published onto, are named by full commit ids.";
        if (!PullRequestRefs.Run(runId) || !PullRequestRefs.Id(combinationId)) return "A combination is named by the app's own ids.";
        if (await Closed(options, repo, "say what may be published") is { } gate) return gate.Why;
        if (commit == testMerge?.Commit) return "That is GitHub's own test merge of the pull request. " + Never;
        if (commit == await PullRequestHeads.ObjectAtAsync(options, repo, PullRequestRefs.Disposable(runId, combinationId), ct)) return "That commit is a combination that was made here to be tested. " + Never;
        var (apart, chain) = await HistoryAsync(options, repo, runId, head, commit, terms, ct);
        if (apart != null) return apart;
        if (testMerge != null && chain.Any(c => c.Commit == testMerge.Commit)) return "That commit holds GitHub's own test merge of the pull request. " + Never;
        return commit == await PullRequestHeads.ObjectAtAsync(options, repo, CandidateBuilder.RefOf(runId, PullRequestRefs.CandidateName(combinationId)), ct) ? null
            : "That commit is not the one this combination keeps as its candidate. Only that commit is ever published.";
    }

    // ---------------------------------------------------------------- looking again

    /// <summary>
    /// How the pull request as it is now (<paramref name="now"/>) stands to <paramref name="pins"/>; null when both
    /// its head and its base are where they were pinned.
    /// </summary>
    internal static async Task<Revalidation?> MovedAsync(string stage, PullRequestHeadsOptions options, string repo, PullRequestPins pins, HeadsObservation now, PullRequestCombination? combination, CancellationToken ct)
    {
        if (!GitIds.Full(now.Head) || !GitIds.Full(now.Base)) return new(stage, RevalidationState.Refused, false, "What was read of the pull request doesn't name its head and base by full commit ids.");
        var (headMoved, baseMoved) = (now.Head != pins.Head.Commit, now.Base != pins.Base.Commit);
        if (!headMoved && !baseMoved) return null;
        var state = RevalidationState.BaseMoved;
        if (headMoved)
        {
            var here = await Git(options, repo, ["cat-file", "-e", now.Head + "^{commit}"], ct);
            var builds = here.Ok ? await Git(options, repo, ["merge-base", "--is-ancestor", pins.Head.Commit, now.Head], ct) : null;
            state = builds == null || builds.ExitCode is not (0 or 1) ? RevalidationState.HeadMoved : builds.Ok ? RevalidationState.HeadAdvanced : RevalidationState.Rewritten;
        }
        var what = state switch
        {
            RevalidationState.BaseMoved => $"The branch the pull request is into moved ({GitIds.Short(pins.Base.Commit)} then, {GitIds.Short(now.Base)} now): what the candidate was combined with is not what it would be merged into.",
            RevalidationState.HeadAdvanced => $"The pull request's branch has new commits on it ({GitIds.Short(pins.Head.Commit)} then, {GitIds.Short(now.Head)} now).",
            RevalidationState.Rewritten => $"The pull request's branch was rewritten: it no longer holds {GitIds.Short(pins.Head.Commit)}, which the work was made on. Nothing decided on the earlier diff is decided of what is there now.",
            _ => $"The pull request's branch is somewhere else ({GitIds.Short(now.Head)}), and that commit isn't here to say whether it was added to or rewritten: taken for rewritten until it is fetched.",
        } + (headMoved && baseMoved ? " The branch it is into moved as well." : "");
        var why = what + " What was shown before is kept as it was, as history; the pull request has to be fetched and combined afresh.";
        return new(stage, state, false, why, FreshCombination: true, NewDecision: headMoved, History: combination?.Supersede(what));
    }

    /// <summary>
    /// Before work on <paramref name="pins"/> is scheduled: the repository is trusted and the pull request is still
    /// where it was pinned, or the work isn't started on what is no longer there. "Current" is said only after git
    /// answered in that folder that the pinned head and base are commits it has: of a folder that is gone, or
    /// that holds no repository, nothing is said to be current.
    /// </summary>
    public static async Task<Revalidation> BeforeSchedulingAsync(PullRequestHeadsOptions options, string repo, PullRequestPins pins, HeadsObservation now, CancellationToken ct = default)
    {
        static Revalidation No(string why) => new(RevalidationStage.Scheduling, RevalidationState.Refused, false, why);
        if (await Closed(options, repo, "schedule work on the pull request") is { } gate) return No(gate.Why);
        if (!GitIds.Full(pins.Head.Commit) || !GitIds.Full(pins.Base.Commit)) return No("The pins don't name the pull request's head and base by full commit ids.");
        foreach (var (commit, what) in new[] { (pins.Head.Commit, "head"), (pins.Base.Commit, "base") })
            if (!(await Git(options, repo, ["cat-file", "-e", commit + "^{commit}"], ct)).Ok)
                return No($"Git didn't answer in this folder that it has the pull request's pinned {what} ({GitIds.Short(commit)}): the folder is gone or holds no repository, or the commit isn't in it. No work is scheduled on it; fetch the pull request here again.");
        return await MovedAsync(RevalidationStage.Scheduling, options, repo, pins, now, null, ct)
            ?? new(RevalidationStage.Scheduling, RevalidationState.Current, true, "The pull request is where it was pinned: work starts from its head.");
    }

    /// <summary>
    /// Before a candidate's result is accepted: the pull request is still where it was pinned;
    /// <paramref name="candidate"/> is a change to the pinned head and nothing else (<see cref="HistoryAsync"/>: no
    /// commit of the person's own, no merge nobody approved, nothing made here to be tested); and what its commits
    /// change is within <paramref name="scope"/>, which has to name something (none is none allowed), and touches
    /// no protected file (<see cref="Protected"/>), whatever the scope.
    /// </summary>
    /// <param name="combination">A combination made earlier for these pins, when there is one: it becomes history when something moved.</param>
    public static async Task<Revalidation> BeforeAcceptingAsync(PullRequestHeadsOptions options, string repo, PullRequestPins pins, string candidate, IReadOnlyList<string> scope, HeadsObservation now, PullRequestCombination? combination = null,
        CandidateTerms? terms = null, CancellationToken ct = default)
    {
        static Revalidation No(string why) => new(RevalidationStage.Accepting, RevalidationState.Refused, false, why);
        if (await Closed(options, repo, "accept a result for the pull request") is { } gate) return No(gate.Why);
        if (await MovedAsync(RevalidationStage.Accepting, options, repo, pins, now, combination, ct) is { } moved) return moved;
        var (apart, chain) = await HistoryAsync(options, repo, pins.RunId, pins.Head.Commit, candidate, terms, ct);
        if (apart != null) return No(apart);
        return await ScopeProblemAsync(options, repo, chain, scope, ct) is { } outside ? No(outside)
            : new(RevalidationStage.Accepting, RevalidationState.Current, true, "The pull request is where it was pinned, and the candidate is a change to its head and nothing else, within what it may change.");
    }

    /// <summary>
    /// The one look before publication, and the one way anything is allowed to be sent: it returns either why not,
    /// or a <see cref="MaySend"/> that names the commit, the branch and where that branch has to be still. It takes
    /// nothing on the word of what was written down earlier. All of this is asked again, of git and of what was
    /// just read of the pull request:
    /// <list type="bullet">
    /// <item>the repository is trusted;</item>
    /// <item><paramref name="now"/> is a reading that says what GitHub's own test merge is (a snapshot: a link alone
    /// doesn't), and agrees with <paramref name="binding"/>; the pull request is where it was pinned;</item>
    /// <item>its branch is one of the repository it is into, as <paramref name="binding"/> says now, and the one pinned;</item>
    /// <item>the pinned head and base are what git keeps under their names;</item>
    /// <item><paramref name="publish"/> is exactly the commit git keeps as this combination's candidate: not GitHub's
    /// merge, not the combination, not what a landing was checked as, not anything made on one of them;</item>
    /// <item>its history is a change to the head and nothing else (<see cref="HistoryAsync"/>);</item>
    /// <item>what its commits change is within <paramref name="scope"/>, the run's real scope, which has to name
    /// something, and touches no protected file;</item>
    /// <item>the candidate holds the base already, or git keeps a combination of exactly the base and the candidate
    /// here and it is what git makes of the two by itself now (a conflict, or a resolution that is still a
    /// proposal, is settled first as an approved merge, which is a new candidate).</item>
    /// </list>
    /// It doesn't push and can't keep anything from being pushed; <see cref="PublicationCheck.Remarks"/> says what
    /// whoever sends still has to do itself.
    /// </summary>
    /// <param name="binding">The pull request as it is linked, read again now.</param>
    /// <param name="now">A snapshot of the pull request read now (<see cref="HeadsObservation.Of(PrSnapshot)"/>).</param>
    public static Task<PublicationCheck> BeforePublicationAsync(PullRequestHeadsOptions options, string repo, PullRequestPins pins, PullRequestCombination combination, string publish, IReadOnlyList<string> scope, PrBinding binding,
        HeadsObservation now, CandidateTerms? terms = null, CancellationToken ct = default) =>
        MaySend.AskAsync(options, repo, pins, combination, publish, scope, binding, now, terms, ct);
}
