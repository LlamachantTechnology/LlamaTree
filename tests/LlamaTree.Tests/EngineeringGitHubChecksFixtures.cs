using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// One reading of pull request #7 built by hand, a check at a time: the snapshot and what was read beside it, as
/// <see cref="GitHubReads"/> would hand them over, with nothing asked of anyone. Complete, current, with a branch that
/// nothing protects and no list of the project's, until a test says otherwise.
/// </summary>
internal sealed class ChecksCase
{
    public const string Actions = "github-actions", ActionsApp = "15368", OtherCi = "other-ci", OtherApp = "77";
    public static readonly DateTime At = new(2030, 1, 15, 8, 0, 0, DateTimeKind.Utc);

    public string Head { get; set; } = HeadA;
    public string Base { get; set; } = BaseSha;
    public string Lifecycle { get; set; } = PrLifecycle.Open;
    public bool Draft { get; set; }
    /// <summary>Why a detail was not read whole, where it is not that there was more than is read.</summary>
    public Dictionary<string, string> DetailReason { get; } = [];
    public List<PrCheck> Checks { get; } = [];
    public List<PrRunAttempt> Attempts { get; } = [];
    public List<GitHubCheckRun> Runs { get; } = [];
    public List<GitHubCommitStatus> Statuses { get; } = [];
    public List<GitHubAnnotation> Annotations { get; } = [];
    public List<GitHubCheckSuite> Suites { get; } = [];
    public Dictionary<string, PrSourceStatus> Short { get; } = [];
    /// <summary>What GitHub requires, as read; null with <see cref="PolicyRead"/> false.</summary>
    public GitHubHostPolicy? Policy { get; set; } = new(false, [], null, null, []);
    public bool PolicyRead { get; set; } = true;
    public PrProjectList? Project { get; set; }
    /// <summary>Whether the annotations of the failed checks were read whole.</summary>
    public bool AnnotationsRead { get; set; } = true;
    /// <summary>The list handed over beside the snapshot, when it is not the one the snapshot names.</summary>
    public PrProjectList? ProjectHanded { get; set; }

    /// <summary>The workflow runs as the other half of the reading has them: with GitHub's number for the workflow, which the snapshot does not keep.</summary>
    public List<GitHubWorkflowRun> WorkflowRuns { get; } = [];
    /// <summary>Whose checks the person accepts for what the project expects by name; null for the default.</summary>
    public IReadOnlyList<string>? Accepted { get; set; }
    /// <summary>What the reader says of what GitHub requires, when it is not simply read or refused.</summary>
    public PrSourceStatus? PolicyStatus { get; set; }
    /// <summary>What the reader says of the project's list, when it is not simply kept or not.</summary>
    public PrSourceStatus? ProjectStatus { get; set; }
    public PrLink? Link { get; set; } = PrScene.Link;
    /// <summary>What was read beside the checks and not read whole (<see cref="PrDetail"/>): how, or null for a detail the reading does not speak of at all.</summary>
    public Dictionary<string, string?> DetailShort { get; } = [];

    public ChecksCase CutDetail(string detail, string? state = PrSourceState.Truncated)
    {
        DetailShort[detail] = state;
        return this;
    }
    public int Number { get; set; } = 7;
    public string NodeId { get; set; } = "PR_kwDO7";
    /// <summary>The link the reading says it is of; null for a reading kept from before it said.</summary>
    public string? ObservedLink { get; set; } = PrScene.Link.Fingerprint;
    /// <summary>Whether the reading has the digests of names as GitHub gave them. Without, it is one kept from before they were read.</summary>
    public bool Digests { get; set; } = true;
    /// <summary>Who each check the project expects has to come from, where the person said.</summary>
    public List<PrExpectedProducer> Producers { get; } = [];

    private string? Digest(string name, string? given = null) => Digests ? PrCheck.DigestOfName(given ?? name) : null;

    /// <summary>What the pull request changes against its base, as whoever asks worked it out: nothing, until a test says otherwise; null for not worked out.</summary>
    public List<string>? Changed { get; set; } = [];

