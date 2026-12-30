using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Platform;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>What reading the journal came to: what it holds, or why that isn't known (<see cref="JournalCode.Newer"/>, <see cref="JournalCode.Damaged"/>) with the reason in words.</summary>
internal sealed record JournalView(JournalState State, string? Problem = null, string? Why = null);

/// <summary>
/// The journal of one project in one profile: which pull requests are watched, what LlamaTree means to do on a host
/// or with a driver, where each reading got to, and what it answered. It is what a restart goes by, so everything
/// here is kept before the thing it is about is done, and found again by an id that was made up before.
/// </summary>
/// <remarks>
/// <para>One file, <c>journal.json</c>, in a folder of its own under the profile's data folder and outside every
/// checkout, with a version of its own (<see cref="Version"/>) that is neither the run format nor the rules number.
/// Every change writes the whole file under another name, flushes it, and gives it the journal's name in one step,
/// keeping the file before it as <c>.bak</c>; a digest of the contents is kept inside, so a file that was cut short
/// or changed by hand is known for what it is.</para>
/// <para>One writer at a time, across windows and processes: every change is made holding <c>journal.lock</c>
/// (<see cref="JournalFiles.Lock"/>), reads the file again, and is refused when the journal is no longer at the
/// revision the caller decided on (<see cref="JournalWrite.Expected"/>), when the lease it acts under is no longer
/// its own (<see cref="JournalWrite.Under"/>), or when its request id was used for something else. Reading takes no
/// lock.</para>
/// <para>A lease is safe by its number, not by any clock: nobody writes under a lease that is not the holder's own
/// with the number it was given out under, and no number is given out twice. Clocks only decide when a lease that
/// nobody renews may be taken: once someone has watched it unchanged for its whole length by the count of time
/// passed, or, for whoever has not watched that long, once the time of day says so. A clock set backwards therefore
/// frees nothing early and holds nothing longer than one length of watching; one set forwards takes nothing from a
/// holder that was seen to renew less than a length ago.</para>
/// <para>What is not kept: credentials, logs, bodies of anything. Ids, digests, states and short words only, each
/// list with a limit.</para>
/// </remarks>
internal sealed class EngineeringJournal
{
    /// <summary>The version of the journal's file. A file with a higher one is read by nobody older and written by nobody older.</summary>
    public const int Version = 1;
    public const string FolderName = "engineering-journal", FileName = "journal.json", LockName = "journal.lock";
    /// <summary>The longest a lease can be asked for: a day.</summary>
    public const int MaxLeaseSeconds = 86400;
    /// <summary>What <see cref="Forget"/> calls a watch.</summary>
    public const string WatchRecord = "watch";

    private readonly string _folder;
    private readonly TimeProvider _time;
    private readonly JournalFiles _files;
    private readonly TimeSpan _lockWait;

    /// <summary>What this window has seen of each lease it asked for and didn't get: the sign of life it watches for, and since when.</summary>
    private readonly Dictionary<string, Watched> _watched = new(StringComparer.Ordinal);

    private sealed class Watched
    {
        public long Epoch, Renewals;
        /// <summary>When it was first seen as it is now, by the count of time passed.</summary>
        public long Since;
        /// <summary>When it was last seen as it was before: it changed after that. Null when it was never seen any other way.</summary>
        public long? Before;
        public long Last;
    }

    /// <param name="dataFolder">The profile's data folder.</param>
    /// <param name="project">The project's key (<see cref="ProjectKey"/>): a name, never a path.</param>
    /// <param name="lockWait">How long a change waits for another window or process to finish its own; five seconds when not said.</param>
    public EngineeringJournal(string dataFolder, string project, TimeProvider? time = null, JournalFiles? files = null, TimeSpan? lockWait = null)
    {
        if (!FactRules.Name(project) || project.Contains("..")) throw new ArgumentException("A project's journal is named by a key, not by a path.", nameof(project));
        _folder = System.IO.Path.Combine(dataFolder, FolderName, project);
        _time = time ?? TimeProvider.System;
        _files = files ?? new JournalFiles();
        _lockWait = lockWait ?? TimeSpan.FromSeconds(5);
    }

