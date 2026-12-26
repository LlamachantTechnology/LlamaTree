using LlamaTree.Relay;
using LlamaTree.Sessions;
using LlamaTree.Teams;
using LlamaTree.Teams.Engineering;

namespace LlamaTree;

// Engineering runs in the app: the runs of this profile, opened before any agent's call is taken, and what carries out
// what they decide (sessions through the same control, rules and limits as a workflow's collaborators). A preview, off
// unless the profile turns it on (EngineeringFeature); there's no way to start one from the window yet.
internal sealed partial class AppHost
{
    /// <summary>This profile's engineering runs. Null until <see cref="StartPanels"/>.</summary>
    private EngineeringRuns? engineering;

    /// <summary>A run's workers' sessions, started and stopped as a workflow's collaborators are: by LlamaTree, for the lead.</summary>
    private sealed class WorkerSessions(SessionControl control) : IWorkerSessions
    {
        public async Task<string> StartAsync(string lead, string name, string command, string brief, string directory, SessionWork work, Func<string, Task> bound) =>
            (await control.StartMemberAsync(lead, name, command, brief, directory: directory, work: work, bound: bound)).Id;

        public void Stop(string lead, string session)
        {
            try { control.Stop(lead, session); }
            catch (ControlException) { /* gone already, or no longer the lead's: there's nothing left to stop */ }
        }
    }

    private EngineeringRuns StartEngineering(TeamRunner teams)
    {
        var store = new EngineeringStore(SessionStore.AppDataFolder);
        var checks = new CheckRunner(store);
        var workers = new WorkerSessions(Driving);
        var (workspaces, changes) = (new GitWorkspaces(), new TeamSnapshots());
        var host = new ControlHost(this);
        var runs = new EngineeringRuns(SessionStore.AppDataFolder, teams.Store, c => new EngineeringDispatch(c, workers, workspaces, changes, checks).Attach())
        {
            Known = () => [.. host.Sessions().Select(s => (s.Id, s.Name))],
        };
        // Held before anything else happens: what was under way when LlamaTree closed isn't started again by itself.
        // Not on this thread's own queue, which is waiting here.
        foreach (var problem in Task.Run(runs.OpenAsync).GetAwaiter().GetResult()) AppLog.Warn("engineering: " + problem);
        return runs;
    }
}