    /// <param name="path">The workflow's file, as GitHub says it of the run; "" for a run GitHub names no file of. Left out, a file named for the workflow.</param>
    public ChecksCase Run(string runId, int attempt, string status, string? conclusion, string workflow = "CI", string @event = "pull_request", string? commit = null, string? workflowId = null, bool tied = true, string? path = null, int? began = null)
    {
        // The minute this go began, as GitHub says of the go itself; left out, a go kept before that was read.
        DateTime? at = began is { } minute ? At.AddMinutes(minute) : null;
        Attempts.Add(new(runId, attempt, workflow, @event, commit ?? Head, status, conclusion) { WorkflowId = tied ? workflowId ?? "wf-" + workflow : null, StartedAt = at });
        if (tied) WorkflowRuns.Add(new(runId, attempt, workflowId ?? "wf-" + workflow, workflow, @event, commit ?? Head, status, conclusion) { Path = path == "" ? null : path ?? WorkflowFile(workflowId ?? "wf-" + workflow), StartedAt = at });
        return this;
    }

    public static string WorkflowFile(string workflowId) => ".github/workflows/" + workflowId + ".yml";

    /// <summary>A job of a workflow run: a check run of GitHub Actions.</summary>
    /// <param name="started">The minute it began, where the reading says.</param>
    public ChecksCase Job(string id, string name, string runId, int attempt, string status, string? conclusion, string? commit = null, int? started = null, string? given = null) =>
        Check(id, name, status, conclusion, Actions, ActionsApp, runId, attempt, commit, given: given, started: started);

    /// <summary>A check run, of whichever app.</summary>
    public ChecksCase Check(string id, string name, string status, string? conclusion, string producer = OtherCi, string? appId = OtherApp, string? runId = null, int? attempt = null, string? commit = null,
        string? given = null, int? started = null, string suite = "600")
    {
        Checks.Add(new(PrCheckSource.CheckRun, id, producer, name, commit ?? Head, status, conclusion, runId, attempt) { NameDigest = Digest(name, given) });
        Runs.Add(new(id, name, commit ?? Head, status, conclusion, appId, producer, suite, 0) { NameDigest = Digest(name, given), StartedAt = started is { } minute ? At.AddMinutes(minute) : null });
        return this;
    }

    public ChecksCase Status(string id, string context, string status, string? conclusion, bool? effective = true, string creator = "3001")
    {
        Checks.Add(new(PrCheckSource.CommitStatus, id, "user:" + creator, context, Head, status, conclusion, null, null) { NameDigest = Digest(context) });
        Statuses.Add(new(id, context, status, conclusion, new GitHubAuthor(creator, "user" + creator, "User"), At, effective) { NameDigest = Digest(context) });
        return this;
    }

    public ChecksCase Annotate(string checkRun, string path, string title, string message, string level = "failure", int line = 40)
    {
        Annotations.Add(new(checkRun, path, line, line, level, title, GitHubBody.Of(message, 4000)));
        // GitHub says of a check run how many annotations it has.
        if (Runs.FindIndex(r => r.Id == checkRun) is >= 0 and var at) Runs[at] = Runs[at] with { Annotations = Runs[at].Annotations + 1 };
        return this;
    }

    /// <summary>Whether the reading says of each source not read whole whether reading again can clear it (<see cref="PrObservation.Cuts"/>). Without, it is one kept from before that was said.</summary>
    public bool CutsSaid { get; set; } = true;
    /// <summary>What the reader says of a source, where it is not what its reason alone comes to.</summary>
    public Dictionary<string, string> Clears { get; } = [];

    public ChecksCase Cut(string source, string state = PrSourceState.Truncated, string? reason = null)
    {
        Short[source] = new(source, state, reason ?? state switch { PrSourceState.Truncated => "pageLimit", PrSourceState.Offline => "noAnswer", PrSourceState.RateLimited => "rateLimit", _ => state }, "It was not read to the end.");
        return this;
    }

    public ChecksCase HostRequires(string context, string? appId = null, string from = "protection", string? given = null)
    {
        Policy = Policy! with { Protected = true, RequiredChecks = [.. Policy.RequiredChecks, new(context, appId, from) { NameDigest = Digest(context, given) }] };
        return this;
    }

    public ChecksCase ProjectExpects(params string[] names)
    {
        Project = new([.. Project?.Checks ?? [], .. names]) { Producers = [.. Producers] };
        return this;
    }