    /// <summary>
    /// The key a repository's journal is kept under: the same for one folder however it is spelled (a trailing
    /// separator, a way round through "..", a link, and on Windows the case of its letters), and with nothing of the
    /// path in it.
    /// </summary>
    public static string ProjectKey(string repository)
    {
        var real = OriginPaths.Real(System.IO.Path.GetFullPath(repository));
        real = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(real));
        if (OperatingSystem.IsWindows()) real = real.ToLowerInvariant();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(real)))[..24];
    }

    public string Folder => _folder;
    public string Path => System.IO.Path.Combine(_folder, FileName);
    private string Backup => JsonFile.BackupPath(Path);
    private string Temp => Path + ".tmp";

    // ---------------------------------------------------------------- reading

    private sealed record Loaded(JournalState State, string? Problem, string? Why, bool FromCopy);

    private const string CutShort = "LlamaTree closed, or the journal was damaged, with this noted as under way and its end not kept, so whether it was started isn't known.";

    /// <summary>
    /// What the copy before a journal that can't be read is taken to say. It is one change behind, and which change
    /// isn't known, so nothing in it that the change could have moved is taken as it stands: an action not yet
    /// settled is unknown (read the host; never send), a driver's go not yet ended was interrupted (never started
    /// again), every lease is gone (its holder asks again, under a number never given out before), and the revision
    /// is one no caller has decided on. A repair stays as reserved as it was: its child is looked for by the id
    /// reserved for it before one is made.
    /// </summary>
    private static JournalState Recovered(JournalState copy, string why) => copy with
    {
        Revision = copy.Revision + 2,
        Epoch = copy.Epoch + 1,
        Leases = [],
        Actions = [.. copy.Actions.Select(a => a.Status is DispatchStatus.Prepared or DispatchStatus.Dispatched ? a with { Status = DispatchStatus.Unknown } : a)],
        Invocations = [.. copy.Invocations.Select(i => i.State is InvocationState.Reserved or InvocationState.Started ? i with { State = InvocationState.Interrupted, Why = CutShort } : i)],
        Recovered = Short($"The journal could not be read, and the copy before it (revision {copy.Revision}) was used. What that copy could not know was marked as not known: actions not settled, drivers' goes not ended, and every lease. ({why})"),
    };

    private static string Short(string text) => text.Length <= 1000 ? text : text[..1000] + "…";

    private FactRead<JournalState>? ReadFile(string path)
    {
        var bytes = _files.Read(path);
        if (bytes == null) return null;
        string text;
        try { text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (ArgumentException) { return new FactRead<JournalState>(null, FactProblem.NotJson, "The engineering journal is not text."); }
        return JournalState.Read(text);
    }

    private Loaded Load()
    {
        var main = ReadFile(Path);
        if (main?.Value is { } state) return new Loaded(state, null, null, false);
        if (main?.Problem == FactProblem.Newer) return new Loaded(JournalState.Empty, JournalCode.Newer, main.Why, false);
        var copy = ReadFile(Backup);
        // Neither there: a project nothing was kept for yet.
        if (main == null && copy == null) return new Loaded(JournalState.Empty, null, null, false);
        if (copy?.Problem == FactProblem.Newer) return new Loaded(JournalState.Empty, JournalCode.Newer, copy.Why, false);
        var why = main?.Why ?? "The journal's file is not there, and the copy before it is.";
        if (copy?.Value is { } before) return new Loaded(Recovered(before, why), null, null, true);
        return new Loaded(JournalState.Empty, JournalCode.Damaged,
            $"Neither the engineering journal nor the copy before it can be read, so what was under way isn't known. Nothing is written to it until someone says to start afresh. ({why})", false);
    }

    /// <summary>
    /// What the journal holds now. Takes no lock and writes nothing: a file is replaced whole, so this is the journal
    /// before a change or after it. One that had to be read from the copy before it says so
    /// (<see cref="JournalState.Recovered"/>), and is kept that way by the next change.
    /// </summary>
    public JournalView Read()
    {
        var loaded = Load();
        // A file being replaced this moment can be between its two names for an instant: looked at again before it is called damaged.
        for (var again = 0; again < 5 && (loaded.FromCopy || loaded.Problem == JournalCode.Damaged); again++)
        {
            Thread.Sleep(20);
            loaded = Load();
        }
        return new JournalView(loaded.State, loaded.Problem, loaded.Why);
    }

    // ---------------------------------------------------------------- one change at a time

    /// <summary>What a change came to: another state to keep, nothing to change (it is there already), or a refusal.</summary>
    private readonly record struct Step(JournalState? State, string? Code, string? Message, string? Subject = null, JournalLease? Lease = null);

    private static Step No(string code, string message, string? subject = null) => new(null, code, message, subject);
    private static Step Same(string? subject, JournalLease? lease = null) => new(null, null, null, subject, lease);
    private static Step To(JournalState state, string? subject, JournalLease? lease = null) => new(state, null, null, subject, lease);

    private static JournalAnswer Refuse(string code, string message, long revision = 0, string? subject = null) => new(false, code, message, revision, Subject: subject);

    private static bool Plain(string? text, int max) => text is { Length: > 0 } && text.Length <= max && !text.Any(char.IsControl);

    /// <summary>Whether anything in <paramref name="texts"/> has the shape of a credential.</summary>
    private static bool Secret(params string?[] texts) => texts.Any(t => t != null && RecordRedaction.Tokens(t) != t);

    private static readonly JournalAnswer SensitiveAnswer = Refuse(JournalCode.Sensitive, "Something given has the shape of a credential. None is kept in the journal: name it by an id or a digest.");

    /// <summary>What is wrong with how the change is asked for, before anything is read.</summary>
    private static JournalAnswer? Check(JournalWrite? how)
    {
        if (how == null) return null;
        if (Secret(how.Actor, how.RequestId, how.Under?.Name, how.Under?.Holder)) return SensitiveAnswer;
        if (how.RequestId != null && how.Actor == null) return Refuse(JournalCode.Invalid, "A request id says nothing without who asks: the same id from someone else is another request.");
        if (how.Actor != null && !Plain(how.Actor, JournalState.MaxName) || how.RequestId != null && !Plain(how.RequestId, JournalState.MaxName))
            return Refuse(JournalCode.Invalid, $"Who asks and the request's id are each a name of at most {JournalState.MaxName} characters.");
        return null;
    }

    private IDisposable? TakeLock()
    {
        _files.MakeFolder(_folder);
        var path = System.IO.Path.Combine(_folder, LockName);
        // By time really passed, whatever clock was given: how long another process holds a file is not a test's to say.
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            if (_files.Lock(path) is { } held) return held;
            if (Stopwatch.GetElapsedTime(started) >= _lockWait) return null;
            Thread.Sleep(15);
        }
    }

    private void Save(JournalState state)
    {
        _files.Write(Temp, Encoding.UTF8.GetBytes(state.ToText()));
        _files.Replace(Temp, Path, Backup);
    }

    private void DropTemp()
    {
        try { _files.Delete(Temp); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string? Over(JournalState s) =>
        s.Leases.Count > JournalState.MaxLeases ? $"{JournalState.MaxLeases} leases"
        : s.Watches.Count > JournalState.MaxWatches ? $"{JournalState.MaxWatches} watched pull requests"
        : s.Cursors.Count > JournalState.MaxCursors ? $"{JournalState.MaxCursors} cursors"
        : s.Repairs.Count > JournalState.MaxRepairs ? $"{JournalState.MaxRepairs} repairs"
        : s.Actions.Count > JournalState.MaxActions ? $"{JournalState.MaxActions} actions"
        : s.Invocations.Count > JournalState.MaxInvocations ? $"{JournalState.MaxInvocations} goes of a driver"
        : null;

    /// <summary>
    /// One change: the lock, the journal as it is on disk now, every reason to refuse, then the whole file written in
    /// place of the one before. A failure to write is an answer (<see cref="JournalCode.Denied"/>,
    /// <see cref="JournalCode.NotSaved"/>), after which the caller reads before doing anything again: the file may
    /// have been put in place all the same.
    /// </summary>
    /// <param name="asked">What is asked, for the digest a request id is kept with; null for a change that is never answered a second time as it was the first (leave to send, leave to start).</param>
    private JournalAnswer Change(JournalWrite? how, string what, JsonObject? asked, Func<JournalState, Step> change, bool afresh = false)
    {
        if (Check(how) is { } wrong) return wrong;
        long revision = 0;
        try
        {
            using var held = TakeLock();
            if (held == null) return Refuse(JournalCode.Busy, "Another window or process is changing the journal and has not finished. Nothing was changed; try again.");
            var loaded = Load();
            revision = loaded.State.Revision;
            if (loaded.Problem == JournalCode.Newer) return Refuse(JournalCode.Newer, loaded.Why!);
            if (afresh)
            {
                if (loaded.Problem != JournalCode.Damaged) return Refuse(JournalCode.WrongState, "The journal can be read. Starting afresh is for one that can't be, and would forget what this one holds.", revision);
                foreach (var file in new[] { Path, Backup })
                    if (File.Exists(file) && JsonFile.Quarantine(file) == null) return Refuse(JournalCode.NotSaved, "The damaged journal could not be set aside, so it was left where it is and nothing was started.");
            }
            else if (loaded.Problem != null) return Refuse(loaded.Problem, loaded.Why!);
            var state = loaded.State;
            if (loaded.FromCopy)
            {
                // Kept before anything else is decided on it, with the file that couldn't be read beside it and not thrown away.
                if (File.Exists(Path) && JsonFile.Quarantine(Path) == null) return Refuse(JournalCode.NotSaved, "The journal that could not be read could not be set aside, so nothing was changed.", revision);
                Save(state);
            }

            var body = asked == null || how?.RequestId == null ? null : Canonical.Digest("journal." + what, asked);
            if (body != null && state.Receipts.LastOrDefault(r => r.Actor == how!.Actor && r.RequestId == how.RequestId) is { } answered)
                return answered.Body == body
                    ? new JournalAnswer(true, null, null, answered.Revision, Replayed: true, Subject: answered.Subject)
                    : Refuse(JournalCode.RequestReused, "That request id was used before for something else. Nothing was changed.", revision);
            if (how?.Under is { } under && (state.Lease(under.Name) is not { } lease || lease.Holder != under.Holder || lease.Epoch != under.Epoch))
                return Refuse(JournalCode.LeaseLost, $"The lease \"{under.Name}\" is no longer this holder's: it ran out and was taken, or was given back. Nothing was changed under it.", revision);
            if (how?.Expected is { } expected && expected != revision)
                return Refuse(JournalCode.StaleRevision, $"The journal is at revision {revision}, not {expected}: it changed since it was read. Read it again and decide again.", revision);

            var step = change(state);
            if (step.Code != null) return Refuse(step.Code, step.Message!, revision, step.Subject);
            if (step.State == null) return new JournalAnswer(true, null, null, revision, Replayed: true, Subject: step.Subject, Lease: step.Lease);

            var next = step.State with { Revision = afresh ? step.State.Revision : revision + 1 };
            if (body != null)
            {
                var receipts = next.Receipts.Append(new JournalReceipt(how!.Actor!, how.RequestId!, body, step.Subject, next.Revision)).ToList();
                next = next with { Receipts = [.. receipts.Skip(Math.Max(0, receipts.Count - JournalState.MaxReceipts))] };
            }
            if (Over(next) is { } over) return Refuse(JournalCode.Full, $"The journal holds at most {over}. Forget what is settled before more is kept.", revision);
            if (Encoding.UTF8.GetByteCount(next.ToText()) > FactObject.MaxBytes) return Refuse(JournalCode.Full, "The journal is as large as it may be. Forget what is settled before more is kept.", revision);
            Save(next);
            return new JournalAnswer(true, null, null, next.Revision, Subject: step.Subject, Lease: step.Lease);
        }
        catch (UnauthorizedAccessException ex)
        {
            DropTemp();
            return Refuse(JournalCode.Denied, $"Writing the journal was denied, so nothing was changed: {ex.Message}", revision);
        }
        catch (IOException ex)
        {
            DropTemp();
            return Refuse(JournalCode.NotSaved, $"The journal could not be written: {ex.Message} Read it before doing anything again: the change may have been kept all the same.", revision);
        }
    }

    // ---------------------------------------------------------------- leases

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>Whether <paramref name="lease"/> may be taken from its holder now, going by what this window has seen of it.</summary>
    private bool RanOut(LeaseEntry lease)
    {
        var (now, ttl) = (_time.GetTimestamp(), TimeSpan.FromSeconds(lease.TtlSeconds));
        lock (_watched)
        {
            _watched.TryGetValue(lease.Name, out var seen);
            if (seen == null || seen.Epoch != lease.Epoch || seen.Renewals != lease.Renewals)
                _watched[lease.Name] = seen = new Watched { Epoch = lease.Epoch, Renewals = lease.Renewals, Since = now, Before = seen?.Last };
            seen.Last = now;
            // Watched for its whole length with no sign of life: free, whatever the time of day says.
            if (_time.GetElapsedTime(seen.Since, now) >= ttl) return true;
            // Seen to change less than a length ago: alive, whatever the time of day says.
            if (seen.Before is { } before && _time.GetElapsedTime(before, now) < ttl) return false;
        }
        // Not watched that long: the time of day its holder wrote is all there is. One that lies in the future (a clock set back) frees nothing.
        return Now - lease.RenewedAt >= ttl;
    }

    /// <summary>
    /// Takes the lease called <paramref name="name"/> for <paramref name="holder"/>, when nobody holds it or whoever
    /// did stopped renewing it for its whole length. What comes back (<see cref="JournalAnswer.Lease"/>) is what the
    /// holder acts under; a holder's name is its own for one process and one start of it.
    /// </summary>
    public JournalAnswer Acquire(string name, string holder, TimeSpan ttl)
    {
        if (Secret(name, holder)) return SensitiveAnswer;
        if (!Plain(name, JournalState.MaxName) || !Plain(holder, JournalState.MaxName)) return Refuse(JournalCode.Invalid, $"A lease and its holder are each named in at most {JournalState.MaxName} characters on one line.");
        if (ttl < TimeSpan.FromSeconds(1) || ttl > TimeSpan.FromSeconds(MaxLeaseSeconds)) return Refuse(JournalCode.Invalid, "A lease lasts from a second to a day.");
        return Change(null, "acquire", null, state =>
        {
            if (state.Lease(name) is { } held && !RanOut(held)) return No(JournalCode.LeaseHeld, $"{held.Holder} holds \"{name}\" and has not stopped renewing it.", name);
            var epoch = state.Epoch + 1;
            var entry = new LeaseEntry(name, holder, epoch, 0, Now, (int)Math.Ceiling(ttl.TotalSeconds));
            return To(state with { Epoch = epoch, Leases = [.. state.Leases.Where(l => l.Name != name), entry] }, name, new JournalLease(name, holder, epoch));
        });
    }

    /// <summary>Says the holder is alive. Refused (<see cref="JournalCode.LeaseLost"/>) when the lease is no longer its own.</summary>
    public JournalAnswer Renew(JournalLease lease) => Change(new JournalWrite(Under: lease), "renew", null, state =>
    {
        var kept = state.Lease(lease.Name)!;
        return To(state with { Leases = [.. state.Leases.Where(l => l.Name != lease.Name), kept with { Renewals = kept.Renewals + 1, RenewedAt = Now }] }, lease.Name, lease);
    });

    /// <summary>Gives the lease back. Refused (<see cref="JournalCode.LeaseLost"/>) when it is no longer the caller's: nobody gives back someone else's.</summary>
    public JournalAnswer Release(JournalLease lease) => Change(new JournalWrite(Under: lease), "release", null,
        state => To(state with { Leases = [.. state.Leases.Where(l => l.Name != lease.Name)] }, lease.Name));

    // ---------------------------------------------------------------- watches and cursors

    /// <summary>Keeps whether a linked pull request is read (<see cref="WatchState"/>) and how much may be done about it (<see cref="PrPolicy"/>). Paused and stopped say why.</summary>
    public JournalAnswer Watch(PrLink link, string state, string policy, string? why = null, JournalWrite? how = null)
    {
        if (Secret(why)) return SensitiveAnswer;
        if (link.Problem is { } problem) return Refuse(JournalCode.Invalid, problem);
        if (!WatchState.All.Contains(state) || !PrPolicy.All.Contains(policy)) return Refuse(JournalCode.Invalid, "A watch is watching, paused or stopped, under one of the policies there are.");
        if (state == WatchState.Watching != (why == null) || why != null && (!FactRules.Words(why) || why.Length > JournalState.MaxValue))
            return Refuse(JournalCode.Invalid, "Why a pull request is paused or stopped is said in a few words, exactly when it is.");
        var entry = new WatchEntry(link, state, policy, why);
        var key = link.Fingerprint;
        return Change(how, "watch", new JsonObject { ["link"] = key, ["state"] = state, ["policy"] = policy, ["why"] = why }, s =>
            s.Watch(key) is { } kept && kept.State == state && kept.Policy == policy && kept.Why == why
                ? Same(key)
                : To(s with { Watches = [.. s.Watches.Where(w => w.Link.Fingerprint != key), entry] }, key));
    }

    /// <summary>
    /// Keeps where a reading got to: the host's own opaque value, with the number of the reading it came from. One
    /// that arrives after a later one is refused (<see cref="JournalCode.Late"/>), so an answer that was slow never
    /// puts an older state back.
    /// </summary>
    public JournalAnswer Cursor(string name, long sequence, string value, JournalWrite? how = null)
    {
        if (Secret(name, value)) return SensitiveAnswer;
        if (!Plain(name, JournalState.MaxName) || !Plain(value, JournalState.MaxValue) || sequence < 0)
            return Refuse(JournalCode.Invalid, $"A cursor has a name of at most {JournalState.MaxName} characters, a number that is not negative and a value of at most {JournalState.MaxValue} characters on one line.");
        return Change(how, "cursor", new JsonObject { ["name"] = name, ["sequence"] = sequence, ["value"] = value }, s =>
        {
            if (s.Cursor(name) is { } kept)
            {
                if (kept.Sequence == sequence && kept.Value == value) return Same(name);
                if (kept.Sequence >= sequence) return No(JournalCode.Late, $"What is kept for \"{name}\" is from reading {kept.Sequence}; this is from reading {sequence}, which is not after it.", name);
            }
            return To(s with { Cursors = [.. s.Cursors.Where(c => c.Name != name), new CursorEntry(name, sequence, value)] }, name);
        });
    }

    // ---------------------------------------------------------------- repairs

    private static bool Outstanding(RepairIntent r) => r.Outcome is RepairOutcome.Reserved or RepairOutcome.Started;

    private static bool Overlap(RepairIntent a, RepairIntent b)
    {
        static bool Within(string x, string y) => x == y || x.StartsWith(y + "/", StringComparison.Ordinal);
        if (a.Feedback.Any(f => b.Feedback.Any(g => g.Kind == f.Kind && g.Id == f.Id))) return true;
        return a.Scope.Any(p => b.Scope.Any(q => Within(p.TrimEnd('/'), q.TrimEnd('/')) || Within(q.TrimEnd('/'), p.TrimEnd('/'))));
    }

    /// <summary>
    /// Reserves a repair, with the id its child run will have, before that run is made. The same thing asked for
    /// again (<see cref="RepairIntent.Request"/>), under whatever ids of its own, is the reservation that is kept:
    /// the answer names it (<see cref="JournalAnswer.Subject"/>), and its child is the only one. No child and no
    /// reservation belongs to two repairs, and a repair that overlaps one still outstanding for the same head waits
    /// for it (<see cref="JournalCode.Outstanding"/>).
    /// </summary>
    public JournalAnswer Reserve(RepairIntent intent, JournalWrite? how = null)
    {
        if (intent.Problem is { } problem) return Refuse(JournalCode.Invalid, problem);
        if (intent.Outcome != RepairOutcome.Reserved) return Refuse(JournalCode.Invalid, "A repair is reserved before it is anything else.");
        if (Secret(intent.ToJson().ToJsonString())) return SensitiveAnswer;
        return Change(how, "reserve", new JsonObject { ["intent"] = intent.Fingerprint }, s =>
        {
            if (s.Repair(intent.IntentId) is { } kept)
                return kept.Request == intent.Request && kept.ChildRunId == intent.ChildRunId
                    ? Same(kept.IntentId)
                    : No(JournalCode.Conflict, $"The intent {intent.IntentId} is kept already, for something else.", kept.IntentId);
            if (s.Repairs.FirstOrDefault(r => r.Request == intent.Request) is { } same) return Same(same.IntentId);
            if (s.Repairs.FirstOrDefault(r => r.ChildRunId == intent.ChildRunId || r.Reservations.Intersect(intent.Reservations).Any()) is { } taken)
                return No(JournalCode.Conflict, $"The child run or a reservation named for it belongs to the repair {taken.IntentId} already: one child, one repair.", taken.IntentId);
            if (s.Repairs.FirstOrDefault(r => Outstanding(r) && r.Link == intent.Link && r.Head == intent.Head && Overlap(r, intent)) is { } first)
                return No(JournalCode.Outstanding, $"The repair {first.IntentId} for the same head is still outstanding and overlaps this one. This one waits for it.", first.IntentId);
            return To(s with { Repairs = [.. s.Repairs, intent] }, intent.IntentId);
        });
    }

    /// <summary>Where a repair stands goes forwards only: reserved, started, then one end. Said again as it stands, nothing changes.</summary>
    public JournalAnswer Repair(string intentId, string outcome, string? superseded = null, JournalWrite? how = null)
    {
        if (Secret(superseded)) return SensitiveAnswer;
        if (!RepairOutcome.All.Contains(outcome)) return Refuse(JournalCode.Invalid, "That is not somewhere a repair stands.");
        return Change(how, "repair", new JsonObject { ["intent"] = intentId, ["outcome"] = outcome, ["superseded"] = superseded }, s =>
        {
            if (s.Repair(intentId) is not { } kept) return No(JournalCode.Unknown, "No repair is kept under that id.");
            if (kept.Outcome == outcome) return Same(intentId);
            var forwards = kept.Outcome switch
            {
                RepairOutcome.Reserved => outcome is RepairOutcome.Started or RepairOutcome.Superseded or RepairOutcome.Stopped,
                RepairOutcome.Started => outcome is RepairOutcome.Repaired or RepairOutcome.Unresolved or RepairOutcome.Superseded or RepairOutcome.Stopped,
                _ => false,
            };
            if (!forwards) return No(JournalCode.WrongState, $"The repair is {kept.Outcome}: it doesn't go from there to {outcome}.", intentId);
            var next = kept with { Outcome = outcome, Superseded = outcome == RepairOutcome.Superseded ? superseded : null };
            if (next.Problem is { } problem || outcome != RepairOutcome.Superseded && superseded != null) return No(JournalCode.Invalid, next.Problem ?? "What superseded it is said only when it was superseded.", intentId);
            return To(s with { Repairs = [.. s.Repairs.Select(r => r.IntentId == intentId ? next : r)] }, intentId);
        });
    }

    // ---------------------------------------------------------------- actions on a host

    private static JournalState With(JournalState s, ActionIntent next) => s with { Actions = [.. s.Actions.Select(a => a.OperationId == next.OperationId ? next : a)] };

    /// <summary>
    /// Keeps an action before anything of it is done. Kept again with the same contents it is the one that is kept,
    /// wherever that stands by now (look at it: <see cref="JournalNext.Of"/>); the same id with other contents is
    /// refused.
    /// </summary>
    public JournalAnswer Prepare(ActionIntent intent, JournalWrite? how = null)
    {
        if (intent.Problem is { } problem) return Refuse(JournalCode.Invalid, problem);
        if (intent.Status != DispatchStatus.Prepared) return Refuse(JournalCode.Invalid, "An action is kept before it is sent, and as nothing else.");
        if (Secret(intent.ToJson().ToJsonString())) return SensitiveAnswer;
        return Change(how, "prepare", new JsonObject { ["operation"] = intent.OperationId, ["payload"] = intent.Payload }, s =>
            s.Action(intent.OperationId) is { } kept
                ? kept.Payload == intent.Payload ? Same(kept.OperationId) : No(JournalCode.Conflict, $"The operation {intent.OperationId} is kept already, for something else. The same id is never taken for another action.", kept.OperationId)
                : To(s with { Actions = [.. s.Actions, intent] }, intent.OperationId));
    }

    /// <summary>
    /// Notes that the action is being sent, before it is. The one answer "yes" this ever gives for an action is the
    /// only leave there is to send it: asked again by anyone, with any request id, the answer is
    /// <see cref="JournalCode.WrongState"/>, and what is done then is to read the host.
    /// </summary>
    public JournalAnswer Dispatching(string operationId, JournalWrite? how = null) => Change(how, "dispatching", null, s =>
        s.Action(operationId) is not { } kept ? No(JournalCode.Unknown, "No action is kept under that id: nothing is sent that wasn't kept first.")
        : kept.Status != DispatchStatus.Prepared ? No(JournalCode.WrongState, $"The action is {kept.Status}, not kept and unsent. It is not sent on this: read the host for what became of it.", operationId)
        : To(With(s, kept with { Status = DispatchStatus.Dispatched }), operationId));

    /// <summary>
    /// Says what became of an action. Confirmed only with what was read back from the host, which for a push is the
    /// very ref at the very commit; unknown when the host doesn't say, which can still be confirmed later and is
    /// never a reason to send. An action never sent can only be superseded or denied.
    /// </summary>
    public JournalAnswer Settle(string operationId, string status, RemoteReceipt? receipt = null, JournalWrite? how = null, string? token = null, string? hostAnswer = null)
    {
        if (!DispatchStatus.All.Contains(status)) return Refuse(JournalCode.Invalid, "That is not somewhere an action stands.");
        if (receipt != null && Secret(receipt.Name, receipt.Value)) return SensitiveAnswer;
        var asked = new JsonObject { ["operation"] = operationId, ["status"] = status, ["receipt"] = receipt == null ? null : new JsonObject { ["what"] = receipt.What, ["name"] = receipt.Name, ["value"] = receipt.Value } };
        return Change(how, "settle", asked, s =>
        {
            if (s.Action(operationId) is not { } kept) return No(JournalCode.Unknown, "No action is kept under that id.");
            if (kept.Status == status && (status != DispatchStatus.Confirmed || receipt != null && (receipt.What, receipt.Name, receipt.Value) == (kept.Receipt!.What, kept.Receipt.Name, kept.Receipt.Value)))
                return status is DispatchStatus.Prepared or DispatchStatus.Dispatched ? No(JournalCode.WrongState, $"The action is {kept.Status} already; that is not what became of it.", operationId) : Same(operationId);
            var allowed = kept.Status switch
            {
                DispatchStatus.Prepared => status is DispatchStatus.Superseded or DispatchStatus.Denied,
                DispatchStatus.Dispatched or DispatchStatus.Unknown => status is DispatchStatus.Confirmed or DispatchStatus.Unknown or DispatchStatus.Failed or DispatchStatus.Denied,
                _ => false,
            };
            if (!allowed) return No(JournalCode.WrongState, $"The action is {kept.Status}: it doesn't go from there to {status}.", operationId);
            if (status == DispatchStatus.Confirmed != (receipt != null)) return No(JournalCode.Invalid, "An action is confirmed by what was read back from the host, and by nothing else; nothing read back is kept with any other end.", operationId);
            if (receipt != null && kept.Operation == ActionOperation.Push && (receipt.What, receipt.Name, receipt.Value) != (RemoteWhat.Ref, kept.Destination.Ref, kept.Commit))
                return No(JournalCode.Invalid, "A push is confirmed by the ref it went to being at the commit it was of.", operationId);
            var next = kept with { Status = status, Receipt = receipt };
            return next.Problem is { } problem ? No(JournalCode.Invalid, problem, operationId) : To(With(s, next), operationId);
        });
    }

    // ---------------------------------------------------------------- goes of a driver

    private static JournalState With(JournalState s, AppInvocation next) => s with { Invocations = [.. s.Invocations.Select(i => i.Reservation == next.Reservation ? next : i)] };

    /// <summary>
    /// Reserves one go of a driver, with the id the go will have, before it is started. The same need asked for
    /// again (<see cref="AppInvocation.Need"/>), under whatever ids of its own, is the reservation that is kept: the
    /// answer names it, and where it stands says what is next.
    /// </summary>
    public JournalAnswer ReserveInvocation(AppInvocation invocation, JournalWrite? how = null)
    {
        if (invocation.Problem is { } problem) return Refuse(JournalCode.Invalid, problem);
        if (invocation.State != InvocationState.Reserved) return Refuse(JournalCode.Invalid, "A go is reserved before it is anything else.");
        if (Secret(invocation.ToJson().ToJsonString())) return SensitiveAnswer;
        return Change(how, "reserveInvocation", new JsonObject { ["reservation"] = invocation.Reservation, ["invocation"] = invocation.InvocationId, ["need"] = invocation.Need }, s =>
        {
            if (s.Invocation(invocation.Reservation) is { } kept)
                return kept.Need == invocation.Need && kept.InvocationId == invocation.InvocationId
                    ? Same(kept.Reservation)
                    : No(JournalCode.Conflict, $"The reservation {invocation.Reservation} is kept already, for something else.", kept.Reservation);
            if (s.Invocations.FirstOrDefault(i => i.Need == invocation.Need) is { } same) return Same(same.Reservation);
            if (s.Invocations.FirstOrDefault(i => i.InvocationId == invocation.InvocationId) is { } taken)
                return No(JournalCode.Conflict, $"The go's id belongs to the reservation {taken.Reservation} already: one reservation, one go.", taken.Reservation);
            return To(s with { Invocations = [.. s.Invocations, invocation] }, invocation.Reservation);
        });
    }

    /// <summary>
    /// Notes that the go is being started, before it is. The one answer "yes" this ever gives for a reservation is
    /// the only leave there is to start its driver: asked again by anyone, the answer is <see cref="JournalCode.WrongState"/>.
    /// </summary>
    public JournalAnswer BeginInvocation(string reservation, JournalWrite? how = null) => Change(how, "beginInvocation", null, s =>
        s.Invocation(reservation) is not { } kept ? No(JournalCode.Unknown, "No go is reserved under that id: nothing is started that wasn't reserved first.")
        : kept.State != InvocationState.Reserved ? No(JournalCode.WrongState, $"The go is {kept.State}, not reserved and unstarted. It is not started on this.", reservation)
        : To(With(s, kept with { State = InvocationState.Started }), reservation));

    /// <summary>
    /// Says how a go ended: finished, naming its evidence by id and fingerprint (the evidence itself is kept where
    /// evidence is kept), or interrupted, saying why. A go that was never started can only be interrupted.
    /// </summary>
    public JournalAnswer EndInvocation(string reservation, string state, string? evidenceId = null, string? evidence = null, string? why = null, JournalWrite? how = null)
    {
        if (Secret(evidenceId, why)) return SensitiveAnswer;
        if (state is not (InvocationState.Finished or InvocationState.Interrupted)) return Refuse(JournalCode.Invalid, "A go ends finished or interrupted.");
        return Change(how, "endInvocation", new JsonObject { ["reservation"] = reservation, ["state"] = state, ["evidenceId"] = evidenceId, ["evidence"] = evidence }, s =>
        {
            if (s.Invocation(reservation) is not { } kept) return No(JournalCode.Unknown, "No go is reserved under that id.");
            if (kept.State == state && (state == InvocationState.Interrupted || (kept.EvidenceId, kept.Evidence) == (evidenceId, evidence))) return Same(reservation);
            var allowed = kept.State == InvocationState.Started || kept.State == InvocationState.Reserved && state == InvocationState.Interrupted;
            if (!allowed) return No(JournalCode.WrongState, $"The go is {kept.State}: it doesn't go from there to {state}.", reservation);
            var next = kept with { State = state, EvidenceId = evidenceId, Evidence = evidence, Why = why };
            return next.Problem is { } problem ? No(JournalCode.Invalid, problem, reservation) : To(With(s, next), reservation);
        });
    }

    private static readonly JournalAnswer NotYet = Refuse(JournalCode.Invalid, "Not written yet.");
    public JournalAnswer BeginRepair(string intentId, JournalLease under) => NotYet;
    public JournalAnswer RepairChildSeen(string intentId, JournalLease under) => NotYet;
    public JournalAnswer Reconcile(IEnumerable<ChildRef> linked, JournalWrite? how = null) => NotYet;
    public JournalAnswer Acknowledge(JournalWrite how) => NotYet;

    // ---------------------------------------------------------------- forgetting, and starting afresh

    /// <summary>
    /// Drops something that is settled (an action with nothing left to do, a repair that ended, a go that ended, a
    /// watch that stopped), to keep the journal within its limits. What is not settled is never dropped: forgetting
    /// it would let it be done again.
    /// </summary>
    /// <param name="kind"><see cref="ActionIntent.Record"/>, <see cref="RepairIntent.Record"/>, <see cref="AppInvocation.Record"/> or <see cref="WatchRecord"/>.</param>
    public JournalAnswer Forget(string kind, string id, JournalWrite? how = null)
    {
        if (kind is not (ActionIntent.Record or RepairIntent.Record or AppInvocation.Record or WatchRecord)) return Refuse(JournalCode.Invalid, "That is not a kind of thing the journal keeps and can forget.");
        return Change(how, "forget", new JsonObject { ["kind"] = kind, ["id"] = id }, s =>
        {
            bool? settled = kind switch
            {
                ActionIntent.Record => s.Action(id) is { } a ? JournalNext.Of(a) == JournalNext.Nothing : null,
                RepairIntent.Record => s.Repair(id) is { } r ? !Outstanding(r) : null,
                AppInvocation.Record => s.Invocation(id) is { } i ? i.State is InvocationState.Finished or InvocationState.Interrupted : null,
                _ => s.Watch(id) is { } w ? w.State == WatchState.Stopped : null,
            };
            if (settled == null) return No(JournalCode.Unknown, "Nothing of that kind is kept under that id.");
            if (settled == false) return No(JournalCode.WrongState, "It is not settled. Only what has nothing left to be done about it is forgotten.", id);
            return To(kind switch
            {
                ActionIntent.Record => s with { Actions = [.. s.Actions.Where(a => a.OperationId != id)] },
                RepairIntent.Record => s with { Repairs = [.. s.Repairs.Where(r => r.IntentId != id)] },
                AppInvocation.Record => s with { Invocations = [.. s.Invocations.Where(i => i.Reservation != id)] },
                _ => s with { Watches = [.. s.Watches.Where(w => w.Link.Fingerprint != id)] },
            }, id);
        });
    }

    /// <summary>
    /// For a journal neither copy of which can be read, on a person's word: both files are kept under other names,
    /// and an empty journal is started that says what happened. Its revision and the number its leases start from
    /// are taken from the time of day, so that nothing decided on, or held under, the journal that was lost is ever
    /// taken for something in this one. Refused for a journal that can be read, and for one a newer LlamaTree wrote.
    /// </summary>
    public JournalAnswer StartAfresh(string why)
    {
        if (Secret(why)) return SensitiveAnswer;
        if (!FactRules.Words(why) || why.Length > 500) return Refuse(JournalCode.Invalid, "Why the journal is started afresh is said in a few words.");
        var from = Math.Max(Now.Ticks, 1);
        return Change(null, "afresh", null, _ => To(JournalState.Empty with
        {
            Revision = from, Epoch = from,
            Recovered = $"The journal was started afresh: neither it nor the copy before it could be read, and both were set aside. What had been sent or started before isn't known here. Said why: {why}",
        }, null), afresh: true);
    }
}
