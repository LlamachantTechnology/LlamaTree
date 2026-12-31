using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// Two clocks a test moves by hand, as a machine has them: the time of day, which someone can set to anything, and
/// the count of time passed, which only goes forward. Time passing moves both; setting the time of day moves one.
/// </summary>
internal sealed class JournalClock(DateTime at) : TimeProvider
{
    private long passed;

    public DateTime Wall { get; private set; } = at;

    public override DateTimeOffset GetUtcNow() => new(Wall, TimeSpan.Zero);
    public override long GetTimestamp() => passed;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>Time passes.</summary>
    public void Pass(TimeSpan by)
    {
        passed += by.Ticks;
        Wall += by;
    }

    /// <summary>Someone sets the time of day, forwards or backwards. No time has passed.</summary>
    public void Set(DateTime wall) => Wall = wall;
}

/// <summary>The process ending at one point: nothing after it runs, and what is on disk is all there is.</summary>
internal sealed class Crash(string at) : Exception("The process ended " + at + ".");

/// <summary>
/// The points at which a piece of work can be cut off, counted as they are passed: before and after every file
/// written and every file put in place, and before and after every save of a run. With <see cref="CrashAt"/>, the
/// process ends at that point.
/// </summary>
internal sealed class FaultPlan
{
    public List<string> Points { get; } = [];
    public int? CrashAt { get; set; }
    /// <summary>Given a point's name: something to fail with there (a write that is denied), or null.</summary>
    public Func<string, Exception?>? Fail { get; set; }
    public bool Crashed { get; private set; }

    public void At(string point)
    {
        Points.Add(point);
        if (Points.Count - 1 == CrashAt)
        {
            Crashed = true;
            throw new Crash(point);
        }
        if (Fail?.Invoke(point) is { } failure) throw failure;
    }

    /// <summary>For a step whose caller turns every failure into an answer (a coordinator's save): the process still ended.</summary>
    public void ThrowIfCrashed()
    {
        if (Crashed) throw new Crash(Points[^1]);
    }

    /// <summary>A run's save with a point on either side of it.</summary>
    public Func<EngineeringRun, Task> Around(EngineeringStore store) => run =>
    {
        At($"before save {run.RunId}");
        store.Save(run);
        At($"after save {run.RunId}");
        return Task.CompletedTask;
    };
}

/// <summary>The journal's steps on disk with a point on either side of each write and each move.</summary>
internal sealed class FaultyFiles(FaultPlan plan) : JournalFiles
{
    public FaultPlan Plan { get; } = plan;

    /// <summary>The file as a point names it: each save's new file has a name of its own, and is "the .tmp" all the same.</summary>
    private static string Named(string path) => System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(path), @"\.[0-9a-f]{32}\.tmp$", ".tmp");

    public override void Write(string path, byte[] bytes)
    {
        Plan.At("before write " + Named(path));
        base.Write(path, bytes);
        Plan.At("after write " + Named(path));
    }

    public override void Replace(string temp, string path, string? backup)
    {
        Plan.At("before move " + Path.GetFileName(path));
        base.Replace(temp, path, backup);
        Plan.At("after move " + Path.GetFileName(path));
    }
}

/// <summary>
/// The journal's files as another process has them: nothing of this process's own keeps it out, only the lock on
/// the file itself, which is all two processes share.
/// </summary>
internal sealed class OtherProcessFiles : JournalFiles
{
    public override IDisposable? Lock(string path) => LockFile(path);
}

/// <summary>A host that counts what is sent to it: one branch, moved forward by a push. What a real one is asked is read back, never assumed.</summary>
internal sealed class FakeRemote(string @ref, string at)
{
    public Dictionary<string, string> Refs { get; } = new() { [@ref] = at };
    /// <summary>How many pushes reached the host.</summary>
    public int Sends { get; private set; }
    /// <summary>The process ends just before the push leaves, or just after the host took it.</summary>
    public bool CrashBeforeSend { get; set; }
    public bool CrashAfterSend { get; set; }
    /// <summary>The host takes the push and its answer never arrives.</summary>
    public bool LoseAnswer { get; set; }