    /// <summary>The project expects <paramref name="name"/>, and says who it has to come from.</summary>
    public ChecksCase ProjectExpectsFrom(string name, string producer)
    {
        Producers.Add(new(name, producer));
        return ProjectExpects(name);
    }

    /// <summary>GitHub's number for the run among the runs of its workflow, as the reading has it. Said twice with two numbers, the reading's two halves say two things.</summary>
    public ChecksCase Ordered(string runId, int number)
    {
        var again = Attempts.Any(a => a.RunId == runId && a.RunNumber != null);
        if (!again) for (var i = 0; i < Attempts.Count; i++) if (Attempts[i].RunId == runId) Attempts[i] = Attempts[i] with { RunNumber = number };
        for (var i = 0; i < WorkflowRuns.Count; i++) if (WorkflowRuns[i].RunId == runId) WorkflowRuns[i] = WorkflowRuns[i] with { RunNumber = number };
        return this;
    }

    public ChecksCase Accept(params string[] producers)
    {
        Accepted = [.. Accepted ?? [], .. producers];
        return this;
    }

    public ChecksCase Suite(string id, string status, string? conclusion, string app = OtherCi, int? runs = 0, string? appId = null)
    {
        Suites.Add(new(id, Head, status, conclusion, app, runs) { AppId = appId });
        return this;
    }

    public ChecksCase Rule(string type)
    {
        Policy = Policy! with { RuleTypes = [.. Policy.RuleTypes, type] };
        return this;
    }

    public PrSnapshot Snapshot(long sequence = 1) => PrSnapshot.Of(PrScene.Link.Fingerprint, Head, Base, null, Lifecycle, Draft,
        [
            .. PrSource.Observed.Select(s => Short.GetValueOrDefault(s) ?? PrScene.Whole(s)),
            PolicyStatus ?? (PolicyRead ? PrScene.Whole(PrSource.Policy) : new PrSourceStatus(PrSource.Policy, PrSourceState.Denied, "http403", "What GitHub requires of the branch is not known.")),
            ProjectStatus ?? (Project != null ? PrScene.Whole(PrSource.ProjectList) : new PrSourceStatus(PrSource.ProjectList, PrSourceState.NotRead, "noList", null)),
        ],
        [], [.. Checks], [.. Attempts], [], sequence, At, ProjectStatus != null ? null : Project?.Digest);

    public PrObservation Observation()
    {
        var side = new GitHubRepoRef(Up.Id, Up.Node, Up.Owner, Up.Name);
        var pull = new GitHubPull(Number, NodeId, Lifecycle == PrLifecycle.Open ? "open" : "closed", Lifecycle == PrLifecycle.Merged, Draft, "A fix", "https://github.com/up/repo/pull/7",
            new GitHubPullSide("fix", Head, "alice", new GitHubRepoRef(Alice.Id, Alice.Node, Alice.Owner, Alice.Name)), new GitHubPullSide("main", Base, "up", side));
        return new(new GitHubPullState(pull, null, true), [.. Runs], [.. Suites], [.. Annotations], [.. Statuses], [.. WorkflowRuns], [], [], [], [], [], PolicyRead ? Policy : null, ProjectHanded ?? Project,
            [
                AnnotationsRead ? PrScene.Whole(PrDetail.Annotations) : new PrSourceStatus(PrDetail.Annotations, PrSourceState.Truncated, "checkLimit", "Not all of them were read."),
                .. new[] { PrDetail.CheckSuites, PrDetail.CombinedStatus }.Where(d => !DetailShort.TryGetValue(d, out var state) || state != null)
                    .Select(d => DetailShort.TryGetValue(d, out var state) ? new PrSourceStatus(d, state!, DetailReason.GetValueOrDefault(d) ?? "pageLimit", "It was not read to the end.") : PrScene.Whole(d)),
            ]) { Link = ObservedLink, Cuts = CutsSaid ? [.. Short.Values.Select(c => new GitHubCut(c.Source, c.State, c.Reason ?? c.State, Clears.GetValueOrDefault(c.Source) ?? GitHubClears.Of(c.Reason)))] : [] };
    }

