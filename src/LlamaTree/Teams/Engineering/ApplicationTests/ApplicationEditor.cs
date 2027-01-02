namespace LlamaTree.Teams.Engineering.ApplicationTests;

internal sealed record ApplicationEdit(AppPreview Change, AppInvalidation Invalidation, string Launch, int Version)
{
    public bool Weakens => Change.Marked.Count > 0;
}

internal sealed record ApplicationRevision(int Version, ApproveScenario Approval,
    [property: System.Text.Json.Serialization.JsonIgnore] ApplicationChecks Checks) : EngineeringCommand
{
    internal EngineeringResult Apply(EngineeringRun run, DateTime now)
    {
        if (run.Version != Version || run.Repair != null || run.Demo != null)
            return EngineeringResult.Refused("stale_editor", "Open the current original run before revising the scenario.");
        var result = EngineeringReferences.Apply(run, Approval, now);
        if (!result.Ok) return result;
        run.Applications ??= new();
        run.ApplicationChecks ??= Checks;
        return result;
    }
}

// The person can add a requirement during planning and review proposals from another actor.
// An edit never stands in for a second reviewer, even in a different window.
internal sealed class ApplicationEditor(EngineeringStore store, EngineeringCoordinator coordinator, AppTrusted? catalog = null,
    Action? changed = null)
{
    internal sealed record ApprovedStart(string Scenario, string Identity, string Launch, bool New, bool Withheld);

    internal static ApprovedStart StartPreview(AppTrusted local, string scenario,
        bool fresh = false, bool withheld = false, AppBrowserStatus? browser = null, AppDesktopStatus? desktop = null)
    {
        var spec = Must(AppActions.Read(scenario));
        if (spec.Driver is not (AppDriverName.Http or AppDriverName.Browser or AppDriverName.Desktop) || spec.Authority != null || spec.Version != 1 || (AppCollection.Of(spec.Id) == AppCollection.Withheld) != withheld)
            throw new ArgumentException("Choose a new HTTP, browser or native desktop scenario.");
        var pinned = Must(local.Pin(spec));
        if (spec.Driver == AppDriverName.Browser && browser?.Supports(pinned) != true)
            throw new ArgumentException(browser?.Why ?? "Provision the matching Playwright and Chromium driver build with closeBrowserContext cleanup.");
        if (spec.Driver == AppDriverName.Desktop && desktop?.Supports(pinned) != true)
            throw new ArgumentException(desktop?.Why ?? AppDesktopPackage.Missing + " Match the helper build, direct in-copy executable, desktop-session lease and closeWindow cleanup.");
        return new(pinned.Spec.ToJson().ToJsonString(), pinned.Identity, Launch(pinned.Profile), fresh, withheld);
    }

    internal static ApprovedStart[] StartPreview(AppTrusted local, ApplicationStart start, AppBrowserStatus? browser = null, AppDesktopStatus? desktop = null) =>
        [.. start.Scenarios.Select(d => StartPreview(local, d.Json, d.New, d.Withheld, browser, desktop))];

    internal static ApplicationStart StartApproved(AppTrusted local, params ApprovedStart[] shown) =>
        Confirm(local, shown, null);

    internal static ApplicationStart Confirm(AppTrusted local, ApprovedStart[] shown, AppBrowserStatus? browser, AppDesktopStatus? desktop = null) =>
        new([.. shown.Select(d =>
        {
            if (StartPreview(local, d.Scenario, d.New, d.Withheld, browser, desktop) != d)
                throw new ArgumentException("The local profile or driver changed after the preview.");
            return new ApplicationDefinition(d.Scenario, d.New, d.Withheld, d.Identity);
        })]);

    public object Inspection(AppBrowserStatus? browser = null, AppDesktopStatus? desktop = null)
    {
        var run = Run;
        var summaries = EngineeringApplications.Summaries(run).TakeLast(30).ToList();
        var controls = Folder;
        var profiles = EngineeringReferences.Approved(run).Select(reference =>
        {
            var folder = AppScenarioStore.Of(store, run.RunId, AppCollection.Of(reference.Id), [run.RepoIdentity]);
            var spec = Must(folder.Read(Owner, reference.Id, reference.Version)).Spec;
            var local = Trusted.Pin(spec);
            return new { spec.Id, spec.Version, spec.Required, spec.Driver, spec.DriverVersion, spec.Profile, spec.ProfileVersion,
                available = local.Value is { } current && current.Identity == reference.Identity &&
                    (spec.Driver == AppDriverName.Http && spec.DriverVersion == AppHttpDriver.Version || browser?.Supports(current) == true || desktop?.Supports(current) == true),
                launch = local.Value is { } pinned && pinned.Identity == reference.Identity ? Launch(pinned.Profile) : "Profile changed or unavailable.",
                cleanup = local.Value?.Cleanup };
        }).ToArray();
        return new
        {
            target = run.CandidateTask()?.OutputCommit, baseline = run.BaseCommit, profiles,
            observations = run.Applications?.Goes.TakeLast(30).Select(g => new { g.Target.Purpose, g.Target.Commit, g.Observed?.Process, g.End }),
            evidence = AppEvidenceRecord.Protected(AppEvidenceRecord.Json(summaries)),
            proposals = controls.Proposals(Owner).Where(p => p.By.Id != ReferenceActor.Person).Select(p => new { p.Id, scenario = p.Spec.Id, p.Reason }),
            artifacts = summaries.SelectMany(s => s.Goes).SelectMany(g => g.Attachments.Select(a => new { a.Id, g.Invocation, name = a.Kind + " " + a.Id }))
        };
    }

    public object Artifact(string id, string invocation)
    {
        var run = Run;
        var artifacts = run.ApplicationChecks?.Artifacts(run) ?? throw new ArgumentException("Open the original application run.");
        foreach (var scenario in EngineeringApplications.Summaries(run))
        foreach (var go in scenario.Goes.Where(g => g.Invocation == invocation))
        foreach (var file in go.Attachments.Where(a => a.Id == id))
        {
            var result = Must(AppEvidenceRecord.Resolve(artifacts, scenario, go, file));
            if (result.Differs.Count != 0) throw new ArgumentException("The saved attachment changed.");
            var read = Must(artifacts.Read(new AppArtifactRef(run.RunId, id, file.Digest)));
            return new { file.Kind, file.MediaType, file.Redaction, file.Digest, file.Bytes,
                text = file.MediaType.StartsWith("text/", StringComparison.Ordinal) || file.MediaType.Contains("json", StringComparison.Ordinal)
                    ? AppArtifactText.Label(System.Text.Encoding.UTF8.GetString(read.Bytes), 16000)
                    : "Binary content is unavailable in the text viewer." };
        }
        throw new ArgumentException("The attachment does not belong to the selected invocation.");
    }

    private EngineeringRun Run => coordinator.Run;
    private static T Must<T>(AppOutcome<T> answer) where T : class =>
        answer.Value ?? throw new ArgumentException(answer.Why ?? answer.Code);
    private static AppActor Owner => AppActor.ByPerson("Running application");
    private AppScenarioStore Folder => AppScenarioStore.Of(store, Run.RunId, AppCollection.Disclosed, [Run.RepoIdentity]);
    private AppTrusted Trusted => catalog ?? Must(AppTrusted.Load(Path.Combine(store.DataFolder, "app-profiles"), [Run.RepoIdentity]));

    private string Propose(AppActor by, string scenario, string reason)
    {
        var run = Run;
        var spec = Must(AppActions.Read(scenario));
        if (run.Repair != null || run.Demo != null || run.Phase == RunPhase.Cancelled ||
            string.IsNullOrWhiteSpace(reason) || AppCollection.Of(spec.Id) != AppCollection.Disclosed)
            throw new ArgumentException("Choose a disclosed scenario of the original run and explain the change.");
        var record = AppRunRecord.Of(run);
        var folder = Folder;
        if (by.Role == AppActorRole.Owner) Must(folder.Begin(by, record));
        return Must(folder.Propose(by, scenario, reason, record.Scenario(spec.Id)?.Digest, record: record)).Id;
    }

    public string Propose(string actor, string scenario, string reason) =>
        Propose(AppActor.Of(Run, actor), scenario, reason);
    public ApplicationEdit Preview(string scenario, string reason) => Inspect(Propose(Owner, scenario, reason));
    public IReadOnlyList<AppProposal> Proposals() => Folder.Proposals(Owner);

    public ApplicationEdit Inspect(string id)
    {
        var run = Run;
        var trusted = Trusted;
        var shown = Must(Folder.Diff(Owner, id, trusted, AppRunRecord.Of(run)));
        var profile = Must(trusted.Pin(shown.Spec)).Profile;
        return new(shown, AppInvalidation.Of(run, shown.Spec), Launch(profile), run.Version);
    }

    internal static string Launch(AppProfile p) => string.Join(" then ", new[] { p.Build, p.Launch }
        .OfType<AppCommand>().Select(c => EngineeringBoard.Line(c.Executable, c.Arguments)));

    public async Task SaveAsync(ApplicationEdit seen, bool allowWeakening)
    {
        var run = Run;
        if (run.Version != seen.Version || run.Repair != null || run.Demo != null || run.Phase == RunPhase.Cancelled)
            throw new ArgumentException("The run changed after the preview. Review the current version.");
        var folder = Folder;
        var saved = Must(folder.Approve(Owner, seen.Change.Proposal.Id, seen.Change.Identity, Guid.NewGuid().ToString("N"),
            Trusted, AppRunRecord.Of(run), allowWeakening));
        var approval = new ApproveScenario(Guid.NewGuid().ToString("N"), ReferenceActor.Person,
            run.References?.Revision ?? 0, saved.Reference);
        var checks = run.ApplicationChecks ?? new ApplicationChecks(store, run, catalog) { Coordinator = coordinator };
        if (run.ApplicationChecks == null && changed != null) checks.AskFromWindow(changed);
        var result = await coordinator.SendAsync(new ApplicationRevision(run.Version, approval, checks));
        if (!result.Ok) throw new ArgumentException(result.Message);
        Must(folder.Complete(AppActor.ByHost(Run, "window"), saved.Kept.Proposal, AppRunRecord.Of(Run)));
        changed?.Invoke();
    }
}
