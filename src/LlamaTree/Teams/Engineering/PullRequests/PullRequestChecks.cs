using System.Globalization;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// What the checks of a linked pull request come to: one function of one reading (<see cref="PrSnapshot"/> and
/// <see cref="PrObservation"/>), of how current the watch says it is, and of the head and base that are asked about.
/// It asks GitHub nothing, has no clock but the time handed over, comes to the same for the same facts in whatever
/// order they are given, and throws nothing: what can't be read is a decision that says so.
/// <para>
/// A check is one thing with every delivery of it kept: a job is known by who made it, its workflow, what started
/// the workflow and its name, and a commit status by its context. Only what is reported against the head counts.
/// A job is known by GitHub's number for its workflow and never by the name the workflow shows; where the workflow
/// was not read the check says so (<see cref="PrCheckTie.Unknown"/>) and is another thing than the tied one.
/// Of one workflow run the latest go stands; a later go that is queued or under way takes everything the go before
/// it came to with it (<see cref="PrCheckState.Rerunning"/>), and one that is over and reported nothing under a name
/// leaves that name with nothing current (<see cref="PrCheckState.OlderAttempt"/>), but for one case: a later go
/// that ended in success, of a run that was of this head throughout, leaves a job it does not list with the
/// success it had before. That rests on an assumption that was not checked against GitHub (that such a go went
/// only at the jobs that had failed), and is said beside wherever it is used (<see cref="PrCheckFact.CarriedOver"/>).
/// Of several runs of one workflow for the same event on this head, one that is not over takes what the others
/// came to with it; where the reading says the order of the runs (GitHub's number for each among the runs of its
/// workflow, in the snapshot's goes or in what was read beside them, the two not disagreeing) the latest stands
/// alone, and where it does not, all are held: the same is that, and anything else is
/// <see cref="PrCheckState.Mixed"/>. Of one app's check runs under one name with no workflow run, the one begun
/// last stands where the reading says when each began. Ids are never read as an order.
/// </para>
/// <para>
/// When a go at a run began is GitHub's own word for the go (<see cref="PrRunAttempt.StartedAt"/>), where the reading
/// has it: the last goes at two runs are in the order they began in, so a go at an older run again is the later word
/// for certain, whatever jobs it lists. Where it is not said of both (a reading kept from before), only when each job
/// began is known: a go is then placed between the earliest and the latest beginning of the jobs listed for it, and
/// one run's last go is before another's only where the latest of the one is before the earliest of the other. A go
/// at the failed jobs alone that also lists the jobs it did not go at again, with the time they first began, is
/// thereby as early as its first go and is never before a run in between: both stand, and a failure in it is not lost.
/// Where two runs of one workflow cannot be put in order this way or by GitHub's numbers, what they came to is
/// held together and anything but the same is <see cref="PrCheckState.Mixed"/>, never a pass. UNVERIFIED about
/// GitHub, and gone by all the same: that an earlier go, asked for by its number, answers with its own beginning and not the latest go's (the reader's
/// note); that a job's beginning is at or after the beginning of the go it ran in and that jobs wait in a queue no
/// longer than runs are apart (only where a go's own beginning is not said); whether a go at the failed jobs lists the others, and
/// with which times; that the numbers of the runs of one workflow count up; that GitHub goes by the latest of an
/// app's check runs of one name; that a required check which was skipped is met.
/// </para>
/// <para>
/// The decision rests on the pull request itself, its check runs, its commit statuses, its workflow runs, what
/// GitHub requires of the branch and the project's list, and on nothing else of the reading. Reviews, comments and
/// review threads that were not read whole take nothing from it: anyone who can comment can make there be more of
/// those than are read. They bear only on what GitHub requires for a merge beside the checks, which is said to be
/// not known then (<see cref="PrChecksDecision.ReviewsRead"/>). A source it does rest on that was not read whole
/// keeps it from passing: where reading again can change that the next thing is to read again
/// (<see cref="PrChecksReason.SourceIncomplete"/>), and where it cannot (more than one reading reads, something
/// GitHub does not answer to this account) a person has to look (<see cref="PrChecksReason.SourceLimit"/>). Which
/// of the two it is is the reader's to say and is not worked out here: <see cref="GitHubCut.Clears"/> of the source
/// in <see cref="PrObservation.Cuts"/>, and for a reading kept from before that was said, the reader's own table of
/// reasons (<see cref="GitHubClears.Of"/>), where a reason nobody knows promises nothing.
/// </para>
/// <para>
/// A name is the one required only letter for letter. A reading shows a name with what can't be seen taken out, so
/// two names of GitHub's can show as one; beside it the reading has the digest of the name as GitHub gave it, and a
/// check meets a requirement only when both digests are known and the same. One that only shows like it, and
/// everything in a reading kept from before the digests were read, is <see cref="PrCheckState.NameUnknown"/>: not
/// known, and never a pass.
/// </para>
/// <para>
/// What is required comes from two lists that are never made one: GitHub's own requirements for the branch, where
/// they were read whole, and the project's own list, where it keeps one. Everything either names is required, and
/// both have to hold. Passing is said only when what it rests on was read whole and is current, both lists are
/// known (or the project keeps none), at least one thing is required, and every one of them passed in the sense of
/// each list. A skipped check meets what GitHub alone requires, as it does on GitHub, unless that is turned off
/// (<see cref="PrChecksRules.SkippedSatisfiesHost"/>), and never what the project expects. What the project expects
/// of the repository's own workflows is met only by a job of a workflow whose file the reading names and the pull
/// request does not change (<see cref="PrChecksAsk.ChangedPaths"/>): a pull request, a fork's too, can bring a
/// workflow with a job of any name, and by its name alone such a job is <see cref="PrCheckState.NameOnly"/>, not a
/// pass. A producer the list names (an app, whoever posts a status) is held by that instead.
/// </para>
/// <para>
/// What the review of the sixth and seventh rounds added. A required check met by a skip (or, where that is turned
/// on, by ending neutral) counts as GitHub counts it, and is never worded as passed: the reason is its own
/// (<see cref="PrChecksReason.RequiredMetBySkip"/>) and the sentence says how many passed and how many were skipped.
/// That the pull request is a draft is said in a note and changes nothing (<see cref="PrChecksDecision.Draft"/>).
/// What the pull request changes is gone by only as paths in git's own form, every entry; otherwise it is not
/// worked out, and never "unchanged". Where GitHub's numbers for two runs of one workflow and the times their goes
/// began say two orders, neither run is taken for the later: both stand, and that is said. What is next follows
/// the reader's word on whether reading again can clear what was not read whole, for what a pass rests on beside
/// the check and for what GitHub requires alike: read again where it can, a person's to look at where it cannot.
/// Every sentence here has the names of GitHub's in it as code spans, as many as fit whole and the rest counted,
/// and is cut by the one cut that never falls inside a name (<see cref="PrShown.Names"/>, <see cref="PrShown.Cut"/>);
/// a name with the shape of a credential in it is not shown at all.
/// </para>
/// </summary>
internal static class PullRequestChecks
{
    /// <summary>The longest <see cref="PrChecksDecision.Why"/>, the longest note, the most notes, and the most names and the longest name put into a sentence.</summary>
    public const int MaxWhy = 1000, MaxNote = 500, MaxNotes = 30, MaxNames = 5, MaxName = 80;

    private const string Record = "prChecksDecision";

    /// <summary>The states of something required, in the order they are gone by.</summary>
    private static readonly string[] Order =
    [
        PrCheckState.Failed, PrCheckState.TimedOut, PrCheckState.Cancelled, PrCheckState.ActionRequired, PrCheckState.Mixed, PrCheckState.WrongProducer, PrCheckState.ProducerUnknown, PrCheckState.NameUnknown, PrCheckState.NameOnly, PrCheckState.OtherCommit,
        PrCheckState.OlderAttempt, PrCheckState.StaleOnHost, PrCheckState.Unknown, PrCheckState.Skipped, PrCheckState.Neutral, PrCheckState.Missing, PrCheckState.NotSeen,
    ];

    /// <summary>Still to end. Said only after everything waiting cannot cure.</summary>
    private static readonly string[] Later = [PrCheckState.Rerunning, PrCheckState.Pending];

    /// <summary>Ended, and not with a pass: known, and a no.</summary>
    private static bool Ended(string state) => state is PrCheckState.Failed or PrCheckState.TimedOut or PrCheckState.Cancelled or PrCheckState.ActionRequired;

    private static bool Waiting(string state) => state is PrCheckState.Pending or PrCheckState.Rerunning;

    // ---------------------------------------------------------------- what a decision is of