    public PrChecksAsk Ask(string freshness = PrFreshness.Current, string? head = null, string? @base = null, DateTimeOffset? now = null, PrChecksRules? rules = null, bool observed = true) =>
        new(Snapshot(), observed ? Observation() : null, freshness, head, @base, now, rules ?? (Accepted == null ? null : new(AcceptedProducers: Accepted)), Link) { ChangedPaths = Changed };

    public PrChecksDecision Decide(PrChecksRules? rules = null) => PullRequestChecks.Decide(Ask(rules: rules));

    /// <summary>
    /// The plan's replay as it begins: one workflow run with four platform jobs, of which Windows and Linux passed and
    /// both macOS jobs failed. A test adds the new go that is under way.
    /// </summary>
    public static ChecksCase FourPlatforms() => new ChecksCase()
        .Run("9001", 1, PrCheckStatus.Completed, PrConclusion.Failure)
        .Job("11", "build (windows-latest)", "9001", 1, PrCheckStatus.Completed, PrConclusion.Success)
        .Job("12", "build (ubuntu-latest)", "9001", 1, PrCheckStatus.Completed, PrConclusion.Success)
        .Job("13", "build (macos-13)", "9001", 1, PrCheckStatus.Completed, PrConclusion.Failure)
        .Job("14", "build (macos-14)", "9001", 1, PrCheckStatus.Completed, PrConclusion.Failure)
        .ProjectExpects("build (windows-latest)", "build (ubuntu-latest)", "build (macos-13)", "build (macos-14)");

    public static readonly string[] PlatformJobs = ["build (windows-latest)", "build (ubuntu-latest)", "build (macos-13)", "build (macos-14)"];
}

internal static class ChecksAsserts
{
    public static PrCheckFact Named(this PrChecksDecision decision, string name, string? producer = null) =>
        decision.Checks.Single(c => c.Name == name && (producer == null || c.Producer == producer));

    public static PrRequirementFact Requirement(this PrChecksDecision decision, string name, string? appId = null) => decision.Required.Single(r => r.Name == name && r.AppId == appId);

    /// <summary>A decision as text, for comparing two that have to be the same whatever order things were handed over in.</summary>
    public static string Said(PrChecksDecision d) => string.Join("\n",
    [
        d.State, d.Reason, string.Join(",", d.Reasons), d.Why, d.Next, d.Current.ToString(), d.Link ?? "-", d.Head ?? "-", d.Base ?? "-", d.Snapshot ?? "-", d.Binding, d.Host, d.Project,
        .. d.Required.Select(r => $"R {r.Name}|{r.AppId}|{r.RequiredBy}|{r.State}|{r.Holds}|{r.LetThroughByHost}|{string.Join(",", r.Checks)}|{string.Join(",", r.Other)}|{r.Why}"),
        .. d.Checks.Select(c => $"C {c.Key}|{c.Source}|{c.Producer}|{c.AppId}|{c.Name}|{c.Workflow}|{c.Event}|{c.State}|{c.Why}|{c.Standing}|{string.Join(";", c.Deliveries)}|{c.FailedBefore}|{c.RequiredBy}|{c.Reported}|{c.Tested}|{c.Linkage}|{c.WorkflowId}|{c.Tie}|{c.CarriedOver}"),
        .. d.Disagreements.Select(x => "D " + x), .. d.Notes.Select(n => "N " + n),
    ]);

    public static string Said(PrTriage t) => string.Join("\n",
    [
        t.Binding, t.Current.ToString(),
        .. t.Failures.Select(f => $"F {f.Check}|{f.Name}|{f.Producer}|{f.State}|{f.RequiredBy}|{f.Kind}|{string.Join(",", f.Evidence)}|{f.Why}|{f.Eligible}|{f.Hold}|{f.Profile}|{f.Ref}|{f.Incident}|{string.Join(";", f.Excerpts)}"),
    ]);

    /// <summary>The same list in a few other orders: reversed, rotated, and sorted by something that has nothing to do with it.</summary>
    public static IEnumerable<List<T>> Orders<T>(IReadOnlyList<T> items)
    {
        yield return [.. items.Reverse()];
        if (items.Count > 1) yield return [.. items.Skip(1), items[0]];
        yield return [.. items.OrderBy(i => (uint)(i!.ToString()!.Aggregate(17, (h, c) => unchecked(h * 31 + c))))];
    }
}