    public void Push(ActionIntent action)
    {
        if (CrashBeforeSend) throw new Crash("before the push was sent");
        Sends++;
        var old = action.Expected.Single(e => e.What == RemoteWhat.Ref && e.Name == action.Destination.Ref).Value;
        if (Refs.GetValueOrDefault(action.Destination.Ref!) == old) Refs[action.Destination.Ref!] = action.Commit!;
        if (CrashAfterSend) throw new Crash("after the host took the push");
        if (LoseAnswer) throw new IOException("The connection was closed before the host answered.");
    }

    /// <summary>What the host holds for the action, when that is what the action was to make it.</summary>
    public RemoteReceipt? Read(ActionIntent action, DateTime now) =>
        Refs.GetValueOrDefault(action.Destination.Ref!) == action.Commit ? new RemoteReceipt(RemoteWhat.Ref, action.Destination.Ref!, action.Commit!, now) : null;
}

/// <summary>A driver that counts its goes, and keeps what each saw where evidence is kept (which is not the journal).</summary>
internal sealed class FakeDriver
{
    public int Runs { get; private set; }
    public Dictionary<string, AppEvidence> Kept { get; } = [];
    public bool CrashBeforeRun { get; set; }
    public bool CrashAfterRun { get; set; }

    public AppEvidence Run(AppInvocation go, string runId)
    {
        if (CrashBeforeRun) throw new Crash("before the driver was started");
        Runs++;
        var evidence = FactFixtures.Evidence() with
        {
            EvidenceId = "evidence-" + go.InvocationId, RunId = runId, TaskId = go.TaskId, AttemptId = go.AttemptId, InvocationId = go.InvocationId, Purpose = go.Purpose, Commit = go.Commit,
            Scenario = go.Scenario, ScenarioVersion = go.ScenarioVersion, Spec = go.Spec,
        };
        Kept[evidence.EvidenceId] = evidence;
        if (CrashAfterRun) throw new Crash("after the driver ended");
        return evidence;
    }
}

