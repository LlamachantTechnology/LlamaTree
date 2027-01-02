using System.Text.Json;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Teams.Engineering.WorkflowRequests;

namespace LlamaTree;

internal sealed partial class AppHost
{
    private readonly WorkflowPreviews workflowPreviews = new(TimeProvider.System);
    private readonly Dictionary<string, DesktopPull> pullWindows = new();

    private async Task<(EngineeringRun Run, EngineeringCoordinator? Coordinator)> WorkflowContext(
        EngineeringRuns runs, JsonElement msg)
    {
        if (!runs.Enabled || msg.GetRawText().Length > 128 * 1024)
            throw new ArgumentException("Enable Engineering Runs and use a bounded request.");
        var id = Field(msg, "id");
        var runId = Field(msg, "run");
        if (serverSessions.ContainsKey(id) || !sessions.TryGetValue(id, out var s) || s.Agent == null)
            throw new ArgumentException("Use the local lead session.");
        var root = await GitService.GetTopLevelAsync(s.Info.Directory) ?? throw new ArgumentException("Open the local repository.");
        root = Path.GetFullPath(root);
        if (await RepoTrust.RefusalAsync(root, "use engineering workflows") is { } why) throw new ArgumentException(why);
        var c = runId == "start" ? null : runs.Of(runId) ?? throw new ArgumentException("Reopen this run.");
        var run = c?.Run ?? new EngineeringRun { RunId = "start", LeadSessionId = id, RepoIdentity = root };
        Validate(msg, run, !serverSessions.ContainsKey(id) && sessions.TryGetValue(id, out var still) && still == s,
            runs.Enabled && run.RepoIdentity == root);
        if (run.Demo != null || c != null && (runs.HeldOf(runId) != null ||
            EngineeringBoard.Shown(runs.All, id)?.RunId != runId))
            throw new ArgumentException("Use the current local run.");
        return (run, c);
    }

    private static AppTrusted Catalog(EngineeringRuns runs, string root)
    {
        var result = AppTrusted.Load(Path.Combine(runs.Store.DataFolder, "app-profiles"), [root]);
        return result.Value ?? throw new ArgumentException(result.Why ?? "Install a trusted local application profile first.");
    }

    private sealed record StartPermission(string Root, WorkflowChoice Options, ApplicationEditor.ApprovedStart[] Approved);

    private async Task<ApplicationStart> ApprovedApplication(EngineeringRuns runs, JsonElement msg, string lead)
    {
        var (run, c) = await WorkflowContext(runs, msg);
        var allow = new WorkflowActions(runs.Store.DataFolder, workflowPreviews).Confirm<StartPermission>(run, msg);
        if (c != null || lead != run.LeadSessionId || allow.Root != run.RepoIdentity ||
            allow.Options != new WorkflowOptions(runs.Store, run.RepoIdentity).Get() || !allow.Options.Applications)
            throw new ArgumentException("Review this project's launch again.");
        var browser = await BrowserFor(allow.Approved.Select(d => d.Scenario));
        return ApplicationEditor.Confirm(Catalog(runs, run.RepoIdentity), allow.Approved, browser, await DesktopFor(allow.Approved.Select(d => d.Scenario)));
    }

    private static async Task<AppDesktopStatus?> DesktopFor(IEnumerable<string> scenarios) =>
        scenarios.Any(json => AppActions.Read(json).Value?.Driver == AppDriverName.Desktop)
            ? await AppDesktopPackage.ProbeAsync() : null;

    private static async Task<AppBrowserStatus?> BrowserFor(IEnumerable<string> scenarios) =>
        scenarios.Any(json => AppActions.Read(json).Value?.Driver == AppDriverName.Browser)
            ? await AppBrowserPackage.ProbeAsync() : null;