    /// <summary>What a decision of <paramref name="ask"/> is of: see <see cref="PrChecksDecision.Binding"/>. Never thrown from; what can't be read has a binding of its own.</summary>
    public static string BindingOf(PrChecksAsk ask)
    {
        try
        {
            var (s, o, rules) = (ask.Snapshot, ask.Observation, ask.Rules ?? new());
            var policy = o?.HostPolicy;
            return Canonical.Digest(Record, new JsonObject
            {
                ["link"] = s?.Link, ["head"] = s?.Head, ["base"] = s?.Base, ["snapshot"] = s?.Fingerprint,
                ["asked"] = ask.Link?.Fingerprint, ["observed"] = Observed(o),
                // What was asked: a decision said of a reading that is not known to be how things are now, or asked about another head or base, is another decision.
                ["freshness"] = ask.Freshness, ["askedHead"] = ask.Head, ["askedBase"] = ask.Base,
                ["changed"] = ask.ChangedPaths == null ? null : FactRules.Set(ask.ChangedPaths.Where(p => p != null).Distinct(StringComparer.Ordinal)),
                ["paths"] = FactRules.Set((o?.Runs ?? []).Where(r => r is { RunId: not null }).Select(r => r.RunId + "\n" + r.Path).Distinct(StringComparer.Ordinal)),
                ["cuts"] = FactRules.Set((o?.Cuts ?? []).Where(x => x is { Source: not null }).Select(x => x.Source + ":" + x.Clears).Distinct(StringComparer.Ordinal)),
                ["details"] = FactRules.Set((o?.Details ?? []).Where(x => x is { Source: not null }).Select(x => x.Source + ":" + x.State).Distinct(StringComparer.Ordinal)),
                ["policy"] = policy == null ? null : new JsonObject
                {
                    ["protected"] = policy.Protected, ["strict"] = policy.Strict, ["approvals"] = policy.RequiredApprovals,
                    // What else GitHub requires for a merge: a decision that says other things of that is another decision.
                    ["codeOwner"] = policy.CodeOwnerReview, ["lastPush"] = policy.LastPushApproval, ["threads"] = policy.ThreadResolution, ["dismissStale"] = policy.DismissStaleReviews,
                    ["mayBlock"] = FactRules.Set((policy.MayBlockMerge ?? []).Where(m => m != null).Distinct(StringComparer.Ordinal)),
                    ["required"] = FactRules.Set(policy.RequiredChecks.Select(c => Canonical.Text(new JsonObject { ["context"] = c.Context, ["app"] = c.AppId, ["from"] = c.From, ["name"] = c.NameDigest })).Distinct(StringComparer.Ordinal)),
                    ["rules"] = FactRules.Set(policy.RuleTypes.Distinct(StringComparer.Ordinal)),
                },
                ["project"] = o?.ProjectExpectations?.Digest,
                ["rules"] = new JsonObject
                {
                    ["skipped"] = rules.SkippedSatisfiesHost, ["neutral"] = rules.NeutralSatisfiesHost, ["maxAge"] = rules.MaxAge?.Ticks.ToString(CultureInfo.InvariantCulture),
                    ["accepted"] = rules.AcceptedProducers == null ? null : FactRules.Set(rules.AcceptedProducers.Where(p => p != null).Distinct(StringComparer.Ordinal)),
                },
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Canonical.Digest(Record + ".unreadable", null);
        }
    }

    /// <summary>Everything a decision reads beside the snapshot, as one value: which pull request it is of, which app made each check, which status is the latest, what is queued, which workflow each run is of, and the order of the runs.</summary>
    private static JsonNode? Observed(PrObservation? o)
    {
        static JsonArray Each(IEnumerable<JsonObject> items) => FactRules.Set(items.Select(i => Canonical.Text(i)).Distinct(StringComparer.Ordinal));
        var pull = o?.Pull?.Pull;
        return new JsonObject
        {
            ["link"] = o?.Link,
            ["pull"] = pull == null ? null : new JsonObject
            {
                ["number"] = pull.Number, ["node"] = pull.NodeId, ["head"] = pull.Head?.Sha, ["base"] = pull.Base?.Sha, ["headRepository"] = pull.Head?.Repo?.NodeId, ["baseRepository"] = pull.Base?.Repo?.NodeId,
            },
            ["checkRuns"] = Each((o?.CheckRuns ?? []).Where(r => r != null).Select(r => new JsonObject { ["id"] = r.Id, ["app"] = r.AppId, ["slug"] = r.AppSlug, ["suite"] = r.SuiteId, ["name"] = r.NameDigest, ["started"] = r.StartedAt is { } at ? FactRules.Time(at) : null })),
            ["statuses"] = Each((o?.Statuses ?? []).Where(x => x != null).Select(x => new JsonObject { ["id"] = x.Id, ["effective"] = x.Effective })),
            ["suites"] = Each((o?.Suites ?? []).Where(x => x != null).Select(x => new JsonObject { ["id"] = x.Id, ["commit"] = x.Commit, ["status"] = x.Status, ["app"] = x.AppSlug, ["appId"] = x.AppId, ["runs"] = x.LatestRuns })),
            ["runs"] = Each((o?.Runs ?? []).Where(r => r != null).Select(r => new JsonObject { ["run"] = r.RunId, ["attempt"] = r.Attempt, ["workflow"] = r.WorkflowId, ["number"] = r.RunNumber })),
        };
    }

    /// <summary>
    /// Whether what was read beside a snapshot is of the pull request the snapshot is of: the link that was handed
    /// over is the one the snapshot names, and the pull request that was read has that link's number, its own id, its
    /// repositories, and the snapshot's head and base. A reading that itself names the link it is of
    /// (<see cref="PrObservation.Link"/>) has to name the snapshot's, and is then gone by with no link handed over;
    /// one that names none (kept from before it did) needs the link itself, and without it the answer is no. With no
    /// link handed over the number and the id of the pull request that was read are held against nothing here (a
    /// snapshot keeps the link's fingerprint, not its number): the decision carries them, and whoever keeps the link
    /// asks <see cref="PrChecksDecision.IsOf"/>.
    /// </summary>
    internal static bool OfOnePullRequest(PrLink? link, PrSnapshot s, PrObservation o)
    {
        // A reading that names the link it is of is held to that; the reader made it for that link, of the pull request that is its.
        if (o.Link != null && o.Link != s.Link) return false;
        if (link == null && o.Link != null) return o.Pull?.Pull is { } read && read.Head?.Sha == s.Head && read.Base?.Sha == s.Base;
        if (link is not { Number: not null, NodeId: not null, Problem: null } || o.Pull?.Pull is not { } pull) return false;
        return link.Fingerprint == s.Link && pull.Number == link.Number && pull.NodeId == link.NodeId && pull.Base?.Repo?.NodeId == link.BaseRepositoryId
            && pull.Head?.Repo?.NodeId == link.HeadRepositoryId && pull.Head?.Sha == s.Head && pull.Base?.Sha == s.Base;
    }

    /// <summary>
    /// Whether <paramref name="decision"/> can still be gone by for <paramref name="now"/>: it was of a reading to go
    /// by, <paramref name="now"/> is one too, it is of the very same link, head, base, reading, requirements, rules and
    /// everything read beside them, and worked out again it comes to the same. Anything that moved makes it stale: it
    /// is worked out again, never carried over.
    /// </summary>
    public static bool StillOf(PrChecksDecision decision, PrChecksAsk now)
    {
        if (decision is not { Current: true } || now == null) return false;
        var again = Decide(now);
        return again.Current && again.Binding == decision.Binding && again.State == decision.State && again.Reason == decision.Reason;
    }

    // ---------------------------------------------------------------- deciding

    /// <summary>
    /// What the checks come to. Where no link is handed over (<see cref="PrChecksAsk.Link"/> null) the reading is held
    /// only to the link it says itself that it is of, and the number and id of the pull request that was read are held
    /// against nothing here: a caller that hands over no link must ask <see cref="PrChecksDecision.IsOf"/> with the link
    /// it keeps before it goes by the decision.
    /// </summary>
    public static PrChecksDecision Decide(PrChecksAsk ask)
    {
        try { return Work(ask); }
        // Nothing here is meant to throw. Whatever does was handed over in a shape nobody reads, and is said to be that.
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Early(ask, PrChecksReason.SnapshotInvalid, HostedFact.Unknown, NextAction.Refresh, "What was handed over as the reading of the pull request is not of the shape that is read. Nothing is gone by.");
        }
    }

    private static PrChecksDecision Early(PrChecksAsk? ask, string reason, string state, string next, string why) =>
        new(state, reason, [reason], why, next, false, null, null, null, null, ask == null ? Canonical.Digest(Record + ".unreadable", null) : BindingOf(ask), PrSideState.Unknown, PrSideState.Unknown, [], [], [], []);

    /// <summary>A name of GitHub's, as it is put into a sentence: <see cref="PrShown.Name"/>, the one way for every name.</summary>
    internal static string Shown(string? name) => PrShown.Name(name);

    /// <summary>
    /// A sentence of LlamaTree's, with the one list of names of GitHub's that may be in it kept apart until it is known how long the sentence may be: then as many
    /// names as fit whole are in it and the others are counted (<see cref="PrShown.Names"/>), so no cut ever falls inside a name. The cut that is left for a sentence
    /// too long without any name is <see cref="PrShown.Cut"/>, the one cut there is.
    /// </summary>
    private readonly record struct Sentence(string Before, IReadOnlyList<string?>? Names = null, string After = "")
    {
        public string In(int max) => PrShown.Cut(Names is not { Count: > 0 } ? Before + After : Before + PrShown.Names(Names, MaxNames, max - Before.Length - After.Length) + After, max);
    }

    /// <summary>The sources a decision about the checks rests on (beside what GitHub requires and the project's list, which are said for themselves). What was said on the pull request is not among them.</summary>
    private static readonly string[] Rested = [PrSource.Pull, PrSource.Checks, PrSource.Statuses, PrSource.Actions];

    private static readonly string[] Said = [PrSource.Reviews, PrSource.ReviewComments, PrSource.Conversation, PrSource.Threads];

    /// <summary>
    /// Whether a source that was not read whole may be whole the next time it is read, with nothing changed: the
    /// reader's word for that source (<see cref="GitHubCut.Clears"/>), and where the reading has none, what the
    /// reader's table makes of the source's reason (<see cref="GitHubClears.Of"/>). Nothing of it is decided here.
    /// </summary>
    internal static bool ClearsByReadingAgain(PrSourceStatus source, PrObservation? observation) =>
        ((observation?.Cuts ?? []).FirstOrDefault(c => c != null && c.Source == source.Source)?.Clears ?? GitHubClears.Of(source.Reason)) == GitHubClears.Later;

    private static string StateOf(string status, string? conclusion) => status switch
    {
        PrCheckStatus.Queued or PrCheckStatus.InProgress or PrCheckStatus.Waiting => PrCheckState.Pending,
        PrCheckStatus.Completed => conclusion switch
        {
            PrConclusion.Success => PrCheckState.Passed,
            // A run GitHub could not start did not pass anything: a failure, and of how the checks are set up (which the sorting of failures says).
            PrConclusion.Failure or PrConclusion.Error or PrConclusion.StartupFailure => PrCheckState.Failed,
            PrConclusion.Neutral => PrCheckState.Neutral,
            PrConclusion.Cancelled => PrCheckState.Cancelled,
            PrConclusion.Skipped => PrCheckState.Skipped,
            PrConclusion.TimedOut => PrCheckState.TimedOut,
            PrConclusion.ActionRequired => PrCheckState.ActionRequired,
            PrConclusion.Stale => PrCheckState.StaleOnHost,
            _ => PrCheckState.Unknown,
        },
        _ => PrCheckState.Unknown,
    };

    /// <summary>What several results that stand together come to: the same is that; passed and still to end is still to end; anything else is mixed.</summary>
    private static string Together(IReadOnlyCollection<string> states)
    {
        var distinct = states.Distinct(StringComparer.Ordinal).ToList();
        return distinct.Count == 1 ? distinct[0]
            : distinct.All(s => s == PrCheckState.Passed || Waiting(s)) ? distinct.Contains(PrCheckState.Rerunning) ? PrCheckState.Rerunning : PrCheckState.Pending
            : PrCheckState.Mixed;
    }

    private static string? WhyOf(string state) => state switch
    {
        PrCheckState.Passed => null,
        PrCheckState.Failed => "It failed on this head.",
        PrCheckState.Pending => "It is still to end.",
        PrCheckState.Rerunning => "It is being gone at again: what the go before came to is history.",
        PrCheckState.Missing => "No check of that name is on this head.",
        PrCheckState.NotSeen => "No check of that name was among what was read, and not everything was read.",
        PrCheckState.Skipped => "GitHub says it was skipped. That is not a pass.",
        PrCheckState.Neutral => "GitHub says it ended neutral. That is not a pass.",
        PrCheckState.Cancelled => "It was cancelled.",
        PrCheckState.TimedOut => "It timed out.",
        PrCheckState.ActionRequired => "GitHub says it waits on someone to do something there.",
        PrCheckState.StaleOnHost => "GitHub gave it up as out of date.",
        PrCheckState.OtherCommit => "It is reported against another commit than this head.",
        PrCheckState.OlderAttempt => "Its result is of an earlier go at its run, or of an earlier run of its workflow, and the later one reported nothing under this name.",
        PrCheckState.NameOnly => "A job of that name passed, and the workflow it is a job of is not shown to be one the base has unchanged: the pull request can have brought it. By its name alone it is not the check that was meant.",
        PrCheckState.WrongProducer => "A check of that name is there, made by another app than the one required.",
        PrCheckState.ProducerUnknown => "A check of that name is there, and it is not known to be made by who is meant.",
        PrCheckState.Mixed => "Several results stand under it, and they are not the same, or more than one producer reports under the name.",
        PrCheckState.NameUnknown => "A check that shows under that name is there, and its name is not known to be, letter for letter, the one required.",
        _ => "GitHub says something of it that this LlamaTree doesn't know, or which of its results is the latest isn't known.",
    };

    /// <summary>One check, with what a requirement needs to know of it beside its state.</summary>
    /// <param name="Failure">Whether a result that stands under it is a failure.</param>
    /// <param name="Live">Whether anything of it is reported against the head.</param>
    /// <param name="Makers">Who reports under it on the head: "app:" and the app's number, "user:" and the number of who posted a status, or "name:" and a producer's name where the number was not read.</param>
    /// <param name="Own">Whether every delivery of it on the head is a job of a workflow run that was read for this head: one of the repository's own workflows.</param>
    /// <param name="Unordered">Whether several runs of its workflow ended differently and which is the later was not handed over.</param>
    /// <param name="NameDigest">The digest of its name as GitHub gave it, where every delivery of it has one and the same; null where that is not known.</param>
    /// <param name="Loose">Whether it is a check run of no workflow run: an app's own, which the app can queue more of.</param>
    private sealed record Sorted(PrCheckFact Fact, bool Failure, bool Live, IReadOnlyList<string> Makers, bool Own, bool Unordered, string? NameDigest, bool Loose)
    {
        /// <summary>Whether GitHub's numbers for two runs of its workflow and the times their goes began say two different orders: then neither is taken for the later.</summary>
        public bool Disputed { get; init; }
    }

    /// <param name="NameDigest">The digest of the name as it was given: by GitHub for its own requirement, by the person for the project's. Null where a reading kept from before has none.</param>
    private sealed record Wanted(string Name, string? AppId, bool Host, bool Project, string? NameDigest);

    private static PrChecksDecision Work(PrChecksAsk? ask)
    {
        if (ask?.Snapshot is not { } s) return Early(ask, PrChecksReason.NoSnapshot, HostedFact.Unknown, NextAction.Refresh, "The pull request has not been read: nothing is known of its checks.");
        if (s.Problem != null) return Early(ask, PrChecksReason.SnapshotInvalid, HostedFact.Unknown, NextAction.Refresh, "What was read of the pull request is not a whole snapshot. Nothing is gone by.");
        var o = ask.Observation;
        if (o != null && (o.Pull?.Pull?.Head?.Sha != s.Head || o.Pull.Pull.Base?.Sha != s.Base))
            return Early(ask, PrChecksReason.ObservationMismatch, HostedFact.Unknown, NextAction.Refresh, "What was read beside the snapshot is of another head or base than the snapshot. Nothing is gone by.");
        if (o != null && !OfOnePullRequest(ask.Link, s, o))
            return Early(ask, PrChecksReason.ObservationMismatch, HostedFact.Unknown, NextAction.Refresh, "What was read beside the snapshot is not shown to be of the pull request the snapshot is of: the link was not handed over, or it names another. Nothing is gone by.");
        var rules = ask.Rules ?? new();
        var head = s.Head;
        bool Whole(string source) => s.Sources.Any(x => x.Source == source && x.State == PrSourceState.Complete);

        // ---- each check as one thing
        var runs = (o?.CheckRuns ?? []).Where(r => r?.Id != null).GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var effective = (o?.Statuses ?? []).Where(x => x is { Id: not null, Effective: true }).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var goes = s.Attempts.Where(a => a.Commit == head).GroupBy(a => a.RunId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.MaxBy(a => a.Attempt)!, StringComparer.Ordinal);
        var named = s.Attempts.GroupBy(a => a.RunId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.MaxBy(a => a.Attempt)!, StringComparer.Ordinal);
        // A run every go of which was of this head. One that was gone at again after the head moved is not one run of this head.
        var ofHeadThroughout = s.Attempts.GroupBy(a => a.RunId, StringComparer.Ordinal).Where(g => g.All(a => a.Commit == head)).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        // GitHub's number for the workflow of each run, where one was read and only one.
        // The snapshot's goes and what was read beside them each say it where they know it; where they say two things of one run, nothing is known of it.
        var said = s.Attempts.Select(a => (a.RunId, a.WorkflowId, a.RunNumber)).Concat((o?.Runs ?? []).Where(r => r?.RunId != null).Select(r => (r.RunId, r.WorkflowId, r.RunNumber))).ToList();
        var workflowOf = said.Where(x => x.WorkflowId != null).GroupBy(x => x.RunId, StringComparer.Ordinal).Where(g => g.Select(x => x.WorkflowId).Distinct(StringComparer.Ordinal).Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().WorkflowId!, StringComparer.Ordinal);
        // Where each run comes among the runs of its workflow: GitHub's number for it. UNVERIFIED: that the number counts up with each new run of one workflow.
        var orderOf = said.Where(x => x.RunNumber != null).GroupBy(x => x.RunId, StringComparer.Ordinal).Where(g => g.Select(x => x.RunNumber).Distinct().Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().RunNumber!.Value, StringComparer.Ordinal);
        // The runs on this head of each workflow for each event.
        var families = goes.Values.Where(g => workflowOf.ContainsKey(g.RunId)).GroupBy(g => workflowOf[g.RunId] + "\n" + g.Event, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.RunId).Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        var queued = (o?.Suites ?? []).Where(x => x is { Id: not null } && x.Commit == head && x.Status != PrCheckStatus.Completed && x.LatestRuns is null or 0).ToList();

        (string Key, string? Workflow, string? Event, string? WorkflowId, string Tie) Identity(PrCheck c)
        {
            var (key, workflow, @event, workflowId, tie) = AsShown(c);
            // A name that is not, letter for letter, what it shows as is another check than the one that is: known by the name GitHub gave it too.
            return c.NameDigest == null || c.NameIsExact ? (key, workflow, @event, workflowId, tie) : (Canonical.Digest("prCheck.named", new JsonObject { ["check"] = key, ["name"] = c.NameDigest }), workflow, @event, workflowId, tie);
        }

        (string Key, string? Workflow, string? Event, string? WorkflowId, string Tie) AsShown(PrCheck c)
        {
            if (c.Source == PrCheckSource.CommitStatus) return (Canonical.Digest("prCheck", new JsonObject { ["source"] = c.Source, ["name"] = c.Name }), null, null, null, PrCheckTie.None);
            // Who made it: the app's number where it was read, which stays; else the name the snapshot has, said to be that.
            var maker = runs.GetValueOrDefault(c.Id)?.AppId is { } app ? "app:" + app : "name:" + c.Producer;
            if (c.RunId == null) return (Canonical.Digest("prCheck", new JsonObject { ["source"] = c.Source, ["producer"] = maker, ["name"] = c.Name }), null, null, null, PrCheckTie.None);
            var run = named.GetValueOrDefault(c.RunId);
            return run != null && workflowOf.GetValueOrDefault(c.RunId) is { } workflow
                ? (Canonical.Digest("prCheck", new JsonObject { ["source"] = c.Source, ["producer"] = maker, ["workflow"] = workflow, ["event"] = run.Event, ["name"] = c.Name }), run.Workflow, run.Event, workflow, PrCheckTie.Workflow)
                // Which workflow it is a job of isn't known: it is this run's job of that name, and no other form of the check is taken for it.
                : (Canonical.Digest("prCheck", new JsonObject { ["source"] = c.Source, ["producer"] = maker, ["tie"] = PrCheckTie.Unknown, ["run"] = c.RunId, ["name"] = c.Name }), run?.Workflow, run?.Event, null, PrCheckTie.Unknown);
        }

        static PrCheckDelivery Delivery(PrCheck c) => new(c.Source, c.Id, c.Commit, c.Status, c.Conclusion, c.RunId, c.Attempt);

        // What one check came to in one run, of which these are its deliveries on the head.
        List<(string State, PrCheck? Check, bool Carried)> InRun(IReadOnlyList<PrCheck> mine, string? runId)
        {
            var last = mine.Max(c => c.Attempt ?? 0);
            var go = runId != null ? goes.GetValueOrDefault(runId) : null;
            if (go != null && go.Attempt > last)
            {
                // A later go at the run than any this check was seen in.
                if (go.Status != PrCheckStatus.Completed) return [(PrCheckState.Rerunning, null, false)];
                // UNVERIFIED: that a later go which ended in success and does not list a job went only at the jobs that had failed, so that the job's earlier success is still what it came to.
                var before = mine.Where(c => (c.Attempt ?? 0) == last).ToList();
                return go.Conclusion == PrConclusion.Success && ofHeadThroughout.Contains(runId!) && before is [{ Status: PrCheckStatus.Completed, Conclusion: PrConclusion.Success }]
                    ? [(PrCheckState.Passed, before[0], true)]
                    : [(PrCheckState.OlderAttempt, null, false)];
            }
            return [.. mine.Where(c => (c.Attempt ?? 0) == last).Select(c =>
            {
                var state = StateOf(c.Status, c.Conclusion);
                return (state == PrCheckState.Pending && mine.Any(e => (e.Attempt ?? 0) < last) ? PrCheckState.Rerunning : state, (PrCheck?)c, false);
            })];
        }

        // When the last go at a run began is not in the reading. It is placed between the earliest and the latest beginning of the jobs listed for it:
        // a job that was carried from the go before keeps the time it first began, and what really ran in the go began later. Null where no job of it was read with a time.
        var beganAt = new Dictionary<string, (DateTimeOffset Earliest, DateTimeOffset Latest)?>(StringComparer.Ordinal);
        (DateTimeOffset Earliest, DateTimeOffset Latest)? Began(string runId)
        {
            if (beganAt.TryGetValue(runId, out var known)) return known;
            var times = goes.GetValueOrDefault(runId) is { } go
                ? s.Checks.Where(c => c.Commit == head && c.RunId == runId && c.Attempt == go.Attempt).Select(c => runs.GetValueOrDefault(c.Id)?.StartedAt).Where(t => t != null).Select(t => (DateTimeOffset)t!.Value).ToList()
                : [];
            return beganAt[runId] = times.Count > 0 ? (times.Min(), times.Max()) : null;
        }
        // The file of the workflow each run is of, where the reading says one and only one.
        var pathOf = (o?.Runs ?? []).Where(r => r is { RunId: not null, Path: not null }).GroupBy(r => r.RunId, StringComparer.Ordinal).Where(g => g.Select(r => r.Path).Distinct(StringComparer.Ordinal).Count() == 1)
            .ToDictionary(g => g.Key, g => g.First().Path!, StringComparer.Ordinal);

        var sorted = new List<Sorted>();
        foreach (var group in s.Checks.Select(c => (Check: c, Is: Identity(c))).GroupBy(x => x.Is.Key, StringComparer.Ordinal))
        {
            var deliveries = group.Select(x => x.Check).OrderBy(c => c.Attempt ?? 0).ThenBy(c => c.RunId ?? "", StringComparer.Ordinal).ThenBy(c => c.Id.Length).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
            var (first, identity) = (deliveries[0], group.First().Is);
            var atHead = deliveries.Where(c => c.Commit == head).ToList();
            var standing = new List<(string State, PrCheck? Check, bool Carried)>();
            var (unordered, disputed) = (false, false);
            if (first.Source == PrCheckSource.CommitStatus)
            {
                // GitHub keeps one latest status per context, and says which it is. Without its word, several that differ have no latest that is known.
                var latest = atHead.Where(c => effective.Contains(c.Id)).ToList();
                if (latest.Count == 1) standing.Add((StateOf(latest[0].Status, latest[0].Conclusion), latest[0], false));
                else if (atHead.Count > 0 && atHead.All(c => c.Status == atHead[0].Status && c.Conclusion == atHead[0].Conclusion)) standing.Add((StateOf(atHead[0].Status, atHead[0].Conclusion), atHead[^1], false));
                else if (atHead.Count > 0) standing.Add((PrCheckState.Unknown, null, false));
            }
            else
            {
                var byRun = atHead.GroupBy(c => c.RunId ?? "\n" + c.Id, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
                if (atHead.Any(c => c.RunId != null))
                {
                    // Jobs of workflow runs. Every run on this head that is, or may be, a run of this check's workflow for its event has a say:
                    // the runs known to be of it, and (finding nothing that says otherwise) the runs whose workflow is not known.
                    var mine = byRun.ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
                    var same = (identity.Tie == PrCheckTie.Workflow ? families.GetValueOrDefault(identity.WorkflowId + "\n" + identity.Event) ?? [] : []).Union(mine.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
                    var maybe = goes.Values.Where(g => !same.Contains(g.RunId, StringComparer.Ordinal) && (identity.Tie != PrCheckTie.Workflow || !workflowOf.ContainsKey(g.RunId)) && (identity.Event == null || g.Event == identity.Event))
                        .Select(g => g.RunId).Order(StringComparer.Ordinal).ToList();
                    // Whether the last go at one run is known to have begun before the last go at another. A run gone at once began when it was made,
                    // and GitHub's numbers say which of two runs of one workflow was made first; a go at a run again began some time later, and only
                    // when its jobs began says when. Never by the number alone: an older run gone at again is the newer word.
                    bool ByNumber(string a, string b) => goes.GetValueOrDefault(a) is { Attempt: <= 1 } && workflowOf.GetValueOrDefault(a) is { } of && of == workflowOf.GetValueOrDefault(b)
                        && orderOf.TryGetValue(a, out var first1) && orderOf.TryGetValue(b, out var second1) && first1 < second1;
                    // Where the reading says when both goes began, that is the order; where it does not say it of both, only what the jobs' own times leave no doubt of.
                    // Where the reading says when both goes began and that is the other order than the numbers say, the two contradict: neither run is taken for the earlier, and both stand.
                    bool Contradicts(string a, string b) => ByNumber(a, b) && goes.GetValueOrDefault(a)?.StartedAt is { } numbered && goes.GetValueOrDefault(b)?.StartedAt is { } other1 && numbered > other1;
                    bool Before(string a, string b) => !Contradicts(a, b) && !Contradicts(b, a) && (ByNumber(a, b) || !ByNumber(b, a) && (goes.GetValueOrDefault(a)?.StartedAt is { } began1 && goes.GetValueOrDefault(b)?.StartedAt is { } began2
                        ? began1 < began2
                        : Began(a) is { } first2 && Began(b) is { } second2 && first2.Latest < second2.Earliest));
                    disputed = same.Any(a => same.Any(b => a != b && Contradicts(a, b)));
                    var last = same.Where(r => !same.Any(b => b != r && Before(r, b))).ToList();
                    foreach (var runId in last)
                    {
                        // Another of them that is not over: what this one came to is being gone at again.
                        var overtaken = last.Any(r => r != runId && goes.GetValueOrDefault(r) is { } other && other.Status != PrCheckStatus.Completed);
                        if (mine.TryGetValue(runId, out var there)) standing.AddRange(InRun(there, runId).Select(x => overtaken && !Waiting(x.State) ? (PrCheckState.Rerunning, null, false) : x));
                        // A run that is not known to be the earlier and has nothing under this name: still going, it may yet; over, what the other came to is not the last word.
                        else standing.Add((goes[runId].Status != PrCheckStatus.Completed ? PrCheckState.Rerunning : PrCheckState.OlderAttempt, null, false));
                    }
                    unordered = last.Count > 1 && standing.Select(x => x.State).Distinct(StringComparer.Ordinal).Count() > 1;
                    if (standing.Any(x => x.State == PrCheckState.OlderAttempt) && standing.All(x => x.State is PrCheckState.Passed or PrCheckState.OlderAttempt)) standing = [(PrCheckState.OlderAttempt, null, false)];
                    // A run whose workflow is not known, not known to have begun before every run this is a job of: it may be a later run of this very workflow.
                    if (maybe.Any(m => !mine.Keys.All(r => Before(m, r))))
                    {
                        if (standing.All(x => x.State is PrCheckState.Passed or PrCheckState.OlderAttempt || Waiting(x.State))) standing = [(PrCheckState.Unknown, null, false)];
                        else standing.Add((PrCheckState.Unknown, null, false));
                    }
                }
                else
                {
                    var mySuites = atHead.Select(c => runs.GetValueOrDefault(c.Id)?.SuiteId).ToHashSet(StringComparer.Ordinal);
                    // Check runs of no workflow run, of one app under one name: where the reading says when each began, and no two at one moment, the one begun last is what the app says now.
                    // UNVERIFIED: that GitHub itself goes by the latest of an app's check runs of one name on a commit.
                    var loose = byRun.SelectMany(g => g).ToList();
                    var began = loose.Select(c => runs.GetValueOrDefault(c.Id)?.StartedAt).ToList();
                    if (loose.Count > 1 && began.All(b => b != null) && began.Distinct().Count() == loose.Count)
                    {
                        var latest = loose[began.IndexOf(began.Max())];
                        byRun = [.. byRun.Where(g => g.Any(c => ReferenceEquals(c, latest)))];
                    }
                    foreach (var run in byRun)
                    {
                        // Work its app has queued with no check in it yet: what this came to is being gone at again.
                        var overtaken = queued.Any(x => !mySuites.Contains(x.Id) && (x.AppId != null && runs.GetValueOrDefault(run.First().Id)?.AppId is { } app ? x.AppId == app : x.AppSlug != null && x.AppSlug == run.First().Producer));
                        standing.AddRange(InRun([.. run], null).Select(x => overtaken && !Waiting(x.State) ? (PrCheckState.Rerunning, null, false) : x));
                    }
                }
            }
            var together = standing.Count == 0 ? PrCheckState.OtherCommit : Together([.. standing.Select(x => x.State)]);
            var one = standing.Count == 1 ? standing[0].Check : null;
            var apps = atHead.Select(c => runs.GetValueOrDefault(c.Id)?.AppId).Distinct(StringComparer.Ordinal).ToList();
            var producers = atHead.Select(c => c.Producer).Distinct(StringComparer.Ordinal).ToList();
            IReadOnlyList<string> makers = [.. atHead.Select(c => c.Source == PrCheckSource.CommitStatus ? c.Producer : runs.GetValueOrDefault(c.Id)?.AppId is { } app ? "app:" + app : "name:" + c.Producer).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            var own = first.Source == PrCheckSource.CheckRun && atHead.Count > 0 && atHead.All(c => c.RunId != null && goes.ContainsKey(c.RunId));
            var failedBefore = (together == PrCheckState.Passed || Waiting(together)) && atHead.Any(c => !ReferenceEquals(c, one) && c.Conclusion is PrConclusion.Failure or PrConclusion.Error or PrConclusion.StartupFailure);
            var digests = deliveries.Select(c => c.NameDigest).Distinct(StringComparer.Ordinal).ToList();
            sorted.Add(new(new(identity.Key, first.Source, one?.Producer ?? (producers.Count == 1 ? producers[0] : first.Source == PrCheckSource.CommitStatus ? GitHubAuthor.Unknown : first.Producer),
                first.Source == PrCheckSource.CheckRun && apps.Count == 1 ? apps[0] : null, first.Name, identity.Workflow, identity.Event, together, WhyOf(together), one == null ? null : Delivery(one), [.. deliveries.Select(Delivery)],
                failedBefore, PrRequiredBy.Unknown, atHead.Count > 0 ? head : null, null,
                identity.Event == "merge_group" ? PrCheckLinkage.MergeGroup : identity.Event == "pull_request" ? PrCheckLinkage.TestMerge : PrCheckLinkage.ReportedOnly,
                identity.WorkflowId, identity.Tie, standing.Any(x => x.Carried), one?.RunId is { } ofRun && goes.GetValueOrDefault(ofRun) is { Status: PrCheckStatus.Completed } went ? went.Conclusion : null),
                standing.Any(x => x.State == PrCheckState.Failed), atHead.Count > 0, makers, own, unordered, digests is [not null] ? digests[0] : null,
                first.Source == PrCheckSource.CheckRun && atHead.Any(c => c.RunId == null)) { Disputed = disputed });
            sorted[^1] = sorted[^1] with { Fact = sorted[^1].Fact with { NameDigest = sorted[^1].NameDigest } };
        }
        sorted = [.. sorted.OrderBy(x => x.Fact.Name, StringComparer.Ordinal).ThenBy(x => x.Fact.Source, StringComparer.Ordinal).ThenBy(x => x.Fact.Producer, StringComparer.Ordinal)
            .ThenBy(x => x.Fact.Workflow ?? "", StringComparer.Ordinal).ThenBy(x => x.Fact.Event ?? "", StringComparer.Ordinal).ThenBy(x => x.Fact.Key, StringComparer.Ordinal)];

        // ---- the two lists of what is required, each for itself
        var policy = o?.HostPolicy;
        // Whether everything on the branch was read and is of a kind that is read is the reader's to say: the source is whole, or it says why not.
        var policySource = s.Sources.FirstOrDefault(x => x.Source == PrSource.Policy);
        var hostKnown = Whole(PrSource.Policy) && policy is { Protected: not null, RequiredChecks: not null, RuleTypes: not null }
            && policy.RequiredChecks.All(c => c != null && !string.IsNullOrWhiteSpace(c.Context));
        var ruleNotRead = policySource is { State: PrSourceState.Unsupported, Reason: "unknownRule" };
        var hostWants = hostKnown ? policy!.RequiredChecks!.Select(c => (c.Context, c.AppId, c.NameDigest)).Distinct().ToList() : [];
        // A list of the project's that is not whole is not in the reading at all, and the reader says so: it is kept, and not known.
        var projectInvalid = s.Sources.Any(x => x.Source == PrSource.ProjectList && x.State is not (PrSourceState.Complete or PrSourceState.NotRead)) || o?.ProjectExpectations is { Problem: not null };
        // The project's list is gone by only when it is the very one the snapshot was read against.
        var projectKept = s.ProjectList != null || projectInvalid;
        var projectKnown = projectKept && !projectInvalid && o?.ProjectExpectations is { Checks: not null } list && list.Checks.All(n => !string.IsNullOrWhiteSpace(n)) && list.Digest == s.ProjectList;
        var projectWants = projectKnown ? o!.ProjectExpectations!.Checks.Distinct(StringComparer.Ordinal).ToList() : [];
        // Whose check meets what the project expects: what the list says of that check, and that alone; where it says nothing of it, what the person accepts in general, by default the repository's own workflows' jobs. Never anyone.
        var general = (rules.AcceptedProducers ?? [PrChecksRules.OwnWorkflows]).Where(p => p != null).ToHashSet(StringComparer.Ordinal);
        bool Accepted(Sorted x, string name)
        {
            var accepted = projectKnown && o!.ProjectExpectations!.ProducerOf(name) is { } one ? [one] : general;
            return x.Own && accepted.Contains(PrChecksRules.OwnWorkflows) || x.Makers.Count > 0 && x.Makers.All(m => !m.StartsWith("name:", StringComparison.Ordinal) && m != PrChecksRules.OwnWorkflows && accepted.Contains(m));
        }

        // The project's names are the person's own letters; GitHub's requirement and the project's are one only when they are the same letters.
        bool Same((string Context, string? AppId, string? NameDigest) h, string p) => h.Context == p && h.AppId == null && h.NameDigest == PrCheck.DigestOfName(p);
        var wanted = hostWants.Select(h => new Wanted(h.Context, h.AppId, true, projectWants.Any(p => Same(h, p)), h.NameDigest))
            .Concat(projectWants.Where(p => !hostWants.Any(h => Same(h, p))).Select(p => new Wanted(p, null, false, true, PrCheck.DigestOfName(p))))
            .OrderBy(w => w.Name, StringComparer.Ordinal).ThenBy(w => w.AppId ?? "", StringComparer.Ordinal).ThenBy(w => w.NameDigest ?? "", StringComparer.Ordinal).ToList();
        var allSeen = Whole(PrSource.Checks) && Whole(PrSource.Statuses) && Whole(PrSource.Actions);
        // What the pull request changes is gone by only as paths in git's own form, every one of them: a list with an entry in another form ("./x", a backslash, a blank
        // before or after, nothing at all) may name a workflow's file in a way no comparing finds, so it is not worked out, and never "unchanged".
        static bool InGitsForm(string? path) => FactRules.Path(path) && path == path!.Trim() && !path.EndsWith('/');
        var changedPaths = ask.ChangedPaths is { } handed && handed.All(InGitsForm) ? handed : null;
        var required = new List<(PrRequirementFact Fact, bool Failure, bool Host, bool Project, bool AnyApp)>();
        bool DetailWhole(string? detail) => (o?.Details ?? []).Any(x => x != null && x.Source == detail && x.State == PrSourceState.Complete);
        static string DetailName(string detail) => detail == PrDetail.CheckSuites ? "the check suites" : detail == PrDetail.CombinedStatus ? "the latest statuses" : "something read beside the checks";
        var beside = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var w in wanted)
        {
            // What shows under the name, and of that what is the name itself: both digests known, and the same.
            var shown = sorted.Where(x => x.Fact.Name == w.Name).ToList();
            var candidates = w.NameDigest == null ? [] : shown.Where(x => x.NameDigest == w.NameDigest).ToList();
            var alike = shown.Except(candidates).ToList();
            var live = candidates.Where(x => x.Live).ToList();
            List<Sorted> held;
            string? fixedState = null;
            if (w.AppId != null) held = [.. candidates.Where(x => x.Fact.Source == PrCheckSource.CheckRun && x.Fact.AppId == w.AppId)];
            else if (!w.Project || live.Count == 0) held = candidates;   // GitHub's own requirement by name takes any app's check, as GitHub does
            else if (live.SelectMany(x => x.Makers).Distinct(StringComparer.Ordinal).Count() > 1) (held, fixedState) = (candidates, PrCheckState.Mixed);   // several producers under a name the project expects of one
            else if (live.All(x => Accepted(x, w.Name))) held = candidates;
            else (held, fixedState) = ([], PrCheckState.ProducerUnknown);
            var other = candidates.Except(held).ToList();
            // A check on the head that shows under the name and whose own name is not known may be the required one: the requirement is not known to be met, whatever else passed.
            // (One whose name is known to be another, and one of an app that is known not to be the one required, is not it, and is left aside.)
            var unnamed = w.NameDigest == null ? [] : alike.Where(x => x.Live && x.NameDigest == null && (w.AppId == null || x.Fact.Source == PrCheckSource.CheckRun && (x.Fact.AppId == null || x.Fact.AppId == w.AppId))).ToList();
            if (unnamed.Count > 0) fixedState = PrCheckState.NameUnknown;
            var state = fixedState ?? (held.Count > 0 ? Together([.. held.Select(x => x.Fact.State)])
                : other.Count == 0 && alike.Count > 0 ? PrCheckState.NameUnknown
                : other.Any(x => x.Fact.Source == PrCheckSource.CommitStatus || x.Fact.AppId == null) ? PrCheckState.ProducerUnknown
                : other.Count > 0 ? PrCheckState.WrongProducer
                : allSeen ? PrCheckState.Missing : PrCheckState.NotSeen);
            var by = w is { Host: true, Project: true } ? PrRequiredBy.Both : w.Host ? PrRequiredBy.Host : PrRequiredBy.Project;
            var let = w.Host && state is PrCheckState.Skipped or PrCheckState.Neutral;
            // What the project expects of the repository's own workflows is met only by a job of a workflow the base has unchanged: the file of every run it is a job of is known,
            // what the pull request changes was handed over, and that file is not among it. A producer the list names (an app, whoever posts a status) is held by that instead.
            if (w.Project && state == PrCheckState.Passed && held.Any(x => x.Live && x.Own && !x.Fact.Deliveries.Where(c => c.Commit == head && c.RunId != null).Select(c => c.RunId!).Distinct(StringComparer.Ordinal)
                    .All(run => changedPaths != null && pathOf.TryGetValue(run, out var file) && !changedPaths.Contains(file, StringComparer.OrdinalIgnoreCase))))
                state = PrCheckState.NameOnly;
            var holds = state == PrCheckState.Passed || by == PrRequiredBy.Host && (state == PrCheckState.Skipped && rules.SkippedSatisfiesHost || state == PrCheckState.Neutral && rules.NeutralSatisfiesHost);
            // What a pass rests on beside the check itself: for an app's own check run, that the app has queued no more (the check suites); for a status, which one is the latest (the combined status).
            var rests = !holds ? [] : held.Where(x => x.Live).Select(x => x.Fact.Source == PrCheckSource.CommitStatus ? PrDetail.CombinedStatus : x.Loose ? PrDetail.CheckSuites : null).Where(d => d != null && !DetailWhole(d)).Select(d => d!)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            holds &= rests.Count == 0;
            beside.UnionWith(rests);
            required.Add((new(w.Name, w.AppId, by, state, holds, let, [.. held.Select(x => x.Fact.Key)], [.. other.Concat(alike).Select(x => x.Fact.Key)],
                    rests.Count > 0 ? $"It passed, and what that rests on was not read whole ({string.Join(", ", rests.Select(DetailName))})." : WhyOf(state)), held.Any(x => x.Failure) || unnamed.Any(x => x.Failure), w.Host, w.Project,
                w is { Host: true, Project: false, AppId: null } && held.Any(x => x.Live && !x.Own)));
        }

        // Who holds the pull request to each check. With a list that isn't known, a check neither names is not known to be free.
        var bothKnown = hostKnown && (projectKnown || !projectKept);
        var checks = sorted.Select(x =>
        {
            var host = required.Any(r => r.Host && r.Fact.Checks.Contains(x.Fact.Key));
            var project = required.Any(r => r.Project && r.Fact.Checks.Contains(x.Fact.Key));
            return x.Fact with { RequiredBy = host && project ? PrRequiredBy.Both : host ? PrRequiredBy.Host : project ? PrRequiredBy.Project : bothKnown ? PrRequiredBy.None : PrRequiredBy.Unknown };
        }).ToList();

        string Side(Func<(PrRequirementFact Fact, bool Failure, bool Host, bool Project, bool AnyApp), bool> of)
        {
            var mine = required.Where(of).ToList();
            return mine.Count == 0 ? PrSideState.NothingRequired
                : mine.Any(r => !r.Fact.Holds && (Ended(r.Fact.State) || r.Failure)) ? PrSideState.Failed
                : mine.Any(r => !r.Fact.Holds && !Waiting(r.Fact.State)) ? PrSideState.NotPassed
                : mine.Any(r => !r.Fact.Holds) ? PrSideState.Pending
                : PrSideState.Passed;
        }
        var hostSide = !hostKnown ? PrSideState.Unknown : Side(r => r.Host);
        var projectSide = !projectKept ? PrSideState.NotKept : !projectKnown ? PrSideState.Unknown : Side(r => r.Project);
        IReadOnlyList<string> disagreements = hostKnown && projectKnown
            ? [.. hostWants.Select(h => h.Context).Where(n => !projectWants.Contains(n, StringComparer.Ordinal)).Concat(projectWants.Where(p => hostWants.All(h => h.Context != p))).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]
            : [];

        // ---- why it is not more, in the order that is gone by
        var reasons = new List<(string Code, Sentence Why)>();
        void Because(string code, string why, IEnumerable<string?>? names = null, string after = "") => reasons.Add((code, new(why, names?.ToList(), after)));
        if (s.Lifecycle == PrLifecycle.Merged) Because(PrChecksReason.Merged, "The pull request was merged: its checks are no longer watched.");
        else if (s.Lifecycle != PrLifecycle.Open) Because(PrChecksReason.Closed, "The pull request was closed: its checks are no longer watched.");
        if (ask.Freshness != PrFreshness.Current) Because(PrChecksReason.NotCurrent, "What is shown is the last reading, and it is not known to be how the pull request is now.");
        if (ask.Head != null && ask.Head != head) Because(PrChecksReason.HeadMoved, $"The reading is of the head {GitIds.Short(head)}, and what is asked about is another commit.");
        if (ask.Base != null && ask.Base != s.Base) Because(PrChecksReason.BaseMoved, $"The reading is of the base {GitIds.Short(s.Base)}, and what is asked about is another commit.");
        if (rules.MaxAge is { } maxAge)
        {
            var read = new DateTimeOffset(s.FetchedAt.Kind == DateTimeKind.Local ? s.FetchedAt.ToUniversalTime() : DateTime.SpecifyKind(s.FetchedAt, DateTimeKind.Utc));
            if (ask.Now is not { } now) Because(PrChecksReason.TooOld, "How old the reading is isn't known: no time was given to hold it against.");
            else if (now < read) Because(PrChecksReason.TooOld, "The reading is from after the time it is held against: the clock moved, and how old it is isn't known.");
            else if (now - read > maxAge) Because(PrChecksReason.TooOld, "The reading is older than is gone by.");
        }
        var current = reasons.Count == 0;

        var open = required.Where(r => !r.Fact.Holds).ToList();
        void Of(string[] states)
        {
            foreach (var state in states)
            {
                var these = state == PrCheckState.Failed ? open.Where(r => r.Fact.State == state || r.Failure).ToList() : [.. open.Where(r => r.Fact.State == state)];
                if (these.Count == 0) continue;
                var many = these.Count > 1;
                Because(PrChecksReason.Required(state), state switch
                {
                    // Each ends where the names begin: they are put in once it is known how many fit.
                    PrCheckState.Failed => $"{(many ? "Required checks" : "A required check")} failed on this head: ",
                    PrCheckState.TimedOut => $"{(many ? "Required checks" : "A required check")} timed out: ",
                    PrCheckState.Cancelled => $"{(many ? "Required checks were" : "A required check was")} cancelled: ",
                    PrCheckState.ActionRequired => $"{(many ? "Required checks wait" : "A required check waits")} on someone to do something on GitHub: ",
                    PrCheckState.Mixed => $"Several results stand under a required name and are not the same, or more than one producer reports under it: ",
                    PrCheckState.WrongProducer => $"What is required of one app is there only from another: ",
                    PrCheckState.ProducerUnknown => $"What is required is there under its name, and is not known to be made by who is meant: ",
                    PrCheckState.NameUnknown => $"A check shows under a required name, and its name is not known to be, letter for letter, the one required: ",
                    PrCheckState.NameOnly => $"What the project expects passed in a job of that name, and the workflow it is a job of is not shown to be one the base has unchanged (the pull request can have brought it): ",
                    PrCheckState.OtherCommit => $"What is required is reported only against another commit than this head: ",
                    PrCheckState.OlderAttempt => $"What is required has a result only from an earlier go at its run, or an earlier run: ",
                    PrCheckState.StaleOnHost => $"GitHub gave up as out of date: ",
                    PrCheckState.Unknown => $"What GitHub says of a required check isn't known here: ",
                    PrCheckState.Skipped => $"{(many ? "Required checks were" : "A required check was")} skipped, which is not a pass: ",
                    PrCheckState.Neutral => $"{(many ? "Required checks" : "A required check")} ended neutral, which is not a pass: ",
                    PrCheckState.Missing => $"{(many ? "Required checks are" : "A required check is")} not there on this head: ",
                    PrCheckState.NotSeen => $"{(many ? "Required checks were" : "A required check was")} not among what was read, and not everything was read: ",
                    PrCheckState.Rerunning => $"{(many ? "Required checks are" : "A required check is")} being gone at again: ",
                    _ => $"{(many ? "Required checks are" : "A required check is")} still to end: ",
                }, these.Select(r => r.Fact.Name), ".");
            }
        }
        Of(Order);
        // Only what the checks rest on. What was said on the pull request is not among it: whoever can comment can make there be more of that than is read.
        var rested = Rested.Where(x => PrSource.Observed.Contains(x) && !Whole(x)).ToList();
        var unclearing = rested.Where(x => s.Sources.FirstOrDefault(y => y.Source == x) is { } y && !ClearsByReadingAgain(y, o)).ToList();
        if (unclearing.Count > 0)
            Because(PrChecksReason.SourceLimit, $"Not everything the checks rest on was read ({string.Join(", ", rested)}), and reading again will not change that for {string.Join(", ", unclearing)}: there is more of it than one reading reads, or GitHub does not answer it to this account. What is missing could be a failure. A person has to look on GitHub.");
        else if (rested.Count > 0)
            Because(PrChecksReason.SourceIncomplete, $"Not everything the checks rest on was read ({string.Join(", ", rested)}): what is missing could be a failure.");
        // What a pass rests on beside the check: read again only where reading again can read it whole. Where it cannot (there is more than one reading reads, GitHub does not
        // answer it to this account), a person has to look. A detail the reading does not speak of at all is one a later reading may have.
        var stuck = beside.Where(d => (o?.Details ?? []).FirstOrDefault(x => x != null && x.Source == d) is { } detail && !ClearsByReadingAgain(detail, o)).ToList();
        if (stuck.Count > 0)
            Because(PrChecksReason.SourceLimit, $"A required check passed, and what that rests on was not read whole ({string.Join(", ", beside.Select(DetailName))}), and reading again will not change that for {string.Join(", ", stuck.Select(DetailName))}: whether more work is queued for it, or which of its results is the latest, isn't known. A person has to look on GitHub.");
        else if (beside.Count > 0)
            Because(PrChecksReason.SourceIncomplete, $"A required check passed, and what that rests on was not read whole ({string.Join(", ", beside.Select(DetailName))}): whether more work is queued for it, or which of its results is the latest, isn't known.");
        var policyClears = s.Sources.FirstOrDefault(x => x != null && x.Source == PrSource.Policy) is { } policyRead && ClearsByReadingAgain(policyRead, o);
        if (ruleNotRead) Because(PrChecksReason.RuleNotUnderstood, "A rule applies to the branch of a kind that is not read, so what it requires isn't known.");
        else if (!hostKnown) Because(PrChecksReason.HostPolicyUnknown, "What GitHub itself requires of the branch was not read, so whether everything it requires passed isn't known. "
            + (policyClears ? "Reading again may read it." : "Reading it again as it is read now will not change that: a person has to look on GitHub."));
        if (projectInvalid) Because(PrChecksReason.ProjectListInvalid, "The project's own list of expected checks is not whole, and is not gone by: what it would require isn't known.");
        else if (projectKept && !projectKnown) Because(PrChecksReason.ProjectListMismatch, "The project's own list of expected checks is not at hand as it was when the pull request was read.");
        // Still to end is said last: where something above stands, waiting does not cure it, and the decision is not one of waiting.
        Of(Later);
        if (bothKnown && required.Count == 0) Because(PrChecksReason.NothingRequired, "Nothing is required of the pull request, by GitHub or by the project: nothing is said to have passed.");
        // Everything required is met. Where any of it is met by a skip (or, where that is turned on, by ending neutral), that is never worded as passed: it counts as GitHub counts it, and is said as what it is.
        var (skippedMet, neutralMet) = (required.Count(r => r.Fact.Holds && r.Fact.State == PrCheckState.Skipped), required.Count(r => r.Fact.Holds && r.Fact.State == PrCheckState.Neutral));
        static string N(int n) => n.ToString(CultureInfo.InvariantCulture);
        if (reasons.Count == 0 && skippedMet + neutralMet > 0)
            Because(PrChecksReason.RequiredMetBySkip, $"What is required on this head is met, and not all of it by a pass: {N(required.Count - skippedMet - neutralMet)} passed"
                + (skippedMet > 0 ? $", {N(skippedMet)} skipped and counted as met by GitHub's rule" : "") + (neutralMet > 0 ? $", {N(neutralMet)} ended neutral and counted as met because that is turned on here" : "")
                + ". A check that was skipped ran nothing: whether what it would have checked holds is not known from it.");
        if (reasons.Count == 0) Because(PrChecksReason.AllRequiredPassed, $"Every required check passed on this head ({N(required.Count)}).");

        var reason = reasons[0].Code;
        var failing = Order.Take(4).Select(PrChecksReason.Required).ToList();
        var state1 = reason is PrChecksReason.NotCurrent or PrChecksReason.HeadMoved or PrChecksReason.BaseMoved or PrChecksReason.TooOld ? HostedFact.Stale
            : failing.Contains(reason) ? HostedFact.Failing
            : reason == PrChecksReason.Required(PrCheckState.Rerunning) || reason == PrChecksReason.Required(PrCheckState.Pending) ? HostedFact.Pending
            : reason is PrChecksReason.AllRequiredPassed or PrChecksReason.RequiredMetBySkip ? HostedFact.Passing
            : HostedFact.Unknown;
        var next = reason is PrChecksReason.Closed or PrChecksReason.Merged or PrChecksReason.AllRequiredPassed or PrChecksReason.RequiredMetBySkip ? NextAction.None
            // Where something the checks rest on cannot be read whole by reading again, reading again is never what is next: a person has to look.
            : state1 != HostedFact.Stale && reasons.Any(r => r.Code == PrChecksReason.SourceLimit) ? NextAction.Review
            : state1 == HostedFact.Stale || reason == PrChecksReason.SourceIncomplete || reason == PrChecksReason.Required(PrCheckState.Missing) || reason == PrChecksReason.Required(PrCheckState.NotSeen) ? NextAction.Refresh
            // What GitHub requires not being read: read again where that can read it (a rate limit, no answer); where it cannot, a person has to look.
            : reason == PrChecksReason.HostPolicyUnknown && policyClears ? NextAction.Refresh
            : state1 == HostedFact.Pending ? NextAction.Wait
            : NextAction.Review;

        // ---- what a person should be told beside
        var notes = new List<string>();
        void Note(string text, IEnumerable<string?>? names = null, string after = "")
        {
            if (notes.Count < MaxNotes) notes.Add(new Sentence(text, names?.ToList(), after).In(MaxNote));
        }
        foreach (var (_, why) in reasons.Skip(1))
            if (notes.Count < MaxNotes) notes.Add(why.In(MaxNote));
        if (s.Draft) Note("The pull request is a draft: it is not ready to merge, whatever its checks come to.");
        if (ask.ChangedPaths != null && changedPaths == null) Note("What the pull request changes was handed over with an entry that is not a path in git's form, and is not gone by: no job is shown to be of a workflow the base has unchanged.");
        var disputed1 = sorted.Where(x => x.Disputed).ToList();
        if (disputed1.Count > 0) Note("GitHub's number for two runs of one workflow says one order and the times their goes began say the other, so neither run is taken for the later and both stand: ", disputed1.Select(x => x.Fact.Name), ".");
        var free = checks.Where(c => c.RequiredBy == PrRequiredBy.None && c.State != PrCheckState.Passed).ToList();
        if (free.Count > 0) Note("Not required, and not passed: ", free.Select(c => c.Name), ".");
        var unsure = checks.Where(c => c.RequiredBy == PrRequiredBy.Unknown && c.State != PrCheckState.Passed).ToList();
        if (unsure.Count > 0) Note("Not passed, and whether anything requires it isn't known: ", unsure.Select(c => c.Name), ".");
        var letThrough = required.Where(r => r.Fact.LetThroughByHost).ToList();
        if (letThrough.Count > 0) Note("GitHub's documented rule counts a skipped or neutral required check as met. Here a skipped one meets what GitHub alone requires unless that is turned off (GitHub was not asked whether it does so in every case), a neutral one only where that is turned on, and neither ever meets what the project expects: ", letThrough.Select(r => r.Fact.Name), ".");
        var again = checks.Where(c => c.FailedBefore).ToList();
        if (again.Count > 0) Note("Failed on this very commit in another go: ", again.Select(c => c.Name), ". A later pass doesn't show why.");
        var carried = checks.Where(c => c.CarriedOver).ToList();
        if (carried.Count > 0) Note("Taken from an earlier go at its run, because the later go ended in success and does not list it again (it is taken to have gone only at the jobs that had failed; GitHub was not asked whether that is so): ", carried.Select(c => c.Name), ".");
        var either = sorted.Where(x => x.Unordered).ToList();
        if (either.Count > 0) Note("Runs of one workflow ended differently on this head, and which is the later isn't known here: ", either.Select(x => x.Fact.Name), ".");
        var anyApp = required.Where(r => r.AnyApp).ToList();
        if (anyApp.Count > 0) Note("GitHub requires these by name alone and takes a check of that name from any app; what is there is not a job of the repository's own workflows: ", anyApp.Select(r => r.Fact.Name), ".");
        var aside = required.Where(r => r.Fact.Other.Count > 0).ToList();
        if (aside.Count > 0) Note("A check is there under the required name from a producer that is not the one meant, or under a name that only shows like it, and is not gone by: ", aside.Select(r => r.Fact.Name), ".");
        if (disagreements.Count > 0) Note("GitHub's requirements and the project's list don't name the same checks (", disagreements, "). Everything either names is required.");
        if (hostKnown && policy!.Strict == true) Note("GitHub requires the branch to be up to date with its base before a merge. Whether it is isn't said here.");
        var unstarted = goes.Values.Where(g => g.Conclusion == PrConclusion.StartupFailure).ToList();
        if (unstarted.Count > 0) Note("GitHub could not start a workflow run on this head (", unstarted.Select(g => g.Workflow), "): none of its jobs ran, so a check it would have made is not there. That is of how the checks are set up, not of the change's code.");
        // What GitHub requires for a merge beside the checks: said, so that "the checks passed" is never read as "it would merge".
        var also = new List<string>();
        if (hostKnown)
        {
            if (policy!.RequiredApprovals is > 0) also.Add("approving reviews");
            if (policy.CodeOwnerReview == true) also.Add("a review by a code owner");
            if (policy.LastPushApproval == true) also.Add("an approval of the last push by someone else");
            if (policy.ThreadResolution == true) also.Add("every conversation resolved");
            if (policy.Strict == true) also.Add("the branch up to date with its base");
            var blocking = (policy.MayBlockMerge ?? []).Where(m => m != null).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (also.Count + blocking.Count > 0)
                Note("This is of the checks alone. GitHub also requires for a merge: " + string.Join(", ", also) + (also.Count > 0 && blocking.Count > 0 ? ", " : ""), blocking,
                    ". Whether those are met is not said here, and a pass of the checks is not the pull request being ready to merge.");
            also.AddRange(blocking.Take(MaxNames).Select(Shown));
        }
        var reviewsRead = Said.All(x => !PrSource.Observed.Contains(x) || Whole(x));
        if (!reviewsRead) Note("Reviews, comments or review threads were not read whole. The checks do not rest on them, and what they came to is said all the same; whether the reviews and resolved conversations GitHub requires for a merge are there is not known.");
        if (!hostKnown) Note("This is of the checks alone: what else GitHub requires for a merge was not read, and a pass of the checks is not the pull request being ready to merge.");
        if (queued.Count > 0) Note("GitHub has work queued for this head that hasn't shown as a check yet.");
        if (checks.Any(c => c.Linkage == PrCheckLinkage.TestMerge)) Note("Checks of workflows started by \"pull_request\" are reported against the head; GitHub runs them on its own test merge of the head into the base unless the workflow says otherwise. Which commit each was run on is not known here.");

        return new(state1, reason, [.. reasons.Select(r => r.Code)], reasons[0].Why.In(MaxWhy), next, current, s.Link, head, s.Base, s.Fingerprint, BindingOf(ask), hostSide, projectSide,
            [.. required.Select(r => r.Fact)], checks, disagreements, notes)
        {
            Draft = s.Draft, DisagreementsShown = [.. disagreements.Select(Shown)], ReviewsRead = reviewsRead, PullNumber = o?.Pull?.Pull?.Number, PullNodeId = o?.Pull?.Pull?.NodeId, AlsoRequiredKnown = hostKnown, AlsoRequired = also,
            Unstarted = [.. unstarted.OrderBy(g => g.RunId, StringComparer.Ordinal).Select(g => new PrUnstartedRun(g.RunId, g.Attempt, g.Workflow, g.Event))],
        };
    }

}