/// <summary>What the tests of the journal share.</summary>
internal static class Journals
{
    public const string Project = "project1";
    public static readonly DateTime T0 = new(2030, 1, 15, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The project's journal, in which the person has said that the watches are as they want them (since the sixth
    /// review a journal that begins from nothing gives no leave before that): what a test that is about something
    /// else works in. <see cref="Unbegun"/> is the journal with nothing said.
    /// </summary>
    public static EngineeringJournal Open(TempFolder temp, TimeProvider? clock = null, JournalFiles? files = null, TimeSpan? wait = null)
    {
        if (clock != null) Clock.Value = clock;
        var plain = new EngineeringJournal(temp.Path, Project);
        if (!Directory.Exists(plain.Folder) && !Directory.Exists(Path.Combine(temp.Path, EngineeringJournal.SeenFolderName)))
            Ok(plain.WatchesKnown(JournalPerson.AtControls("a test", JournalActs.WatchesKnown, null, TimeProvider.System)));
        return new(temp.Path, Project, clock, files, wait);
    }

    /// <summary>As <see cref="Open"/>, with the lease of <see cref="Any"/> taken as well: for the journal's own tests, which keep cursors under it and count revisions from <see cref="Base"/>.</summary>
    public static EngineeringJournal Opened(TempFolder temp, TimeProvider? clock = null, JournalFiles? files = null, TimeSpan? wait = null)
    {
        if (clock != null) Clock.Value = clock;
        // Through a journal of its own on the same folder, with nothing of the test's in its way (a clock, files made to fail).
        var plain = new EngineeringJournal(temp.Path, Project);
        if (!Directory.Exists(plain.Folder) && !Directory.Exists(Path.Combine(temp.Path, EngineeringJournal.SeenFolderName)))
        {
            Ok(plain.WatchesKnown(JournalPerson.AtControls("a test", JournalActs.WatchesKnown, null, TimeProvider.System)));
            Any(plain);
        }
        return new(temp.Path, Project, clock, files, wait);
    }

    /// <summary>The revision of a journal as <see cref="Opened"/> first gives it: the person's word that it begins here, and the lease of <see cref="Any"/>.</summary>
    public const long Base = 2;

    /// <summary><see cref="Open"/> by the name the journal's own tests know it by, where they have <see cref="Opened"/> as theirs: for a test that counts the leases, or their epochs.</summary>
    public static EngineeringJournal Begun(TempFolder temp, TimeProvider? clock = null) => Open(temp, clock);

    /// <summary>The project's journal as it is found, with nothing done in it by anyone: for a test of a journal that begins from nothing.</summary>
    public static EngineeringJournal Unbegun(TempFolder temp, TimeProvider? clock = null)
    {
        if (clock != null) Clock.Value = clock;
        return new(temp.Path, Project, clock);
    }

    /// <summary>The clock the test last opened a journal with, if it gave one: what the person acts by where a test doesn't say (<see cref="Acting"/>).</summary>
    private static readonly AsyncLocal<TimeProvider?> Clock = new();

    public static JournalAnswer Ok(JournalAnswer answer)
    {
        Assert.True(answer.Ok, answer.Code + ": " + answer.Message);
        return answer;
    }

    /// <summary>The answer was a refusal with <paramref name="code"/>, said in words too.</summary>
    public static JournalAnswer Refused(string code, JournalAnswer answer)
    {
        Assert.False(answer.Ok);
        Assert.Equal(code, answer.Code);
        Assert.False(string.IsNullOrWhiteSpace(answer.Message));
        return answer;
    }

    public static EngineeringResult Ok(EngineeringResult result)
    {
        Assert.True(result.Ok, result.Code + ": " + result.Message);
        return result;
    }

    public static EngineeringResult Refused(string code, EngineeringResult result)
    {
        Assert.False(result.Ok);
        Assert.Equal(code, result.Code);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
        return result;
    }

    public static EngineeringScheduler Scheduler(int from = 0)
    {
        var (n, h) = (from, from);
        return new EngineeringScheduler(() => "t" + ++n, () => "h" + ++h);
    }

    /// <summary>A run with someone who writes, someone who reviews and has a place already, and a plan of one task under way.</summary>
    public static EngineeringRun NewRun(string id = "run1") => new()
    {
        RunId = id, LeadSessionId = "lead", BaseCommit = FactFixtures.Evidence().Base,
        Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 2 }, new EngineeringRole { Id = "reviewer", Title = "Reviewer", Reviews = true }],
        Workers = [new EngineeringWorker { Id = "designer", RoleId = "reviewer" }],
    };

    public static PlanProposal Plan(params string[] keys) => new()
    {
        Tasks = [.. keys.Select(k => new PlannedTask { Key = k, Title = "Do " + k, AllowedRoleIds = ["writer"], WriteScopes = [k + "/"], Acceptance = [k + " works"] })],
    };

    /// <summary>The go under way at the task called <paramref name="key"/>.</summary>
    public static EngineeringAttempt Go(EngineeringRun run, string key = "a") => run.Attempt(run.Tasks.Single(t => t.Key == key).CurrentAttemptId)!;

    /// <summary>The booking scenario as approved, by reference.</summary>
    public static ScenarioRef Scenario(Func<AppSpec, AppSpec>? change = null)
    {
        var spec = FactFixtures.Spec(FactFixtures.PinnedSpec);
        if (change != null)
        {
            // An approval is of one content: what the test changed is approved as it is now, by whoever approved it.
            spec = change(spec);
            if (spec.Authority is { } by && by.Digest != spec.Digest) spec = spec.Approve(by.Role, by.Approval);
        }
        var (reference, problem) = ScenarioRef.Of(spec);
        Assert.True(reference != null, problem);
        return reference!;
    }

    /// <summary>The go under way at <paramref name="key"/> as it stands once LlamaTree has frozen its work: at the commit the fixtures' evidence is of.</summary>
    public static EngineeringAttempt Freeze(EngineeringRun run, string key = "a")
    {
        var go = Go(run, key);
        (go.FrozenCommit, go.FrozenTree) = (FactFixtures.Evidence().Commit, FactFixtures.Evidence().Tree);
        return go;
    }

    /// <summary>Evidence of the booking scenario for the go under way in <paramref name="run"/> (frozen at the commit it is of), by reference.</summary>
    public static AppEvidenceRef Evidence(EngineeringRun run, Func<AppEvidence, AppEvidence>? change = null, string key = "a")
    {
        var go = Freeze(run, key);
        var evidence = FactFixtures.Evidence() with { RunId = run.RunId, TaskId = go.TaskId, AttemptId = go.AttemptId, Spec = Scenario().Digest };
        var (reference, problem) = AppEvidenceRef.Of(change?.Invoke(evidence) ?? evidence);
        Assert.True(reference != null, problem);
        return reference!;
    }

    /// <summary>A reservation of one go of the driver at the booking scenario, for the go under way in <paramref name="run"/>.</summary>
    public static AppInvocation Invocation(EngineeringRun run, string reservation = "reservation-app-1", string invocation = "invocation-1", int go = 1)
    {
        var (attempt, evidence) = (Go(run), FactFixtures.Evidence());
        return new AppInvocation(reservation, invocation, run.RunId, attempt.TaskId, attempt.AttemptId, CheckPurpose.Candidate, evidence.Commit, evidence.Scenario, evidence.ScenarioVersion, Scenario().Digest,
            null, go, InvocationState.Reserved, null, null, null);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Senders = new();

    /// <summary>The journal, with the fixtures' pull request watched in it (kept by the person, with leave to publish repairs): what a repair's child is started for.</summary>
    public static EngineeringJournal Watching(EngineeringJournal journal)
    {
        Send(journal);
        return journal;
    }

    /// <summary>
    /// What leave to send, or to start a driver's go, is asked with in a test that is about something else: a lease
    /// taken once for the journal's folder, and the fixtures' pull request, which the person has watched. The same
    /// for every window on that folder, as one holder would have it.
    /// </summary>
    public static JournalWrite Send(EngineeringJournal window) => Held(window, JournalLeases.Sender) with { Watch = FactFixtures.Link().Fingerprint };

    /// <summary>What leave to start a driver's go for the run <paramref name="runId"/> is asked with: the lease named for that run, taken once for the journal's folder.</summary>
    public static JournalWrite Start(EngineeringJournal window, string runId = "run1") => Held(window, JournalLeases.Run(runId));

    /// <summary>The lease repairs' children are started under, taken once for the journal's folder (with the fixtures' pull request watched).</summary>
    public static JournalLease Repairs(EngineeringJournal window) => Held(window, JournalLeases.Repairs).Under!;

    /// <summary>The lease a watched link's cursors are kept under, taken once for the journal's folder (with the fixtures' pull request watched), for that watch.</summary>
    public static JournalWrite Reader(EngineeringJournal window) => Held(window, JournalLeases.Watcher) with { Watch = FactFixtures.Link().Fingerprint };

    /// <summary>A lease of no particular name, taken once for the journal's folder: what a cursor that is nobody's in particular is kept under (since the sixth review a cursor needs a lease).</summary>
    public static JournalWrite Any(EngineeringJournal window) => Held(window, "any", watched: false);

    /// <summary>What an operation is kept under before it is sent (since the sixth review: the sender's lease), with no watch named.</summary>
    public static JournalWrite Sender(EngineeringJournal window) => Held(window, JournalLeases.Sender, watched: false);

    private const string Holder = "window-a";   // the name the tests' own windows take a lease by: one holder, whoever asks first

    private static JournalWrite Held(EngineeringJournal window, string name, bool watched = true)
    {
        // Through a journal of its own on the same folder, with nothing of the test's in its way (a clock, files made to fail),
        // and with the window's own key where it has one: a sealed journal is nobody's without it.
        var folder = window.Folder;
        var seal = (JournalSeal?)typeof(EngineeringJournal).GetField("_seal", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window);
        var journal = new EngineeringJournal(Path.GetDirectoryName(Path.GetDirectoryName(folder)!)!, Path.GetFileName(folder), seal: seal);
        var (link, view) = (FactFixtures.Link(), journal.Read());
        // A journal that can't be read gives no lease: the test is then about that, and what it asks with is refused for it.
        if (view.Problem != null) return new JournalWrite(Under: new JournalLease(name, Holder, 1));
        // The fixtures' pull request is watched on the person's word the first time a lease for it is asked for, and not again (a test may forget it).
        if (watched && Senders.TryAdd(folder + "\n" + name, true) && view.State.Watch(link.Fingerprint) == null)
            Ok(journal.Watch(link, WatchState.Watching, PrPolicy.PublishRepairs, how: AsPerson(JournalActs.Watch, JournalActs.WatchTo(link.Fingerprint, WatchState.Watching, PrPolicy.PublishRepairs), TimeProvider.System)));
        // The lease as the journal has it, whoever took it (the test itself, as one holder would have it for every window); taken where there is none.
        if (view.State.Lease(name) is { } kept) return new JournalWrite(Under: new JournalLease(kept.Name, kept.Holder, kept.Epoch));
        var taken = journal.Acquire(name, Holder, TimeSpan.FromSeconds(EngineeringJournal.MaxLeaseSeconds));
        return new JournalWrite(Under: taken.Lease ?? new JournalLease(name, Holder, 1));
    }

    /// <summary>
    /// The person as it was before an act was named: one that names no act, which the journal takes for nothing.
    /// Kept so that what was written against it says so when it runs; a test has the person act with <see cref="Acting"/>.
    /// </summary>
    public static readonly JournalPerson Me = JournalPerson.AtControls("a test");

    /// <summary>The person, doing one thing in the window now, by <paramref name="clock"/> where the journal has one of its own: what a test has in place of a click.</summary>
    public static JournalPerson Acting(string act, string? subject = null, TimeProvider? clock = null) => JournalPerson.AtControls("a test", act, subject, clock ?? Clock.Value);

    /// <summary>A change the person makes: <see cref="Acting"/>, as the change is asked for.</summary>
    // The confirmation in a record names the action. The control supplies the
    // person's fresh act under the same lease for the actual handoff.
    public static JournalWrite AtSend(JournalWrite lease, ActionIntent intent) =>
        lease with { Actor = ReferenceActor.Person, By = Acting(JournalActs.Dispatching, JournalActs.Sending(intent.OperationId, intent.Payload)) };

    public static JournalWrite AsPerson(string act, string? subject = null, TimeProvider? clock = null, string? requestId = null, long? expected = null) =>
        JournalWrite.ByPerson(Acting(act, subject, clock), requestId, expected);

    /// <summary>The person sets the watch of <paramref name="link"/> to a state under a policy.</summary>
    public static JournalAnswer Set(EngineeringJournal journal, PrLink link, string state, string policy, string? why = null, TimeProvider? clock = null) =>
        journal.Watch(link, state, policy, why, AsPerson(JournalActs.Watch, JournalActs.WatchTo(link.Fingerprint, state, policy), clock));

    /// <summary>The run kept under <paramref name="id"/>, as LlamaTree finds it when it starts again.</summary>
    public static async Task<EngineeringCoordinator> ReopenAsync(EngineeringStore store, string id, Func<EngineeringRun, Task>? save = null)
    {
        var (runs, problems) = store.Load();
        Assert.Empty(problems);
        var coordinator = new EngineeringCoordinator(runs.Single(r => r.RunId == id), Scheduler(100), save: save ?? store.SaveAsync);
        Ok(await coordinator.SendAsync(new Restarted()));
        return coordinator;
    }
}
