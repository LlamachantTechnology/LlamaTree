using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>What reading the journal came to: what it holds, or why that isn't known (<see cref="JournalCode.Newer"/>, <see cref="JournalCode.Damaged"/>) with the reason in words.</summary>
internal sealed record JournalView(JournalState State, string? Problem = null, string? Why = null);

/// <summary>The journal of one project in one profile. (To be written: F2 of LT-244-P56-01.)</summary>
internal sealed class EngineeringJournal(string dataFolder, string project, TimeProvider? time = null, JournalFiles? files = null, TimeSpan? lockWait = null)
{
    public const int Version = 1;
    public const string FolderName = "engineering-journal", FileName = "journal.json", LockName = "journal.lock";
    public const int MaxLeaseSeconds = 86400;

    private static Exception Todo() => new NotImplementedException("The engineering journal isn't written yet: " + nameof(dataFolder));

    public static string ProjectKey(string repository) => throw Todo();
    public string Folder => System.IO.Path.Combine(dataFolder, FolderName, project);
    public string Path => System.IO.Path.Combine(Folder, FileName);
    public JournalView Read() => throw Todo();
    public JournalAnswer Acquire(string name, string holder, TimeSpan ttl) => throw Todo();
    public JournalAnswer Renew(JournalLease lease) => throw Todo();
    public JournalAnswer Release(JournalLease lease) => throw Todo();
    public JournalAnswer Watch(PrLink link, string state, string policy, string? why = null, JournalWrite? how = null) => throw Todo();
    public JournalAnswer Cursor(string name, long sequence, string value, JournalWrite? how = null) => throw Todo();
    public JournalAnswer Reserve(RepairIntent intent, JournalWrite? how = null) => throw Todo();
    public JournalAnswer Repair(string intentId, string outcome, string? superseded = null, JournalWrite? how = null) => throw Todo();
    public JournalAnswer Prepare(ActionIntent intent, JournalWrite? how = null) => throw Todo();
    public JournalAnswer Dispatching(string operationId, JournalWrite? how = null) => throw Todo();
    public JournalAnswer Settle(string operationId, string status, RemoteReceipt? receipt = null, JournalWrite? how = null) => throw Todo();
    public JournalAnswer ReserveInvocation(AppInvocation invocation, JournalWrite? how = null) => throw Todo();
    public JournalAnswer BeginInvocation(string reservation, JournalWrite? how = null) => throw Todo();
    public JournalAnswer EndInvocation(string reservation, string state, string? evidenceId = null, string? evidence = null, string? why = null, JournalWrite? how = null) => throw Todo();
    public JournalAnswer Forget(string kind, string id, JournalWrite? how = null) => throw Todo();
    public JournalAnswer StartAfresh(string why) => throw Todo();
}