    private async Task<object?> WorkflowRequestAsync(EngineeringRuns runs, string type, JsonElement msg)
    {
        var (run, coordinator) = await WorkflowContext(runs, msg);
        var settings = new WorkflowOptions(runs.Store, run.RepoIdentity);
        var options = settings.Get();
        var actions = new WorkflowActions(runs.Store.DataFolder, workflowPreviews);
        if (type == "engineering.options") return options;
        if (type == "engineering.options.save")
        {
            if (!msg.TryGetProperty("revision", out var revision) || revision.ValueKind != JsonValueKind.Number ||
                !revision.TryGetInt64(out long seen) || seen != options.Revision)
                throw new ArgumentException("Read these project options again.");
            var next = settings.Set(options, Flag(msg, "pullRequests"), Flag(msg, "applications"));
            if (!next.PullRequests)
                foreach (var item in runs.All.Where(r => r.RepoIdentity == run.RepoIdentity))
                    if (pullWindows.Remove(item.RunId, out var window)) window.Dispose();
            return next;
        }
        if (type.StartsWith("engineering.pr.", StringComparison.Ordinal))
        {
            if (!options.PullRequests || coordinator == null) throw new ArgumentException("Enable pull requests for this project.");
            if (run.Repair is { } order && run.References?.Link == order.Intent.Link &&
                type is "engineering.pr.stop" or "engineering.pr.revoke" or "engineering.pr.inspect" or "engineering.pr.pause" or "engineering.pr.resume" &&
                runs.Of(order.Intent.ParentRunId)?.Run is { } parent && parent.RepoIdentity == run.RepoIdentity &&
                parent.References?.Link == order.Intent.Link && pullWindows.TryGetValue(parent.RunId, out var owner))
                return await owner.RequestAsync(runs, actions, type, msg);
            if (!pullWindows.TryGetValue(run.RunId, out var desk))
                pullWindows[run.RunId] = desk = new(runs.Store, coordinator, GitHubClient.OverNetwork(), TimeProvider.System,
                    GitHubClient.NetworkHandler, StoredGitCredentials.Shared);
            return await desk.RequestAsync(runs, actions, type, msg);
        }
        if (!options.Applications) throw new ArgumentException("Enable application tests in this project.");
        if (coordinator == null)
        {
            if (type != "engineering.app.preview" || ApplicationStart.Read(msg) is not { } start)
                throw new ArgumentException("Preview the scenarios and launches before starting.");
            var browser = await BrowserFor(start.Scenarios.Select(d => d.Json));
            var preview = ApplicationEditor.StartPreview(Catalog(runs, run.RepoIdentity), start, browser, await DesktopFor(start.Scenarios.Select(d => d.Json)));
            return actions.Show(run, "startApp", new { scenarios = preview.Select(p => new
            {
                p.Launch, p.New, p.Withheld, scenario = JsonSerializer.Deserialize<JsonElement>(p.Scenario)
            }) }, new StartPermission(run.RepoIdentity, options, preview));
        }
        void Changed() => RunOnUi(() => Post(EngineeringMessage(runs)));
        var editor = new ApplicationEditor(runs.Store, coordinator, changed: Changed);
        switch (type)
        {
            case "engineering.app.inspect": return editor.Inspection(await AppBrowserPackage.ProbeAsync(), await AppDesktopPackage.ProbeAsync());
            case "engineering.app.artifact": return editor.Artifact(Field(msg, "artifact"), Field(msg, "invocation"));
            case "engineering.app.preview":
                var preview = editor.Inspect(Field(msg, "proposal"));
                return actions.Show(run, "editApp", new { preview.Launch, preview.Weakens, preview.Change.Reason,
                    preview.Change.Changes, preview.Invalidation, scenario = preview.Change.Spec.ToJson() }, preview);
            case "engineering.app.save":
                var approved = actions.Confirm<ApplicationEdit>(run, msg);
                await editor.SaveAsync(approved, approved.Weakens);
                return new { message = "Saved the new version. Run the affected checks again." };
            case "engineering.attend":
                if (run.ApplicationChecks?.Answer(Field(msg, "invocation"), Flag(msg, "allow"),
                    msg.TryGetProperty("capture", out _) && Flag(msg, "capture")) != true)
                    throw new ArgumentException("That launch is no longer pending.");
                return null;
            default: throw new ArgumentException("Unknown engineering action.");
        }
    }
}
