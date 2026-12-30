using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Platform;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>
/// What reading the journal came to: what it holds, or why that isn't known (<see cref="JournalCode.Newer"/>,
/// <see cref="JournalCode.Damaged"/>, or <see cref="JournalCode.Busy"/> for "it could not be read just now: ask
/// again") with the reason in words. With a problem, <see cref="State"/> is empty and says nothing.
/// </summary>
internal sealed record JournalView(JournalState State, string? Problem = null, string? Why = null);

/// <summary>
/// Which repository a journal would be of can't be told for certain now (<see cref="JournalCode.Unavailable"/>):
/// there is no journal to go by, and none is made under another name. The message says what couldn't be told.
/// </summary>
internal sealed class JournalUnavailableException(string why) : IOException(why)
{
    public string Code => JournalCode.Unavailable;
}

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
/// lock, and decides nothing: when what it finds looks like a loss (the file behind its copy, or not to be read),
/// it asks again holding the lock, and when it can't have the lock it says the journal couldn't be read just now.
/// Only a load under the lock ever finds that the journal has to be recovered.</para>
/// <para>Every call here works on the caller's thread and can keep it: up to the wait for the lock (five seconds
/// unless said otherwise) and then up to <see cref="JournalFiles.Wait"/> in all for files that are open elsewhere,
/// however many files the change touches. It is not to be called on a thread that draws a window: there,
/// <see cref="OffThread"/> does the same on another thread and gives a task to wait for.</para>
/// <para>A lease is safe by its number, not by any clock: nobody writes under a lease that is not the holder's own
/// with the number it was given out under, and no number is given out twice. Clocks only decide when a lease that
/// nobody renews may be taken: once someone has watched it unchanged for its whole length by the count of time
/// passed, or, for whoever has not watched that long, once the time of day says so. A clock set backwards therefore
/// frees nothing early and holds nothing longer than one length of watching; one set forwards takes nothing from a
/// holder that was seen to renew less than a length ago.</para>
/// <para>What is not kept: credentials, logs, bodies of anything. Ids, digests, states and short words only, each
/// list with a limit. What is given is looked at for the shape of a credential and refused when it has one
/// (<see cref="JournalSecrets"/>); that is a guard against mistakes and not a guarantee, so callers give words of
/// their own and never what a host or a program answered.</para>
/// <para>Nothing that ordinary use fills is kept for ever without a way out. What is remembered of a run's forgotten
/// goes is dropped with the run (<see cref="ForgetRun"/>); what is remembered of forgotten actions and repairs,
/// which guard things done outside LlamaTree, is small and kept, and when even that is full the person can clear it,
/// on the record and told what is given up (<see cref="ClearForgotten"/>).</para>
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
    /// <summary>The most cursors removed in one change (<see cref="DropCursors"/>).</summary>
    public const int MaxDropped = 100;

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
    public EngineeringJournal(string dataFolder, string project, TimeProvider? time = null, JournalFiles? files = null, TimeSpan? lockWait = null, string? seenFolder = null)
    {
        _ = seenFolder;   // a shape only as yet (third review)
        if (!FactRules.Name(project) || project.Contains("..")) throw new ArgumentException("A project's journal is named by a key, not by a path.", nameof(project));
        _folder = System.IO.Path.Combine(dataFolder, FolderName, project);
        _time = time ?? TimeProvider.System;
        _files = files ?? new JournalFiles();
        _lockWait = lockWait ?? TimeSpan.FromSeconds(5);
    }

    /// <summary>
    /// The key a repository's journal is kept under: the same for one folder however it is spelled (a trailing
    /// separator, a way round through "..", a link or junction, a substituted or mapped drive, a short name, and on
    /// Windows the case of its letters), and with nothing of the path in it.
    /// </summary>
    /// <remarks>
    /// The key is of the repository, not of the folder: of the folder Git keeps the repository in, which every
    /// worktree of one repository shares, by its final name (<see cref="JournalPaths"/>). So a folder inside a
    /// checkout, and every worktree of the repository, come to one journal. That is meant: they share their remotes
    /// and their pull requests, and "one watcher", "one child for a failure" and "sent once" are promises about a
    /// pull request, which two journals could each keep and together break. A folder in no checkout is keyed by its
    /// own final name. (<see cref="EngineeringRun.RepoIdentity"/> is the path the run was started in, as given: it is
    /// what to pass here, and is not itself the same for two spellings or two worktrees.)
    /// <para>The key is given only when the repository's identity can be told for certain
    /// (<see cref="JournalPaths.Identity"/>). A folder that isn't there or can't be reached, or Git files that can't
    /// be read or lead nowhere, would otherwise come to another key, and so to a second journal for the same
    /// repository that is empty and knows of nothing sent or started. Then there is no journal: the caller is told
    /// (<see cref="JournalCode.Unavailable"/>), does nothing that needs one, and asks again later.</para>
    /// </remarks>
    /// <exception cref="JournalUnavailableException">The repository's identity can't be told now.</exception>
    public static string ProjectKey(string repository)
    {
        if (JournalPaths.Identity(repository, out var why) is not { } identity)
            throw new JournalUnavailableException($"{why} So which journal is this repository's can't be told, and there is none to go by until it can: none is made under another name.");
        if (OperatingSystem.IsWindows()) identity = identity.ToLowerInvariant();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..24];
    }

    /// <summary>A shape only as yet (third review): the main checkout is not gone by.</summary>
    public static string ProjectKey(string repository, string mainCheckout) => ProjectKey(repository);

    /// <summary><see cref="ProjectKey"/> as an answer: false, with why in words, when there is no journal to go by now (<see cref="JournalCode.Unavailable"/>).</summary>
    public static bool TryProjectKey(string repository, out string? key, out string? why)
    {
        try
        {
            (key, why) = (ProjectKey(repository), null);
            return true;
        }
        catch (JournalUnavailableException ex)
        {
            (key, why) = (null, ex.Message);
            return false;
        }
    }

    /// <summary>
    /// <paramref name="work"/> done with this journal on another thread. For a caller on a thread that must not be
    /// kept (one that draws a window): a change can wait seconds for the lock and for files that are open elsewhere.
    /// </summary>
    public Task<T> OffThread<T>(Func<EngineeringJournal, T> work) => Task.Run(() => work(this));

    public string Folder => _folder;
    public string Path => System.IO.Path.Combine(_folder, FileName);
    private string Backup => JsonFile.BackupPath(Path);
    /// <summary>A name of its own for each save's new file, so that no writer ever writes, or removes, another's.</summary>
    private string NewTemp() => Path + "." + Guid.NewGuid().ToString("N") + ".tmp";

    // ---------------------------------------------------------------- reading

    private sealed record Loaded(JournalState State, string? Problem, string? Why, bool FromCopy);

    private const string HeldBack = "The journal was brought back from the copy before it, which may not know that this was paused, stopped or allowed less since. It is held until the person sets it going again.";

    private const string CutShort = "LlamaTree closed, or the journal was damaged, with this noted as under way and its end not kept, so whether it was started isn't known.";

    /// <summary>
    /// What the copy before a journal that can't be read is taken to say. It is one change behind, and which change
    /// isn't known, so nothing in it that the change could have moved is taken as it stands: an action not yet
    /// settled is unknown (read the host; never send), a driver's go not yet ended was interrupted (never started
    /// again), and the revision is one no caller has decided on. A lease is as the copy has it: its holder may well
    /// be alive, so it is that holder's until it runs out or is given back, and nobody is given it meanwhile (had
    /// the lost change given it to another, that other's number is not the one kept, and no number is given out
    /// twice: the one kept is passed over). A repair stays as reserved or started as it was, and the lost change
    /// may have been the person stopping it: so nothing is begun (no repair's child, no driver's go, no sending)
    /// until the runs were asked what they hold (<see cref="Reconcile"/>, which also takes a repair's end from the
    /// run that holds it) and the person has seen that the journal was recovered (<see cref="Acknowledge"/>). Every
    /// watch is held until the person sets it going again, and nothing is reserved until the runs were asked.
    /// </summary>
    private static JournalState Recovered(JournalState copy, string why) => copy with
    {
        Revision = copy.Revision + 2,
        Epoch = copy.Epoch + 1,
        // The lost change may have been the person pausing or stopping a watch, or allowing it less: none goes on by itself.
        Watches = [.. copy.Watches.Select(w => w.State is WatchState.Watching or WatchState.Paused ? w with { State = WatchState.Held, Why = HeldBack } : w)],
        // It may have been a repair being reserved, which a run then holds and this copy has never heard of: none is reserved until the runs were asked.
        Unreconciled = true,
        Actions = [.. copy.Actions.Select(a => a.Status is DispatchStatus.Prepared or DispatchStatus.Dispatched ? a with { Status = DispatchStatus.Unknown } : a)],
        Invocations = [.. copy.Invocations.Select(i => i.State is InvocationState.Reserved or InvocationState.Started ? i with { State = InvocationState.Interrupted, Why = CutShort } : i)],
        Recovered = Short($"The journal could not be read, and the copy before it (revision {copy.Revision}) was used. What that copy could not know was marked as not known: actions not settled and drivers' goes not ended. Nothing begins until the runs were asked what they hold and this was seen by the person. ({why})"),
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
        if (main?.Problem == FactProblem.Newer) return new Loaded(JournalState.Empty, JournalCode.Newer, main.Why, false);
        var copy = ReadFile(Backup);
        if (main?.Value is { } state)
        {
            // The copy is the journal as it was before the last change, so it is never ahead of the file. A whole
            // file that is behind its copy was put back from an earlier time (a restore, a sync): what it says was
            // kept and unsent may have been sent since. It is not gone on from; the copy is, as after any loss.
            if (copy?.Value is { } ahead && ahead.Revision > state.Revision)
                return new Loaded(Recovered(ahead, $"The journal's file is older (revision {state.Revision}) than the copy before it (revision {ahead.Revision}): it was put back from an earlier time."), null, null, true);
            if (copy?.Value is { } beside && beside.Revision == state.Revision && beside.ToText() != state.ToText())
                return new Loaded(Recovered(state, $"The journal's file and the copy before it are both revision {state.Revision} and say different things."), null, null, true);
            return new Loaded(state, null, null, false);
        }
        // Neither there: a project nothing was kept for yet.
        if (main == null && copy == null) return new Loaded(JournalState.Empty, null, null, false);
        if (copy?.Problem == FactProblem.Newer) return new Loaded(JournalState.Empty, JournalCode.Newer, copy.Why, false);
        // A replace that moved the file to the copy's name and could neither finish nor move it back left a note of
        // that: the copy is then the journal as it stands, whole and current, and reading it is no recovery.
        if (main == null && copy?.Value is { } moved && File.Exists(Path + JournalFiles.MovedName)) return new Loaded(moved, null, null, false);
        var why = main?.Why ?? "The journal's file is not there, and the copy before it is.";
        if (copy?.Value is { } before) return new Loaded(Recovered(before, why), null, null, true);
        return new Loaded(JournalState.Empty, JournalCode.Damaged,
            $"Neither the engineering journal nor the copy before it can be read, so what was under way isn't known. Nothing is written to it until someone says to start afresh. ({why})", false);
    }

    /// <summary>Whether what was read looks like a loss: read from the copy, or not to be read at all.</summary>
    private static bool Lost(Loaded loaded) => loaded.FromCopy || loaded.Problem == JournalCode.Damaged;

    private const string NotJustNow = "The journal could not be read just now: a window or process is changing it, or has its files open. Nothing is known from this reading; ask again.";

    /// <summary>
    /// What the journal holds now. Writes nothing, and ordinarily takes no lock: a file is replaced whole, so this is
    /// the journal before a change or after it.
    /// </summary>
    /// <remarks>
    /// A reader decides nothing about a loss. Two files are read, one after the other, and a writer can be between
    /// them: the file from before a save beside the copy from after it looks exactly like a file put back from an
    /// earlier time, and a file caught between its two names looks like one that is gone. So when what was read
    /// looks like a recovery or like damage, it is read again holding the lock, where no writer is between anything,
    /// and what that load finds is the answer (a recovery, when it is one: it is then kept by the next change). While
    /// the lock can't be had it is also looked at again without it, and a reading that then shows no loss is taken:
    /// that is the journal before a change or after it. A loss is never reported from a reading without the lock.
    /// When neither comes about for as long as a change waits for the lock, or a file stays unreadable for as long
    /// as a reader waits, the answer is
    /// <see cref="JournalCode.Busy"/>: nothing is known from this reading, and nothing is to be done on it.
    /// </remarks>
    public JournalView Read()
    {
        try
        {
            using var bound = _files.Within(JournalFiles.Wait);
            var loaded = Load();
            if (Lost(loaded))
            {
                // Under the lock, when it can be had; and while it can't, looked at again without it: a reading that
                // is whole and not behind its copy is the journal before a change or after it, whoever holds the lock.
                // (Waiting for the lock alone, a reader among many could wait out a writer that saves again and again.)
                _files.MakeFolder(_folder);
                var (path, started) = (System.IO.Path.Combine(_folder, LockName), Stopwatch.GetTimestamp());
                while (true)
                {
                    using (var held = _files.Lock(path))
                        if (held != null)
                        {
                            loaded = Load();
                            break;
                        }
                    if (Stopwatch.GetElapsedTime(started) >= _lockWait) return new JournalView(JournalState.Empty, JournalCode.Busy, NotJustNow);
                    Thread.Sleep(15);
                    loaded = Load();
                    if (!Lost(loaded)) break;
                }
            }
            return new JournalView(loaded.State, loaded.Problem, loaded.Why);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new JournalView(JournalState.Empty, JournalCode.Busy, $"{NotJustNow} ({ex.Message})");
        }
    }

    // ---------------------------------------------------------------- one change at a time

    /// <summary>What a change came to: another state to keep, nothing to change (it is there already), or a refusal.</summary>
    private readonly record struct Step(JournalState? State, string? Code, string? Message, string? Subject = null, JournalLease? Lease = null, string? Token = null);

    private static Step No(string code, string message, string? subject = null) => new(null, code, message, subject);
    private static Step Same(string? subject, JournalLease? lease = null) => new(null, null, null, subject, lease);
    private static Step To(JournalState state, string? subject, JournalLease? lease = null, string? token = null) => new(state, null, null, subject, lease, token);

    private static JournalAnswer Refuse(string code, string message, long revision = 0, string? subject = null) => new(false, code, message, revision, Subject: subject);

    private static bool Plain(string? text, int max) => text is { Length: > 0 } && text.Length <= max && !text.Any(char.IsControl);

    /// <summary>Whether <paramref name="text"/> is a few words on one line, of at most <paramref name="max"/> characters.</summary>
    private static bool Line(string? text, int max) => Plain(text, max) && !string.IsNullOrWhiteSpace(text);

    /// <summary>Whether words a caller made up have the shape of a credential, by the wider look that free words get (<see cref="JournalSecrets.InWords"/>).</summary>
    private static bool SecretWords(string? words) => JournalSecrets.InWords(words);

    /// <summary>What a host answered, as it is kept: a status and a short word. Never a body.</summary>
    private static bool Answer(string text) => text.Length is > 0 and <= JournalState.MaxAnswer && !string.IsNullOrWhiteSpace(text) && text.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '.' or ':' or '-' or '/' or '(' or ')');

    /// <summary>Whether anything in <paramref name="texts"/> has the shape of a credential.</summary>
    private static bool Secret(params string?[] texts) => texts.Any(JournalSecrets.In);

    /// <summary>Whether any text in a record, as the texts are and not as JSON writes them, has the shape of a credential.</summary>
    private static bool Secret(JsonNode record) => JournalSecrets.In(record);

    private static readonly JournalAnswer SensitiveAnswer = Refuse(JournalCode.Sensitive, "Something given has the shape of a credential. None is kept in the journal: name it by an id or a digest.");

    /// <summary>What is wrong with how the change is asked for, before anything is read.</summary>
    private static JournalAnswer? Check(JournalWrite? how)
    {
        if (how == null) return null;
        if (Secret(how.Actor, how.RequestId, how.Under?.Name, how.Under?.Holder)) return SensitiveAnswer;
        if (how.RequestId != null && how.Actor == null) return Refuse(JournalCode.Invalid, "A request id says nothing without who asks: the same id from someone else is another request.");
        if (how.Actor != null && !Plain(how.Actor, JournalState.MaxName) || how.RequestId != null && !Plain(how.RequestId, JournalState.MaxName))
            return Refuse(JournalCode.Invalid, $"Who asks and the request's id are each a name of at most {JournalState.MaxName} characters.");
        if (how.Watch != null && !FactRules.Id(how.Watch)) return Refuse(JournalCode.Invalid, "The watch a change is made for is named by its link's fingerprint.");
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

    /// <summary>Writes the journal. Only ever called holding the lock; a save that fails takes its own new file away before the lock is let go.</summary>
    private void Save(JournalState state)
    {
        var temp = NewTemp();
        try
        {
            _files.Write(temp, Encoding.UTF8.GetBytes(state.ToText()));
            _files.Replace(temp, Path, Backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Drop(temp);
            throw;
        }
    }

    private void Drop(string path)
    {
        try { _files.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Removes what a writer that ended in the middle of a save left: new files never given the journal's name, and
    /// copies never given the copy's. Called holding the lock, which is how it is known that nobody is writing them.
    /// </summary>
    private void ClearLeft()
    {
        try
        {
            foreach (var left in Directory.GetFiles(_folder, FileName + ".*"))
                if (left.EndsWith(".tmp", StringComparison.Ordinal) || left.EndsWith(".new", StringComparison.Ordinal)) Drop(left);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Why a change made for a watch is not made: the person paused or stopped that watch, or a recovery holds it. Null when nothing stands in its way.</summary>
    private static (string Code, string Message)? Fenced(JournalState s, string watch) => s.Watch(watch) switch
    {
        { State: WatchState.Paused, By: ReferenceActor.Person } => (JournalCode.PausedByPerson, "The person paused this watch. Nothing was changed for it: whoever reads for it stops now, and only the person sets it going again."),
        { State: WatchState.Stopped, By: ReferenceActor.Person } => (JournalCode.StoppedByPerson, "The person stopped this watch. Nothing was changed for it: whoever reads for it stops now, and only the person sets it going again."),
        { State: WatchState.Held } or { PersonOnly: true } => (JournalCode.PersonOnly, "This watch was held back when the journal was recovered. Nothing was changed for it: only the person sets it going again."),
        _ => null,
    };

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
    /// have been put in place all the same. From the lock on, all of it shares one wait of
    /// <see cref="JournalFiles.Wait"/> for files that are open elsewhere, so the lock is never held for much longer
    /// than that and another window's wait for it (five seconds) is not outlasted.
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
            using var bound = _files.Within(JournalFiles.Wait);
            ClearLeft();
            Loaded loaded;
            try { loaded = Load(); }
            catch (IOException ex) { return Refuse(JournalCode.Busy, $"The journal could not be read just now, so nothing was changed: {ex.Message} Try again."); }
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
            // The person needs no lease to pause or stop a watch, so its holder is told here, at its next write or renewal for that watch.
            if (how?.Watch is { } watch && how.Actor != ReferenceActor.Person && Fenced(state, watch) is { } fence) return Refuse(fence.Code, fence.Message, revision, watch);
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
            if (Over(next) is { } over) return Refuse(JournalCode.Full, $"The journal holds at most {over}. Forget what is settled (Forget; for the goes of a run that is over, ForgetRun) before more is kept.", revision);
            if (Encoding.UTF8.GetByteCount(next.ToText()) > FactObject.MaxBytes) return Refuse(JournalCode.Full, "The journal is as large as it may be. Forget what is settled before more is kept.", revision);
            Save(next);
            return new JournalAnswer(true, null, null, next.Revision, Subject: step.Subject, Lease: step.Lease, Token: step.Token);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Refuse(JournalCode.Denied, $"Writing the journal was denied, so nothing was changed: {ex.Message}", revision);
        }
        catch (IOException ex)
        {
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
    public JournalAnswer Acquire(string name, string holder, TimeSpan ttl, string? secret = null)
    {
        _ = secret;   // a shape only as yet (third review)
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

    /// <summary>
    /// Says the holder is alive. Refused (<see cref="JournalCode.LeaseLost"/>) when the lease is no longer its own.
    /// </summary>
    /// <param name="watch">
    /// The watch the holder is reading for (its link's fingerprint), when it renews for one. The person pauses and
    /// stops a watch without the lease; this is where its holder finds out, at the latest: the renewal is refused
    /// with <see cref="JournalCode.PausedByPerson"/>, <see cref="JournalCode.StoppedByPerson"/> or (for a watch a
    /// recovery holds) <see cref="JournalCode.PersonOnly"/>, and the holder stops reading for that watch. The lease
    /// itself is not taken by that: renewed without a watch, or for another, it is renewed.
    /// </param>
    public JournalAnswer Renew(JournalLease lease, string? watch = null) => Change(new JournalWrite(Under: lease, Watch: watch), "renew", null, state =>
    {
        var kept = state.Lease(lease.Name)!;
        return To(state with { Leases = [.. state.Leases.Where(l => l.Name != lease.Name), kept with { Renewals = kept.Renewals + 1, RenewedAt = Now }] }, lease.Name, lease);
    });

    /// <summary>Gives the lease back. Refused (<see cref="JournalCode.LeaseLost"/>) when it is no longer the caller's: nobody gives back someone else's.</summary>
    public JournalAnswer Release(JournalLease lease) => Change(new JournalWrite(Under: lease), "release", null,
        state => To(state with { Leases = [.. state.Leases.Where(l => l.Name != lease.Name)] }, lease.Name));

    // ---------------------------------------------------------------- watches and cursors

    /// <summary>How much a policy allows, by its place among them: off, observe, repair locally, publish repairs. Each allows all the one before it does, and more.</summary>
    private static int Allows(string policy)
    {
        for (var i = 0; i < PrPolicy.All.Count; i++)
            if (PrPolicy.All[i] == policy) return i;
        return -1;
    }

    /// <summary>
    /// Keeps whether a linked pull request is read (<see cref="WatchState"/>) and how much may be done about it
    /// (<see cref="PrPolicy"/>). Paused and stopped say why, in a few words on one line.
    /// </summary>
    /// <remarks>
    /// Who may do what, the person being whoever asks as <see cref="JournalWrite.Actor"/> "person":
    /// <list type="bullet">
    /// <item>The person does anything, and needs no lease for it: pausing, stopping (which is also what unlinking
    /// is), setting going, allowing more or less. The holder of the watcher's lease finds out at its next write or
    /// renewal for the watch (<see cref="JournalWrite.Watch"/>, <see cref="Renew"/>).</item>
    /// <item>Anyone stops a watch, and anyone allows it less.</item>
    /// <item>Only the person allows a watch more than it is kept with (<see cref="Allows"/>), also while stopping or
    /// pausing it; and a watch that is not kept yet is first kept by anyone with no more than
    /// <see cref="PrPolicy.Observe"/>: leave to repair is the person's to give.</item>
    /// <item>Only the person sets going (to watching, or to paused, which goes on by itself) a watch that is
    /// stopped, whoever stopped it; a watch the person paused; and a watch a recovery held back
    /// (<see cref="WatchState.Held"/>). That a watch was held is remembered through a stop
    /// (<see cref="WatchEntry.PersonOnly"/>), so stopping it first is no way round; and only the person forgets a
    /// watch (<see cref="Forget"/>), so forgetting it and keeping it anew is none either.</item>
    /// <item>LlamaTree pauses a watch that is watching, and sets going again one that LlamaTree paused.</item>
    /// </list>
    /// Refusals say whose it is: <see cref="JournalCode.PausedByPerson"/>, <see cref="JournalCode.StoppedByPerson"/>,
    /// and <see cref="JournalCode.PersonOnly"/> for everything else that is the person's.
    /// </remarks>
    public JournalAnswer Watch(PrLink link, string state, string policy, string? why = null, JournalWrite? how = null)
    {
        if (SecretWords(why) || Secret(link.ToJson())) return SensitiveAnswer;
        if (link.Problem is { } problem) return Refuse(JournalCode.Invalid, JournalSecrets.Unquoted(problem, link.ToJson()));
        if (state == WatchState.Held || !WatchState.All.Contains(state) || !PrPolicy.All.Contains(policy)) return Refuse(JournalCode.Invalid, "A watch is set to watching, paused or stopped, under one of the policies there are.");
        if (state == WatchState.Watching != (why == null) || why != null && !Line(why, JournalState.MaxWhy))
            return Refuse(JournalCode.Invalid, $"Why a pull request is paused or stopped is said in a few words on one line (at most {JournalState.MaxWhy} characters), exactly when it is.");
        var person = how?.Actor == ReferenceActor.Person;
        var entry = new WatchEntry(link, state, policy, why, person ? ReferenceActor.Person : null);
        var key = link.Fingerprint;
        // What stands in the way of a change for this watch is decided here, where stopping is still anyone's.
        return Change(how == null ? null : how with { Watch = null }, "watch", new JsonObject { ["link"] = key, ["state"] = state, ["policy"] = policy, ["why"] = why }, s =>
        {
            var kept = s.Watch(key);
            if (person) return kept != null && (kept.State, kept.Policy, kept.Why, kept.By, kept.PersonOnly) == (state, policy, why, ReferenceActor.Person, false) ? Same(key) : To(s with { Watches = [.. s.Watches.Where(w => w.Link.Fingerprint != key), entry] }, key);
            if (kept == null)
                return Allows(policy) > Allows(PrPolicy.Observe)
                    ? No(JournalCode.PersonOnly, "A watch is first kept with leave to repair only by the person. Nothing was kept.", key)
                    : To(s with { Watches = [.. s.Watches, entry] }, key);
            if (kept.State == state && kept.Policy == policy && kept.Why == why) return Same(key);
            if (Allows(policy) > Allows(kept.Policy))
                return No(JournalCode.PersonOnly, $"The watch is kept with the policy \"{kept.Policy}\", and \"{policy}\" allows more. Only the person allows a watch more; nothing was changed.", key);
            if (state != WatchState.Stopped)
            {
                if (kept.State == WatchState.Held || kept.PersonOnly)
                    return No(JournalCode.PersonOnly, "This watch was held back when the journal was recovered. Only the person sets it going again, also after it was stopped; nothing was changed.", key);
                if (kept.State == WatchState.Stopped)
                    return kept.By == ReferenceActor.Person
                        ? No(JournalCode.StoppedByPerson, "The person stopped this watch. Only the person sets it going again; nothing was changed.", key)
                        : No(JournalCode.PersonOnly, "This watch is stopped. Only the person sets a stopped watch going again; nothing was changed.", key);
                if (kept.State == WatchState.Paused && kept.By == ReferenceActor.Person)
                    return No(JournalCode.PausedByPerson, "The person paused this watch. Only the person sets it going again; nothing was changed.", key);
            }
            // Stopped by anyone, it is still the person's stop if it was; and that it was held is not forgotten by stopping it.
            var next = entry with { By = state == WatchState.Stopped && kept.State == WatchState.Stopped ? kept.By : null, PersonOnly = kept.PersonOnly || kept.State == WatchState.Held };
            return To(s with { Watches = [.. s.Watches.Where(w => w.Link.Fingerprint != key), next] }, key);
        });
    }

    /// <summary>
    /// Keeps where a reading got to: the host's own opaque value, with the number of the reading it came from. One
    /// that arrives after a later one is refused (<see cref="JournalCode.Late"/>), so an answer that was slow never
    /// puts an older state back.
    /// </summary>
    public JournalAnswer Cursor(string name, long sequence, string value, JournalWrite? how = null)
    {
        if (Secret(name, value)) return SensitiveAnswer;
        if (!Plain(name, JournalState.MaxName) || !Plain(value, JournalState.MaxCursor) || sequence < 0)
            return Refuse(JournalCode.Invalid, $"A cursor has a name of at most {JournalState.MaxName} characters, a number that is not negative and a value of at most {JournalState.MaxCursor} characters on one line.");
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

    /// <summary>Removes the cursor called <paramref name="name"/>: see <see cref="DropCursors"/>.</summary>
    public JournalAnswer DropCursor(string name, JournalWrite? how) => DropCursors([name], how);

    /// <summary>
    /// Removes cursors that are done with (the counters and pages of a link that was unlinked), so that their names
    /// don't stay for ever and fill the journal: up to <see cref="MaxDropped"/> names in one change, all or none.
    /// A name that isn't kept is no error; when none of them is, nothing changes.
    /// </summary>
    /// <remarks>
    /// By the person, who needs no lease, or by whoever holds a lease and acts under it
    /// (<see cref="JournalWrite.Under"/>: checked like any change under a lease); by nobody else
    /// (<see cref="JournalCode.PersonOnly"/>). Said for a watch (<see cref="JournalWrite.Watch"/>), a holder is
    /// refused as for any write for a watch the person paused or stopped: what is cleared for such a watch is the
    /// person's to clear. A name that was removed counts from nothing again: a cursor kept under it later is kept
    /// whatever number it has, so whoever removes one makes sure nobody still reads under it (the watch is stopped,
    /// and its writes name the watch).
    /// </remarks>
    public JournalAnswer DropCursors(IReadOnlyCollection<string> names, JournalWrite? how)
    {
        if (names.Count is 0 or > MaxDropped || names.Any(n => !Plain(n, JournalState.MaxName)))
            return Refuse(JournalCode.Invalid, $"Between one and {MaxDropped} cursors are removed at a time, each by its name of at most {JournalState.MaxName} characters.");
        if (how?.Actor != ReferenceActor.Person && how?.Under == null)
            return Refuse(JournalCode.PersonOnly, "A cursor is removed by the person, or by the holder of a lease acting under it. Nothing was changed.");
        var gone = names.ToHashSet(StringComparer.Ordinal);
        return Change(how, "dropCursors", new JsonObject { ["names"] = new JsonArray([.. gone.Order(StringComparer.Ordinal).Select(n => (JsonNode)n)]) }, s =>
            s.Cursors.Any(c => gone.Contains(c.Name)) ? To(s with { Cursors = [.. s.Cursors.Where(c => !gone.Contains(c.Name))] }, null) : Same(null));
    }

    // ---------------------------------------------------------------- repairs

    private static bool Outstanding(RepairIntent r) => r.Outcome is RepairOutcome.Reserved or RepairOutcome.Started;

    private static bool Overlap(RepairIntent a, RepairIntent b)
    {
        static bool Within(string x, string y) => x == y || x.StartsWith(y + "/", StringComparison.Ordinal);
        if (a.Feedback.Any(f => b.Feedback.Any(g => g.Kind == f.Kind && g.Id == f.Id))) return true;
        return a.Scope.Any(p => b.Scope.Any(q => Within(p.TrimEnd('/'), q.TrimEnd('/')) || Within(q.TrimEnd('/'), p.TrimEnd('/'))));
    }

    private const string SeenFirst = "The journal was brought back from the copy before it (or started afresh), and what it lost may be just what this depends on: that it was stopped, sent or started already. Nothing begins until the runs were asked what they hold (Reconcile) and the person has seen that the journal was recovered (Acknowledge).";

    /// <summary>Whether the journal was recovered and that is not yet both looked into and seen by the person: until then nothing begins.</summary>
    private static bool Unsettled(JournalState s) => s.Unreconciled || s.Recovered != null;

    private const string ReconcileFirst = "The journal was brought back from the copy before it, which may have lost a repair that a run still holds. Nothing is reserved until Reconcile was given the repairs the runs hold.";

    /// <summary>
    /// Reserves a repair, with the id its child run will have, before that run is made. The same thing asked for
    /// again (<see cref="RepairIntent.Request"/>), under whatever ids of its own, is the reservation that is kept:
    /// the answer names it (<see cref="JournalAnswer.Subject"/>), and its child is the only one. No child and no
    /// reservation belongs to two repairs, and a repair that overlaps one still outstanding for the same head waits
    /// for it (<see cref="JournalCode.Outstanding"/>).
    /// </summary>
    /// <remarks>
    /// A request that was settled and forgotten is not reserved again (<see cref="JournalCode.Forgotten"/>): another
    /// go at the same incident has another number, and so is another request. After a recovery nothing is reserved
    /// until <see cref="Reconcile"/> was told which repairs the runs hold (<see cref="JournalCode.Recovering"/>),
    /// and one of those is reserved again only under the very ids the run has for it.
    /// </remarks>
    public JournalAnswer Reserve(RepairIntent intent, JournalWrite? how = null)
    {
        if (Secret(intent.ToJson())) return SensitiveAnswer;
        if (intent.Problem is { } problem) return Refuse(JournalCode.Invalid, JournalSecrets.Unquoted(problem, intent.ToJson()));
        if (intent.Outcome != RepairOutcome.Reserved) return Refuse(JournalCode.Invalid, "A repair is reserved before it is anything else.");
        return Change(how, "reserve", new JsonObject { ["intent"] = intent.Fingerprint }, s =>
        {
            if (s.Unreconciled) return No(JournalCode.Recovering, ReconcileFirst);
            if (s.Repair(intent.IntentId) is { } kept)
                return kept.Request == intent.Request && kept.ChildRunId == intent.ChildRunId
                    ? Same(kept.IntentId)
                    : No(JournalCode.Conflict, "That intent is kept already, for something else.", kept.IntentId);
            if (s.Repairs.FirstOrDefault(r => r.Request == intent.Request) is { } same) return Same(same.IntentId);
            bool Touches(Tombstone t) => t.Kind == RepairIntent.Record && (t.Id == intent.IntentId || t.Digest == intent.Request || t.Other == intent.ChildRunId);
            if (s.Forgotten.FirstOrDefault(Touches) is { } gone)
                return gone.Digest == intent.Request
                    ? No(JournalCode.Forgotten, $"That very repair was asked for before, as the intent {gone.Id}: it ended {gone.State} and was forgotten. It is not started a second time; another go at it has a number of its own.", gone.Id)
                    : No(JournalCode.Conflict, $"The intent's id or its child run was the forgotten repair {gone.Id}'s: neither is used again.", gone.Id);
            // Ended and forgotten, as its mark has it: the very request is not started a second time, and neither of its ids is used again.
            var marked = JournalState.Marked(s.GoneRepairs, RepairIntent.Record, intent.IntentId, intent.Request, intent.ChildRunId);
            if (marked.Same) return No(JournalCode.Forgotten, "That very repair was asked for before: it ended and was forgotten. It is not started a second time; another go at it has a number of its own.", intent.IntentId);
            if (marked.Id) return No(JournalCode.Conflict, "The intent's id or its child run was a forgotten repair's: neither is used again.", intent.IntentId);
            var found = s.Seen.FirstOrDefault(Touches);
            if (found != null && !(found.Id == intent.IntentId && found.Digest == intent.Request && found.Other == intent.ChildRunId))
                return found.Digest == intent.Request
                    ? No(JournalCode.Recovering, $"A run holds this very repair as the intent {found.Id} with the child run {found.Other}. It is reserved again only under those ids, so that its child is the one the run knows.", found.Id)
                    : No(JournalCode.Conflict, $"The intent's id or its child run belongs to the repair {found.Id}, which a run holds.", found.Id);
            if (s.Repairs.FirstOrDefault(r => r.ChildRunId == intent.ChildRunId || r.Reservations.Intersect(intent.Reservations).Any()) is { } taken)
                return No(JournalCode.Conflict, $"The child run or a reservation named for it belongs to the repair {taken.IntentId} already: one child, one repair.", taken.IntentId);
            if (s.Repairs.FirstOrDefault(r => Outstanding(r) && r.Link == intent.Link && r.Head == intent.Head && Overlap(r, intent)) is { } first)
                return No(JournalCode.Outstanding, $"The repair {first.IntentId} for the same head is still outstanding and overlaps this one. This one waits for it.", first.IntentId);
            return To(s with { Repairs = [.. s.Repairs, intent], Seen = found == null ? s.Seen : [.. s.Seen.Where(t => t != found)] }, intent.IntentId);
        });
    }

    /// <summary>
    /// Says, once, that the holder of <paramref name="under"/> is the one to start the repair's child, and notes the
    /// repair as started. Whoever is told looks for the run with the id reserved for the child
    /// (<see cref="JournalAnswer.Subject"/>), makes it only if there is none, and then says the child is there
    /// (<see cref="RepairChildSeen"/>).
    /// </summary>
    /// <remarks>
    /// Yes is said once for one holding of a lease, never twice to the same holding and never to two at a time: the
    /// lease is one holder's, and a change under a lease that was lost is refused. If the holder that was told ends
    /// before saying the child is there, nothing in the journal says whether it made the child. Then, and only once
    /// its holding of that lease is over (it ran out and was taken, or was given back), the next holder of the same
    /// lease is told, once, in its place, and learns whether the child was made the only way there is: by looking
    /// for the run with that id. Everyone else reads who was told and whether the child was seen
    /// (<see cref="JournalState.Start"/>), and starts nothing.
    /// <para>After a recovery nobody is told (<see cref="JournalCode.Recovering"/>) until the runs were asked what
    /// they hold and the person has seen it: the change that was lost may have been this repair being stopped.</para>
    /// </remarks>
    public JournalAnswer BeginRepair(string intentId, JournalLease under) => Change(new JournalWrite(Under: under), "beginRepair", null, s =>
    {
        if (Unsettled(s)) return No(JournalCode.Recovering, SeenFirst);
        if (s.Repair(intentId) is not { } kept) return No(JournalCode.Unknown, "No repair is kept under that id: nothing is started that wasn't reserved first.");
        if (!Outstanding(kept)) return No(JournalCode.WrongState, $"The repair is {kept.Outcome}: there is nothing of it to start.", kept.ChildRunId);
        if (s.Start(intentId) is { } told)
        {
            if (told.ChildSeen) return No(JournalCode.WrongState, "Its child run is there already: it is not started again.", kept.ChildRunId);
            if (told.Lease != under.Name) return No(JournalCode.WrongState, $"Starting its child was given to a holder of the lease \"{told.Lease}\", and is taken over only under that lease.", kept.ChildRunId);
            if (s.Lease(told.Lease) is { } current && current.Epoch == told.Epoch)
                return No(JournalCode.WrongState, $"{told.Holder} was told to start its child, once, and still holds the lease it was told under. Nobody is told a second time.", kept.ChildRunId);
        }
        var start = new RepairStart(intentId, under.Name, under.Holder, under.Epoch, false);
        return To(s with
        {
            Repairs = [.. s.Repairs.Select(r => r.IntentId == intentId ? r with { Outcome = RepairOutcome.Started } : r)],
            Starts = [.. s.Starts.Where(x => x.IntentId != intentId), start],
        }, kept.ChildRunId);
    });

    /// <summary>The holder that was told to start a repair's child says the child run is there (found, or made). From then on nobody is told to start it.</summary>
    public JournalAnswer RepairChildSeen(string intentId, JournalLease under) => Change(new JournalWrite(Under: under), "repairChildSeen", null, s =>
    {
        if (s.Repair(intentId) is not { } kept) return No(JournalCode.Unknown, "No repair is kept under that id.");
        if (s.Start(intentId) is not { } told || (told.Lease, told.Holder, told.Epoch) != (under.Name, under.Holder, under.Epoch))
            return No(JournalCode.WrongState, "Only the holder that was told to start the child says it is there.", kept.ChildRunId);
        return told.ChildSeen ? Same(kept.ChildRunId) : To(s with { Starts = [.. s.Starts.Select(x => x.IntentId == intentId ? x with { ChildSeen = true } : x)] }, kept.ChildRunId);
    });

    /// <summary>
    /// Where a repair stands goes forwards only: reserved, started, then one end. Said again as it stands, nothing
    /// changes. That it is started is not said here: it is started by <see cref="BeginRepair"/> and no other way.
    /// </summary>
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
                RepairOutcome.Reserved => outcome is RepairOutcome.Superseded or RepairOutcome.Stopped,
                RepairOutcome.Started => outcome is RepairOutcome.Repaired or RepairOutcome.Unresolved or RepairOutcome.Superseded or RepairOutcome.Stopped,
                _ => false,
            };
            if (!forwards)
                return No(JournalCode.WrongState, kept.Outcome == RepairOutcome.Reserved && outcome == RepairOutcome.Started
                    ? "A repair is started by BeginRepair, which tells one holder, once, to start its child. It is not said to be started any other way."
                    : $"The repair is {kept.Outcome}: it doesn't go from there to {outcome}.", intentId);
            var next = kept with { Outcome = outcome, Superseded = outcome == RepairOutcome.Superseded ? superseded : null };
            if (outcome != RepairOutcome.Superseded && superseded != null) return No(JournalCode.Invalid, "What superseded it is said only when it was superseded.", intentId);
            if (next.Problem is { } problem) return No(JournalCode.Invalid, JournalSecrets.Unquoted(problem, next.ToJson()), intentId);
            return To(s with { Repairs = [.. s.Repairs.Select(r => r.IntentId == intentId ? next : r)] }, intentId);
        });
    }

    // ---------------------------------------------------------------- actions on a host

    private static JournalState With(JournalState s, ActionIntent next) => s with { Actions = [.. s.Actions.Select(a => a.OperationId == next.OperationId ? next : a)] };

    private static string TokenDigest(string token) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>
    /// Keeps an action before anything of it is done. Kept again with the same contents it is the one that is kept,
    /// wherever that stands by now (look at it: <see cref="JournalNext.Of"/>); the same id with other contents is
    /// refused, and so is an operation that was settled and forgotten (<see cref="JournalCode.Forgotten"/>): it is
    /// never kept, and so never sent, a second time.
    /// </summary>
    public JournalAnswer Prepare(ActionIntent intent, JournalWrite? how = null)
    {
        if (Secret(intent.ToJson())) return SensitiveAnswer;
        if (intent.Problem is { } problem) return Refuse(JournalCode.Invalid, JournalSecrets.Unquoted(problem, intent.ToJson()));
        if (intent.Status != DispatchStatus.Prepared) return Refuse(JournalCode.Invalid, "An action is kept before it is sent, and as nothing else.");
        return Change(how, "prepare", new JsonObject { ["operation"] = intent.OperationId, ["payload"] = intent.Payload }, s =>
        {
            if (s.Action(intent.OperationId) is { } kept)
                return kept.Payload == intent.Payload ? Same(kept.OperationId) : No(JournalCode.Conflict, "That operation is kept already, for something else. The same id is never taken for another action.", kept.OperationId);
            if (s.Forgotten.FirstOrDefault(t => t.Kind == ActionIntent.Record && t.Id == intent.OperationId) is { } gone)
                return gone.Digest == intent.Payload
                    ? No(JournalCode.Forgotten, $"That very operation was kept before: it ended {gone.State} and was forgotten. It is not kept, or sent, a second time.", gone.Id)
                    : No(JournalCode.Conflict, "That operation's id was used before, for something else, and is not used again.", gone.Id);
            var marked = JournalState.Marked(s.GoneActions, ActionIntent.Record, intent.OperationId, intent.Payload, null);
            if (marked.Same) return No(JournalCode.Forgotten, "That very operation was kept before: it was settled and forgotten. It is not kept, or sent, a second time.", intent.OperationId);
            if (marked.Id) return No(JournalCode.Conflict, "That operation's id was used before, for something else, and is not used again.", intent.OperationId);
            return To(s with { Actions = [.. s.Actions, intent] }, intent.OperationId);
        });
    }

    /// <summary>
    /// Notes that the action is being sent, before it is. The one answer "yes" this ever gives for an action is the
    /// only leave there is to send it: asked again by anyone, with any request id, the answer is
    /// <see cref="JournalCode.WrongState"/>, and what is done then is to read the host. With the yes comes a token
    /// (<see cref="JournalAnswer.Token"/>): whoever has it is the dispatcher, and only the dispatcher can say the
    /// host refused the action (<see cref="Settle"/>). The journal keeps a digest of it, not the token. After a
    /// recovery the answer is <see cref="JournalCode.Recovering"/> until the runs were asked what they hold and the
    /// person has seen it.
    /// </summary>
    /// <summary>A shape only as yet (third review): what the host says of one operation. Refused.</summary>
    public JournalAnswer HostSaid(ActionIntent intent, RemoteReceipt? there, JournalWrite? how = null) => Refuse(JournalCode.Invalid, "Not built yet.");

    public JournalAnswer Dispatching(string operationId, JournalWrite? how = null) => Change(how, "dispatching", null, s =>
    {
        if (Unsettled(s)) return No(JournalCode.Recovering, SeenFirst);
        if (s.Action(operationId) is not { } kept) return No(JournalCode.Unknown, "No action is kept under that id: nothing is sent that wasn't kept first.");
        if (kept.Status != DispatchStatus.Prepared) return No(JournalCode.WrongState, $"The action is {kept.Status}, not kept and unsent. It is not sent on this: read the host for what became of it.", operationId);
        var token = Guid.NewGuid().ToString("N");
        return To(With(s, kept with { Status = DispatchStatus.Dispatched }) with { Sent = [.. s.Sent.Where(n => n.OperationId != operationId), new DispatchNote(operationId, TokenDigest(token), null)] }, operationId, token: token);
    });

    /// <summary>
    /// Says what became of an action.
    /// </summary>
    /// <remarks>
    /// Where an action stands, and how it gets from each place to the next:
    /// <list type="bullet">
    /// <item>prepared (kept, never sent): to dispatched by <see cref="Dispatching"/>, once; to superseded or denied by
    /// anyone (it was never sent, so nothing on the host depends on it). Never to confirmed, unknown or failed.</item>
    /// <item>dispatched (noted as sent): to confirmed by anyone, with what was read back of that very action; to
    /// unknown by anyone ("I read the host and it isn't there, or the host didn't say"); to failed or denied by the
    /// dispatcher only (its token), with what the host answered. Never to superseded: it was sent.</item>
    /// <item>unknown: as dispatched. Not seeing it on the host is unknown again, however often; it is never failed
    /// for not being seen, because the request may still be on its way.</item>
    /// <item>failed, denied after it was sent: to confirmed by anyone, with what was read back of that very action
    /// (the host's answer and the host's state disagreeing is settled by the state). Otherwise at rest.</item>
    /// <item>confirmed, superseded, denied before it was sent: at rest. Confirmed again with the same receipt is the
    /// same fact.</item>
    /// </list>
    /// Confirmed needs a receipt that is of this action (<see cref="ActionIntent.Problem"/> says what that is for each
    /// kind; for a push, the very ref at the very commit), and nothing else takes one. After a recovery, what was
    /// prepared or dispatched is unknown: read the host.
    /// <para>An action can be left where nobody here can end it: sent or perhaps sent, never seen on the host, and
    /// its dispatcher's token gone (LlamaTree closed between the note and the sending; a recovery made a kept action
    /// unknown; the answer to the note was lost). It is not failed on anyone's say-so, and it does not stay in the
    /// way for ever: the person gives it up (<see cref="Abandon"/>).</para>
    /// </remarks>
    /// <param name="token">For failed or denied after it was sent: the token <see cref="Dispatching"/> gave.</param>
    /// <param name="hostAnswer">For failed or denied after it was sent: what the host answered, as a status and a short word ("422 Unprocessable Entity"): at most <see cref="JournalState.MaxAnswer"/> letters, digits, spaces and <c>_ . : - / ( )</c>. Never a body, never a credential.</param>
    public JournalAnswer Settle(string operationId, string status, RemoteReceipt? receipt = null, JournalWrite? how = null, string? token = null, string? hostAnswer = null)
    {
        if (receipt != null && Secret(receipt.Name, receipt.Value) || SecretWords(hostAnswer)) return SensitiveAnswer;
        if (!DispatchStatus.All.Contains(status)) return Refuse(JournalCode.Invalid, "That is not somewhere an action stands.");
        if (hostAnswer != null && !Answer(hostAnswer)) return Refuse(JournalCode.Invalid, $"What the host answered is kept as a status and a short word: at most {JournalState.MaxAnswer} letters, digits, spaces and _ . : - / ( ). Not what it sent back.");
        var asked = new JsonObject
        {
            ["operation"] = operationId, ["status"] = status, ["answer"] = hostAnswer,
            ["receipt"] = receipt == null ? null : new JsonObject { ["what"] = receipt.What, ["name"] = receipt.Name, ["value"] = receipt.Value },
        };
        return Change(how, "settle", asked, s =>
        {
            if (s.Action(operationId) is not { } kept) return No(JournalCode.Unknown, "No action is kept under that id.");
            var note = s.Sent.FirstOrDefault(n => n.OperationId == operationId);
            var from = kept.Status;
            // Sent at some time: it stands as sent or unknown, or it ended failed or denied with a note that it was sent.
            var sent = from is DispatchStatus.Dispatched or DispatchStatus.Unknown;
            var refusedBySent = from is DispatchStatus.Failed or DispatchStatus.Denied && note != null;
            if (from == status && status == DispatchStatus.Confirmed)
                return receipt != null && (receipt.What, receipt.Name, receipt.Value) == (kept.Receipt!.What, kept.Receipt.Name, kept.Receipt.Value)
                    ? Same(operationId)
                    : No(JournalCode.WrongState, "The action is confirmed, by what was read back then. It is not confirmed again by something else.", operationId);
            if (from == status && status is DispatchStatus.Unknown or DispatchStatus.Superseded or DispatchStatus.Failed or DispatchStatus.Denied && from == status) return Same(operationId);
            var allowed = status switch
            {
                DispatchStatus.Confirmed => sent || refusedBySent,
                DispatchStatus.Unknown => from == DispatchStatus.Dispatched,
                DispatchStatus.Failed => sent,
                DispatchStatus.Denied => sent || from == DispatchStatus.Prepared,
                DispatchStatus.Superseded => from == DispatchStatus.Prepared,
                _ => false,
            };
            if (!allowed) return No(JournalCode.WrongState, $"The action is {from}: it doesn't go from there to {status}.", operationId);
            if (status == DispatchStatus.Confirmed != (receipt != null))
                return No(JournalCode.Invalid, "An action is confirmed by what was read back from the host, and by nothing else; nothing read back is kept with any other end.", operationId);
            if (sent && status is DispatchStatus.Failed or DispatchStatus.Denied && sent)
            {
                if (note == null || token == null || TokenDigest(token) != note.Token)
                    return No(JournalCode.NotDispatcher, "Only whoever was told to send the action says the host refused it. Not seeing it on the host is \"unknown\": the request may still be on its way.", operationId);
                if (hostAnswer == null) return No(JournalCode.Invalid, "That the host refused an action is said with what the host answered.", operationId);
            }
            else if (hostAnswer != null) return No(JournalCode.Invalid, "What the host answered is kept with an action the host refused, and with no other.", operationId);
            if (receipt != null && kept.Operation == ActionOperation.Push && (receipt.What, receipt.Name, receipt.Value) != (RemoteWhat.Ref, kept.Destination.Ref, kept.Commit))
                return No(JournalCode.Invalid, "A push is confirmed by the ref it went to being at the commit it was of.", operationId);
            var next = kept with { Status = status, Receipt = receipt };
            if (next.Problem is { } problem) return No(JournalCode.Invalid, JournalSecrets.Unquoted(problem, next.ToJson()), operationId);
            var after = With(s, next);
            if (hostAnswer != null) after = after with { Sent = [.. s.Sent.Select(n => n.OperationId == operationId ? n with { Answer = hostAnswer } : n)] };
            return To(after, operationId);
        });
    }

    /// <summary>
    /// The person gives up an action that was sent, or of which that isn't known, and that nobody can end: nothing
    /// more is done about it. Only the person (<see cref="JournalCode.PersonOnly"/>), saying why on one line.
    /// </summary>
    /// <remarks>
    /// It is recorded as the person's word and as nothing more: the action stays <see cref="DispatchStatus.Unknown"/>
    /// with the reason beside it, which <see cref="JournalState.StatusOf"/> gives as
    /// <see cref="JournalStanding.AbandonedByPerson"/>. It is not failed and not confirmed, because nothing was read
    /// from the host that says either. It is no longer unfinished and can be forgotten; it is still never sent again;
    /// and should the host turn out to hold it, what is read back of that very action confirms it
    /// (<see cref="Settle"/>), as it would have. An action that was kept and never noted as sent is not given up but
    /// withdrawn, by anyone (<see cref="DispatchStatus.Superseded"/>).
    /// </remarks>
    public JournalAnswer Abandon(string operationId, string why, JournalPerson by, JournalWrite? how = null) => Abandon(operationId, why, (how ?? new JournalWrite()) with { Actor = by == null ? ReferenceActor.Host : ReferenceActor.Person }, 0);

    private JournalAnswer Abandon(string operationId, string why, JournalWrite how, int shape)
    {
        if (how.Actor != ReferenceActor.Person) return Refuse(JournalCode.PersonOnly, "Giving up an action that may have been sent is the person's to say. Nothing was changed.");
        if (SecretWords(why)) return SensitiveAnswer;
        if (!Line(why, JournalState.MaxReason)) return Refuse(JournalCode.Invalid, $"Why an action is given up is said in a few words on one line (at most {JournalState.MaxReason} characters).");
        return Change(how, "abandon", new JsonObject { ["operation"] = operationId, ["why"] = why }, s =>
        {
            if (s.Action(operationId) is not { } kept) return No(JournalCode.Unknown, "No action is kept under that id.");
            if (kept.Status == DispatchStatus.Prepared) return No(JournalCode.WrongState, "The action was kept and never noted as sent: nothing on the host depends on it. It is withdrawn (superseded), not given up.", operationId);
            if (kept.Status is not (DispatchStatus.Dispatched or DispatchStatus.Unknown)) return No(JournalCode.WrongState, $"The action is {kept.Status}: there is nothing of it to give up.", operationId);
            var note = s.Sent.FirstOrDefault(n => n.OperationId == operationId);
            if (kept.Status == DispatchStatus.Unknown && note?.Abandoned == why) return Same(operationId);
            // With no note that it was sent (a recovery made it unknown), one is made that no token answers to.
            var given = (note ?? new DispatchNote(operationId, "none", null)) with { Abandoned = why };
            return To(With(s, kept with { Status = DispatchStatus.Unknown }) with { Sent = [.. s.Sent.Where(n => n.OperationId != operationId), given] }, operationId);
        });
    }

    // ---------------------------------------------------------------- goes of a driver

    private static JournalState With(JournalState s, AppInvocation next) => s with { Invocations = [.. s.Invocations.Select(i => i.Reservation == next.Reservation ? next : i)] };

    /// <summary>
    /// Reserves one go of a driver, with the id the go will have, before it is started. The same need asked for
    /// again (<see cref="AppInvocation.Need"/>), under whatever ids of its own, is the reservation that is kept: the
    /// answer names it, and where it stands says what is next. A need whose go ended and was forgotten is not
    /// reserved again (<see cref="JournalCode.Forgotten"/>): another go at it has the next number.
    /// </summary>
    public JournalAnswer ReserveInvocation(AppInvocation invocation, JournalWrite? how = null)
    {
        if (Secret(invocation.ToJson())) return SensitiveAnswer;
        if (invocation.Problem is { } problem) return Refuse(JournalCode.Invalid, JournalSecrets.Unquoted(problem, invocation.ToJson()));
        if (invocation.State != InvocationState.Reserved) return Refuse(JournalCode.Invalid, "A go is reserved before it is anything else.");
        return Change(how, "reserveInvocation", new JsonObject { ["reservation"] = invocation.Reservation, ["invocation"] = invocation.InvocationId, ["need"] = invocation.Need }, s =>
        {
            if (s.Invocation(invocation.Reservation) is { } kept)
                return kept.Need == invocation.Need && kept.InvocationId == invocation.InvocationId
                    ? Same(kept.Reservation)
                    : No(JournalCode.Conflict, "That reservation is kept already, for something else.", kept.Reservation);
            if (s.Invocations.FirstOrDefault(i => i.Need == invocation.Need) is { } same) return Same(same.Reservation);
            if (s.Forgotten.FirstOrDefault(t => t.Kind == AppInvocation.Record && (t.Id == invocation.Reservation || t.Digest == invocation.Need || t.Other == invocation.InvocationId)) is { } gone)
                return gone.Digest == invocation.Need
                    ? No(JournalCode.Forgotten, $"A go for that very need was reserved before, as {gone.Id}: it ended {gone.State} and was forgotten. It is not run a second time; another go has the next number.", gone.Id)
                    : No(JournalCode.Conflict, $"The reservation's id or the go's id was the forgotten reservation {gone.Id}'s: neither is used again.", gone.Id);
            if (s.Invocations.FirstOrDefault(i => i.InvocationId == invocation.InvocationId) is { } taken)
                return No(JournalCode.Conflict, $"The go's id belongs to the reservation {taken.Reservation} already: one reservation, one go.", taken.Reservation);
            return To(s with { Invocations = [.. s.Invocations, invocation] }, invocation.Reservation);
        });
    }

    /// <summary>
    /// Notes that the go is being started, before it is. The one answer "yes" this ever gives for a reservation is
    /// the only leave there is to start its driver: asked again by anyone, the answer is <see cref="JournalCode.WrongState"/>.
    /// After a recovery the answer is <see cref="JournalCode.Recovering"/> until the runs were asked what they hold
    /// and the person has seen it.
    /// </summary>
    public JournalAnswer BeginInvocation(string reservation, JournalWrite? how = null) => Change(how, "beginInvocation", null, s =>
        Unsettled(s) ? No(JournalCode.Recovering, SeenFirst)
        : s.Invocation(reservation) is not { } kept ? No(JournalCode.Unknown, "No go is reserved under that id: nothing is started that wasn't reserved first.")
        : kept.State != InvocationState.Reserved ? No(JournalCode.WrongState, $"The go is {kept.State}, not reserved and unstarted. It is not started on this.", reservation)
        : To(With(s, kept with { State = InvocationState.Started }), reservation));

    /// <summary>
    /// Says how a go ended: finished, naming its evidence by id and fingerprint (the evidence itself is kept where
    /// evidence is kept), or interrupted, saying why. A go that was never started can only be interrupted.
    /// </summary>
    public JournalAnswer EndInvocation(string reservation, string state, string? evidenceId = null, string? evidence = null, string? why = null, JournalWrite? how = null)
    {
        if (Secret(evidenceId, evidence) || SecretWords(why)) return SensitiveAnswer;
        if (state is not (InvocationState.Finished or InvocationState.Interrupted)) return Refuse(JournalCode.Invalid, "A go ends finished or interrupted.");
        if (why != null && !Line(why, JournalState.MaxReason)) return Refuse(JournalCode.Invalid, $"Why a go was interrupted is said in a few words on one line (at most {JournalState.MaxReason} characters).");
        return Change(how, "endInvocation", new JsonObject { ["reservation"] = reservation, ["state"] = state, ["evidenceId"] = evidenceId, ["evidence"] = evidence }, s =>
        {
            if (s.Invocation(reservation) is not { } kept) return No(JournalCode.Unknown, "No go is reserved under that id.");
            if (kept.State == state && (state == InvocationState.Interrupted || (kept.EvidenceId, kept.Evidence) == (evidenceId, evidence))) return Same(reservation);
            var allowed = kept.State == InvocationState.Started || kept.State == InvocationState.Reserved && state == InvocationState.Interrupted;
            if (!allowed) return No(JournalCode.WrongState, $"The go is {kept.State}: it doesn't go from there to {state}.", reservation);
            var next = kept with { State = state, EvidenceId = evidenceId, Evidence = evidence, Why = why };
            return next.Problem is { } problem ? No(JournalCode.Invalid, JournalSecrets.Unquoted(problem, next.ToJson()), reservation) : To(With(s, next), reservation);
        });
    }

    // ---------------------------------------------------------------- forgetting, and what a recovery lost

    /// <summary>
    /// Drops something that is settled (an action with nothing left to do, a repair that ended, a go that ended, a
    /// watch that stopped), to keep the journal within its limits. What is not settled is never dropped: forgetting
    /// it would let it be done again.
    /// </summary>
    /// <remarks>
    /// Something of it stays, so that it is never issued again (<see cref="JournalCode.Forgotten"/>), and how much
    /// goes by what it guards:
    /// <list type="bullet">
    /// <item>An action and a repair guard something done outside LlamaTree (a push or a comment; a child run that
    /// changes a pull request). What stays of each is a mark (<see cref="JournalState.Mark"/>): 48 characters, with
    /// no run to go with. The same operation and the same request are refused ever after, and neither their ids nor
    /// a repair's child run are used for anything else. Up to <see cref="JournalState.MaxGone"/> of each are
    /// kept.</item>
    /// <item>A go of a driver is local: it guards one need of one run. What stays is its id, its need, what it ended
    /// as and its run (<see cref="JournalState.Forgotten"/>), up to <see cref="JournalState.MaxForgotten"/>, and it
    /// goes when its run is over and someone says so (<see cref="ForgetRun"/>).</item>
    /// <item>Of a watch nothing stays. Forgetting one is the person's (<see cref="JournalCode.PersonOnly"/>): a
    /// watch that is stopped is set going only by the person, and forgetting it and keeping it anew would be a way
    /// round that.</item>
    /// </list>
    /// At a limit nothing more of that kind is forgotten (<see cref="JournalCode.Full"/>) and nothing remembered is
    /// dropped to make room. That is not for ever: the refusal names the way out, which for goes is
    /// <see cref="ForgetRun"/> and for all three is the person's <see cref="ClearForgotten"/>.
    /// </remarks>
    /// <param name="kind"><see cref="ActionIntent.Record"/>, <see cref="RepairIntent.Record"/>, <see cref="AppInvocation.Record"/> or <see cref="WatchRecord"/>.</param>
    public JournalAnswer Forget(string kind, string id, JournalWrite? how = null)
    {
        if (kind is not (ActionIntent.Record or RepairIntent.Record or AppInvocation.Record or WatchRecord)) return Refuse(JournalCode.Invalid, "That is not a kind of thing the journal keeps and can forget.");
        if (kind == WatchRecord && how?.Actor != ReferenceActor.Person) return Refuse(JournalCode.PersonOnly, "Forgetting a watch is the person's: once forgotten it could be kept anew and set going, which for a stopped watch only the person does. Nothing was changed.");
        return Change(how, "forget", new JsonObject { ["kind"] = kind, ["id"] = id }, s =>
        {
            string? mark = null;
            Tombstone? left = null;
            bool? settled = null;
            switch (kind)
            {
                case ActionIntent.Record when s.Action(id) is { } a:
                    // Settled, or given up by the person: nothing is left to be done about it either way.
                    (settled, mark) = (JournalNext.Of(a) == JournalNext.Nothing || s.Abandoned(id), JournalState.Mark(kind, id, a.Payload, null));
                    break;
                case RepairIntent.Record when s.Repair(id) is { } r:
                    (settled, mark) = (!Outstanding(r), JournalState.Mark(kind, id, r.Request, r.ChildRunId));
                    break;
                case AppInvocation.Record when s.Invocation(id) is { } i:
                    (settled, left) = (i.State is InvocationState.Finished or InvocationState.Interrupted, new Tombstone(kind, id, i.Need, i.State, i.InvocationId, i.RunId));
                    break;
                case WatchRecord when s.Watch(id) is { } w:
                    settled = w.State == WatchState.Stopped;
                    break;
            }
            if (settled == null) return No(JournalCode.Unknown, "Nothing of that kind is kept under that id.");
            if (settled == false) return No(JournalCode.WrongState, "It is not settled. Only what has nothing left to be done about it is forgotten.", id);
            if (left != null && s.Forgotten.Count >= JournalState.MaxForgotten)
                return No(JournalCode.Full, $"The journal remembers {JournalState.MaxForgotten} goes it forgot, which is as many as it may, and none is dropped to make room: each keeps a go from being run twice. They go with their runs: say which runs are over (ForgetRun), or the person clears them (ClearForgotten).", id);
            if (mark != null && (kind == ActionIntent.Record ? s.GoneActions : s.GoneRepairs).Count >= JournalState.MaxGone)
                return No(JournalCode.Full, $"The journal remembers {JournalState.MaxGone} forgotten things of this kind, which is as many as it may, and none is dropped to make room: each keeps something from being done twice on a host. The way out is the person's: ClearForgotten, which says what is given up.", id);
            var next = kind switch
            {
                ActionIntent.Record => s with { Actions = [.. s.Actions.Where(a => a.OperationId != id)], Sent = [.. s.Sent.Where(n => n.OperationId != id)] },
                RepairIntent.Record => s with { Repairs = [.. s.Repairs.Where(r => r.IntentId != id)], Starts = [.. s.Starts.Where(x => x.IntentId != id)] },
                AppInvocation.Record => s with { Invocations = [.. s.Invocations.Where(i => i.Reservation != id)] },
                _ => s with { Watches = [.. s.Watches.Where(w => w.Link.Fingerprint != id)] },
            };
            if (mark != null) next = kind == ActionIntent.Record ? next with { GoneActions = [.. s.GoneActions, mark] } : next with { GoneRepairs = [.. s.GoneRepairs, mark] };
            return To(left == null ? next : next with { Forgotten = [.. s.Forgotten, left] }, id);
        });
    }

    /// <summary>
    /// A run is over, and whoever knows that (the host, when the run ended or was removed; the person) says so:
    /// everything the journal has of the run's goes of a driver is dropped, the ended goes and what was remembered
    /// of the forgotten ones. Nothing is left to guard: no go is reserved for a run that is over.
    /// </summary>
    /// <remarks>
    /// Refused (<see cref="JournalCode.WrongState"/>) while a go of the run is reserved or started: a run with a go
    /// still to end is not over, and that go is ended first (<see cref="EndInvocation"/>). The journal takes the
    /// caller's word that the run is over; it does not read runs. Said again, nothing changes.
    /// </remarks>
    public JournalAnswer ForgetRun(string runId, JournalWrite? how = null)
    {
        if (!FactRules.Id(runId)) return Refuse(JournalCode.Invalid, "A run is named by its id.");
        return Change(how, "forgetRun", new JsonObject { ["run"] = runId }, s =>
        {
            if (s.Invocations.FirstOrDefault(i => i.RunId == runId && i.State is InvocationState.Reserved or InvocationState.Started && i.RunId == runId) is { } open)
                return No(JournalCode.WrongState, $"The go {open.Reservation} of that run is {open.State}: the run is not over while a go of it is still to end. End it first.", open.Reservation);
            bool Its(Tombstone t) => t.Kind == AppInvocation.Record && t.Run == runId;
            if (!s.Invocations.Any(i => i.RunId == runId) && !s.Forgotten.Any(Its)) return Same(runId);
            return To(s with { Invocations = [.. s.Invocations.Where(i => i.RunId != runId)], Forgotten = [.. s.Forgotten.Where(t => !Its(t))] }, runId);
        });
    }

    /// <summary>
    /// The person clears what the journal remembers of the forgotten things of one kind, when that is full or for a
    /// reason of the person's own. Only the person (<see cref="JournalCode.PersonOnly"/>), saying why on one line;
    /// when, how many and why are kept (<see cref="JournalState.Cleared"/>, <see cref="JournalState.Clearings"/>).
    /// </summary>
    /// <remarks>
    /// What is given up is said in the answer (<see cref="JournalAnswer.Message"/>), for the person to be shown: from
    /// then on the journal no longer knows those operations, requests or needs, so one of them asked for again is
    /// kept as new. For an action that means it could be sent again, and for a repair that a second child could be
    /// made, should anything still ask for one of them; nothing that is kept and not forgotten is touched.
    /// </remarks>
    /// <param name="kind"><see cref="ActionIntent.Record"/>, <see cref="RepairIntent.Record"/> or <see cref="AppInvocation.Record"/>.</param>
    public JournalAnswer ClearForgotten(string kind, string why, JournalPerson by, JournalWrite? how = null) => ClearForgotten(kind, why, (how ?? new JournalWrite()) with { Actor = by == null ? ReferenceActor.Host : ReferenceActor.Person }, 0);

    private JournalAnswer ClearForgotten(string kind, string why, JournalWrite how, int shape)
    {
        if (how.Actor != ReferenceActor.Person) return Refuse(JournalCode.PersonOnly, "Clearing what the journal remembers of the forgotten is the person's to say: it is what keeps things from being done twice. Nothing was changed.");
        if (kind is not (ActionIntent.Record or RepairIntent.Record or AppInvocation.Record)) return Refuse(JournalCode.Invalid, "What is remembered of the forgotten is of actions, of repairs or of goes of a driver.");
        if (SecretWords(why)) return SensitiveAnswer;
        if (!Line(why, JournalState.MaxReason)) return Refuse(JournalCode.Invalid, $"Why it is cleared is said in a few words on one line (at most {JournalState.MaxReason} characters).");
        var count = 0;
        var answer = Change(how, "clearForgotten", null, s =>
        {
            count = s.Forgotten.Count(t => t.Kind == kind) + (kind == ActionIntent.Record ? s.GoneActions.Count : kind == RepairIntent.Record ? s.GoneRepairs.Count : 0);
            if (count == 0) return Same(kind);
            var next = s with { Forgotten = [.. s.Forgotten.Where(t => t.Kind != kind)], Cleared = new ClearNote(Now, kind, count, why), Clearings = s.Clearings + 1 };
            return To(kind == ActionIntent.Record ? next with { GoneActions = [] } : kind == RepairIntent.Record ? next with { GoneRepairs = [] } : next, kind);
        });
        if (!answer.Ok || answer.Replayed) return answer;
        var lost = kind switch
        {
            ActionIntent.Record => "Should one of those operations be asked for again, it is kept as new and could be sent again.",
            RepairIntent.Record => "Should one of those repairs be asked for again, it is reserved as new and a second child run could be made for it.",
            _ => "Should one of those needs be asked for again, a go for it is reserved as new and could run again.",
        };
        return answer with { Message = $"What the journal remembered of {count} forgotten things of the kind {kind} was cleared, on the person's word, and that is kept. {lost}" };
    }

    /// <summary>
    /// After a recovery (or a start afresh): which repairs the runs hold. Whoever starts repairs reads every run's
    /// linked children (<see cref="RunReferences.Children"/>) and gives them here; until then nothing is reserved.
    /// One the journal doesn't have is taken as the run has it: ended, it is remembered as forgotten and never
    /// reserved again; not ended, it is reserved again only under the very ids the run has, so that its child is
    /// the run with the id that was reserved for it (looked for before one is made, as always). One the journal has
    /// as reserved or started and its run has as ended is ended here as the run has it: the copy the journal was
    /// brought back from may be from before the person stopped it.
    /// </summary>
    /// <remarks>
    /// Refused whole (<see cref="JournalCode.Full"/>) when the runs hold more outstanding repairs than a journal
    /// holds at once, or more ended ones than it remembers; neither lasts: repairs end, and the person can clear
    /// what is remembered (<see cref="ClearForgotten"/>). The refusal says which.
    /// </remarks>
    public JournalAnswer Reconcile(IEnumerable<ChildRef> linked, JournalWrite? how = null, JournalPerson? noRepairs = null)
    {
        _ = noRepairs;   // a shape only as yet (third review)
        var children = linked.ToList();
        if (children.Any(c => Secret(c.ChildRunId, c.IntentId) || Secret(c.Reservations.ToArray()))) return SensitiveAnswer;
        if (children.Any(c => c.Problem != null || !RepairOutcome.All.Contains(c.Outcome))) return Refuse(JournalCode.Invalid, "A repair a run holds is given as the run has it: whole, and standing somewhere a repair stands.");
        return Change(how, "reconcile", new JsonObject { ["children"] = new JsonArray([.. children.OrderBy(c => c.IntentId, StringComparer.Ordinal).Select(c => (JsonNode)$"{c.IntentId}\n{c.ChildRunId}\n{c.Request}\n{c.Outcome}")]) }, s =>
        {
            if (!s.Unreconciled) return Same(null);
            var (gone, seen, repairs) = (s.GoneRepairs.ToList(), s.Seen.ToList(), s.Repairs.ToList());
            var known = new HashSet<string>(gone, StringComparer.Ordinal);
            foreach (var c in children)
            {
                var ended = c.Outcome is not (RepairOutcome.Reserved or RepairOutcome.Started);
                if (s.Repair(c.IntentId) is { } kept)
                {
                    // The run's word for how its own repair ended, where the journal's copy still has it outstanding.
                    if (ended && Outstanding(kept) && kept.Request == c.Request)
                        repairs = [.. repairs.Select(r => r.IntentId != kept.IntentId ? r : r with { Outcome = c.Outcome, Superseded = c.Outcome == RepairOutcome.Superseded ? "The run that holds it has it as superseded." : null })];
                    continue;
                }
                if (s.Forgotten.Concat(seen).Any(t => t.Kind == RepairIntent.Record && t.Id == c.IntentId)) continue;
                if (!ended) seen.Add(new Tombstone(RepairIntent.Record, c.IntentId, c.Request, c.Outcome, c.ChildRunId));
                else if (known.Add(JournalState.Mark(RepairIntent.Record, c.IntentId, c.Request, c.ChildRunId))) gone.Add(JournalState.Mark(RepairIntent.Record, c.IntentId, c.Request, c.ChildRunId));
            }
            if (seen.Count > JournalState.MaxRepairs)
                return No(JournalCode.Full, $"The runs hold {seen.Count} outstanding repairs the journal doesn't have, and it holds {JournalState.MaxRepairs} at once. Nothing was taken, and nothing is reserved. End or stop repairs in their runs, and ask again.");
            if (gone.Count > JournalState.MaxGone)
                return No(JournalCode.Full, $"With the ended repairs the runs hold, the journal would remember more forgotten repairs than it may ({JournalState.MaxGone}). Nothing was taken, and nothing is reserved. The way out is the person's (ClearForgotten for repairs, which says what is given up); then ask again.");
            return To(s with { GoneRepairs = gone, Seen = seen, Repairs = repairs, Unreconciled = false }, null);
        });
    }

    /// <summary>
    /// The person has seen that the journal was recovered (or started afresh): <see cref="JournalState.Recovered"/> is
    /// cleared. Not before the runs were asked what they hold (<see cref="Reconcile"/>), and not by anyone else. The
    /// watches a recovery held back stay held until the person sets each going again (<see cref="Watch"/>).
    /// </summary>
    public JournalAnswer Acknowledge(JournalPerson by, JournalWrite? how = null) => Acknowledge((how ?? new JournalWrite()) with { Actor = by == null ? ReferenceActor.Host : ReferenceActor.Person }, 0);

    private JournalAnswer Acknowledge(JournalWrite how, int shape)
    {
        if (how.Actor != ReferenceActor.Person) return Refuse(JournalCode.PersonOnly, "That the journal was recovered is the person's to have seen. Nothing was changed.");
        return Change(how, "acknowledge", new JsonObject(), s =>
            s.Recovered == null ? Same(null)
            : s.Unreconciled ? No(JournalCode.Recovering, ReconcileFirst)
            : To(s with { Recovered = null }, null));
    }

    /// <summary>
    /// For a journal neither copy of which can be read, on a person's word: both files are kept under other names,
    /// and an empty journal is started that says what happened. Its revision and the number its leases start from
    /// are taken from the time of day, so that nothing decided on, or held under, the journal that was lost is ever
    /// taken for something in this one. Like a recovery, it reserves nothing until the runs were asked what they
    /// hold (<see cref="Reconcile"/>). Refused for a journal that can be read, and for one a newer LlamaTree wrote.
    /// </summary>
    public JournalAnswer StartAfresh(string why, JournalPerson by)
    {
        _ = by;   // a shape only as yet (third review)
        if (SecretWords(why)) return SensitiveAnswer;
        if (!Line(why, JournalState.MaxReason)) return Refuse(JournalCode.Invalid, $"Why the journal is started afresh is said in a few words on one line (at most {JournalState.MaxReason} characters).");
        var from = Math.Max(Now.Ticks, 1);
        return Change(null, "afresh", null, _ => To(JournalState.Empty with
        {
            Revision = from, Epoch = from, Unreconciled = true,
            Recovered = $"The journal was started afresh: neither it nor the copy before it could be read, and both were set aside. What had been sent or started before isn't known here. Said why: {why}",
        }, null), afresh: true);
    }
}
