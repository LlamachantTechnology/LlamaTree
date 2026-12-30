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
/// passed, and no other way: the time of day decides nothing. A clock set backwards or forwards therefore frees
/// nothing early and holds nothing longer than one length of watching; a window that only just opened waits one
/// length before it takes a lease it did not see run out, unless it is the very holder started again
/// (<see cref="Acquire"/>).</para>
/// <para>What is the person's to do is done with a <see cref="JournalPerson"/>, which only the window's own
/// controls make, and with nothing else: the name "person" in a request is refused. And what is done on a host or
/// started for a pull request (sending an action, starting a repair's child, starting a driver's go, keeping a
/// watched link's cursors) is done only under a lease and, where there is a watch, for that watch as it is kept:
/// refused without, and refused while the person has it paused, stopped or forgotten.</para>
/// <para>The file says which project's journal it is, and one that says another's is neither read nor written
/// here (<see cref="JournalCode.OtherProject"/>). How far the journal was last seen to have got is noted outside
/// its folder (the constructor's <c>seenFolder</c>), so files that are gone, or both put back from an earlier
/// time, are found to be so and recovered from. Without anything outside the folder that can't be told; and
/// should the note be lost along with the journal, or put back with it, it is not told either.</para>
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

    private readonly string _folder, _project, _seenFolder;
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
    }

    /// <summary>What is added to "engineering-journal" for the folder the last-seen notes are kept in when no other is given: beside the journals, and in none of their folders.</summary>
    public const string SeenFolderName = "engineering-journal-seen";

    /// <param name="dataFolder">The profile's data folder.</param>
    /// <param name="project">The project's key (<see cref="ProjectKey"/>): a name, never a path.</param>
    /// <param name="lockWait">How long a change waits for another window or process to finish its own; five seconds when not said.</param>
    /// <param name="seenFolder">
    /// Where the note of how far this journal was last seen to have got is kept (its revision, the number its leases
    /// had reached and a digest of its file, per project key): a folder kept with the host's own data and outside
    /// the journal's. By it a journal that is gone, or whose files were both put back from an earlier time, is
    /// known for that and recovered from, instead of being taken for one that is empty or current. Not said, it is
    /// <see cref="SeenFolderName"/> in the data folder: that tells a journal's folder being lost or put back, and
    /// not the whole data folder being; the further from the journal it is kept, the more it tells.
    /// </param>
    public EngineeringJournal(string dataFolder, string project, TimeProvider? time = null, JournalFiles? files = null, TimeSpan? lockWait = null, string? seenFolder = null, JournalSeal? seal = null)
    {
        if (!FactRules.Name(project) || project.Contains("..")) throw new ArgumentException("A project's journal is named by a key, not by a path.", nameof(project));
        _project = project;
        _seenFolder = seenFolder ?? System.IO.Path.Combine(dataFolder, SeenFolderName);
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

    /// <summary>
    /// The key of the repository <paramref name="repository"/> is in, given only when that is the repository whose
    /// main checkout the host knows to be <paramref name="mainCheckout"/>: a folder with a Git folder of its own at
    /// its top. This is the one to call with a folder that work under test could have changed (a worktree a worker
    /// writes in, a folder inside a checkout): a ".git" made or rewritten there leads to another repository or to
    /// none, and the answer is then that there is no journal to go by, never another journal.
    /// </summary>
    /// <exception cref="JournalUnavailableException">The folder is not shown to be of that repository now.</exception>
    public static string ProjectKey(string repository, string mainCheckout)
    {
        var key = ProjectKey(repository);
        if (JournalPaths.MainCheckout(mainCheckout, out var why) is not { } main)
            throw new JournalUnavailableException($"{why} So the repository's main checkout can't be gone by, and there is no journal to go by until it can.");
        if (OperatingSystem.IsWindows()) main = main.ToLowerInvariant();
        if (key != Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(main)))[..24])
            throw new JournalUnavailableException("The folder is not shown to belong to the repository whose main checkout the host knows: its Git files lead somewhere else. There is no journal to go by for it, and none is made under another name.");
        return key;
    }

    /// <summary><see cref="ProjectKey"/> as an answer: false, with why in words, when there is no journal to go by now (<see cref="JournalCode.Unavailable"/>).</summary>
    public static bool TryProjectKey(string repository, string mainCheckout, out string? key, out string? why)
    {
        try
        {
            (key, why) = (ProjectKey(repository, mainCheckout), null);
            return true;
        }
        catch (JournalUnavailableException ex)
        {
            (key, why) = (null, ex.Message);
            return false;
        }
    }

    // Shapes only as yet (fourth review): not answered.
    public static readonly TimeSpan PersonActFor = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan AskedFor = TimeSpan.FromMinutes(10);
    public JournalAnswer EndWatch(string link, string why, JournalPerson by, bool forget = false, long? expected = null) => Refuse(JournalCode.Invalid, "Not answered yet.");
    public JournalAnswer WatchesKnown(JournalPerson by) => Refuse(JournalCode.Invalid, "Not answered yet.");
    public JournalAnswer ResetLease(string name, JournalPerson by) => Refuse(JournalCode.Invalid, "Not answered yet.");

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

    /// <summary>One of the journal's two files as it was read, and a digest of its bytes.</summary>
    private sealed record FileRead(FactRead<JournalState> Read, string Sha);

    /// <summary>How far the journal was last seen to have got, as the note kept outside its folder has it.</summary>
    private sealed record JournalSeen(long Revision, long Epoch, string Digest);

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
    /// <remarks>
    /// The revision and the leases' number go past both what the copy has and what the journal was last seen at
    /// (<paramref name="seen"/>), so that neither is ever used twice. Where more than the one change is lost (the
    /// files are behind what was last seen: <paramref name="more"/>), whole operations may be: kept, sent, settled
    /// and forgotten since. From then on the journal does not know which operations were ever sent
    /// (<see cref="JournalState.AfreshAt"/>), and the host is asked about each before it is kept.
    /// </remarks>
    private static JournalState Recovered(JournalState copy, string why, JournalSeen? seen = null, bool more = false, string from = "the copy before it")
    {
        var revision = Math.Max(copy.Revision + 2, (seen?.Revision ?? 0) + 1);
        more |= seen != null && seen.Revision > copy.Revision + 1;
        return copy with
        {
            Revision = revision,
            Epoch = Math.Max(copy.Epoch, seen?.Epoch ?? 0) + 1,
            // The lost change may have been the person pausing or stopping a watch, or allowing it less: none goes on by itself.
            Watches = [.. copy.Watches.Select(w => w.State is WatchState.Watching or WatchState.Paused ? w with { State = WatchState.Held, Why = HeldBack } : w)],
            // It may have been a repair being reserved, which a run then holds and this copy has never heard of: none is reserved until the runs were asked.
            Unreconciled = true,
            Actions = [.. copy.Actions.Select(a => a.Status is DispatchStatus.Prepared or DispatchStatus.Dispatched ? a with { Status = DispatchStatus.Unknown } : a)],
            Invocations = [.. copy.Invocations.Select(i => i.State is InvocationState.Reserved or InvocationState.Started ? i with { State = InvocationState.Interrupted, Why = CutShort } : i)],
            AfreshAt = more ? copy.AfreshAt ?? revision : copy.AfreshAt,
            Recovered = Short($"The journal could not be gone by as it was found, and {from} (revision {copy.Revision}) was used. What that could not know was marked as not known: actions not settled and drivers' goes not ended.{(more ? " More than one change is lost, so which operations were ever sent is no longer known here: the host is asked about each before it is kept." : "")} Nothing begins until the runs were asked what they hold and this was seen by the person. ({why})"),
        };
    }

    /// <summary>What a journal that is gone, files and copy, is taken to be when it is known to have been there: nothing kept, nothing known of what was sent or started, and numbers that go past the ones it was last seen with.</summary>
    private static JournalState Gone(JournalSeen seen)
    {
        var revision = seen.Revision + 2;
        return JournalState.Empty with
        {
            Revision = revision, Epoch = seen.Epoch + 1, Unreconciled = true, AfreshAt = revision,
            Recovered = $"The journal's files are gone, and it was last seen at revision {seen.Revision}. Nothing it held is known here: what was sent, started or watched. Nothing begins until the runs were asked what they hold and this was seen by the person, and the host is asked about each operation before it is kept.",
        };
    }

    private static string Short(string text) => text.Length <= 1000 ? text : text[..1000] + "…";

    private FileRead? ReadFile(string path)
    {
        var bytes = _files.Read(path);
        if (bytes == null) return null;
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        string text;
        try { text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (ArgumentException) { return new FileRead(new FactRead<JournalState>(null, FactProblem.NotJson, "The engineering journal is not text."), sha); }
        return new FileRead(JournalState.Read(text), sha);
    }

    /// <summary>Why a file is not gone by, in words of the journal's own: never what a parser said of it, which can quote what the file holds.</summary>
    private static string Unreadable(FactRead<JournalState>? read) =>
        read == null ? "The journal's file is not there, and the copy before it is."
        : read.Problem == FactProblem.Fingerprint ? "The journal's file does not hold what its digest was made of: it was cut short or changed since it was written."
        : read.Problem == FactProblem.NotJson ? "The journal's file is not whole JSON: it was cut short, or is not a journal."
        : "The journal's file is not a whole journal.";

    private string SeenPath => System.IO.Path.Combine(_seenFolder, _project + ".json");

    /// <summary>How far this journal was last seen to have got; null when no note of it can be read (there is none, or it is not whole: then nothing is known from it).</summary>
    private JournalSeen? Seen()
    {
        try
        {
            if (!File.Exists(SeenPath) || JsonNode.Parse(File.ReadAllText(SeenPath)) is not JsonObject o || (string?)o["project"] != _project) return null;
            return new JournalSeen((long)o["revision"]!, (long)o["epoch"]!, (string)o["digest"]!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Notes how far the journal has got, once its file is in place. Failing to is no failure of the change: the note is then behind, which says nothing false.</summary>
    private void NoteSeen(JournalSeen seen)
    {
        try
        {
            if (!Directory.Exists(_seenFolder)) _files.MakeFolder(_seenFolder);
            var temp = SeenPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, new JsonObject { ["project"] = _project, ["revision"] = seen.Revision, ["epoch"] = seen.Epoch, ["digest"] = seen.Digest }.ToJsonString());
            try { File.Move(temp, SeenPath, overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Drop(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>What the note a replace left says the copy is, when it could not finish: a digest of the file it moved to the copy's name. Null when there is no note.</summary>
    private string? MovedNote()
    {
        try { return File.Exists(Path + JournalFiles.MovedName) ? File.ReadAllText(Path + JournalFiles.MovedName).Trim() : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A whole file, gone by as the journal unless it is behind what the journal was last seen to be, or is not the file that was last seen at its revision.</summary>
    private static Loaded Current(JournalState state, string sha, JournalSeen? seen)
    {
        if (seen == null || state.Revision > seen.Revision || state.Revision == seen.Revision && sha == seen.Digest) return new Loaded(state, null, null, false);
        var why = state.Revision < seen.Revision
            ? $"The journal's files are older (revision {state.Revision}) than the journal was last seen to be (revision {seen.Revision}): they were put back from an earlier time."
            : $"The journal's file is at the revision the journal was last seen at ({state.Revision}) and is not the file that was written then.";
        return new Loaded(Recovered(state, why, seen, more: true, from: "the file that is there"), null, null, true);
    }

    private Loaded Load()
    {
        // Before the files: a writer can then only have taken the journal further than this says, never left it behind.
        var seen = Seen();
        var main = ReadFile(Path);
        if (main?.Read.Problem == FactProblem.Newer) return new Loaded(JournalState.Empty, JournalCode.Newer, main.Read.Why, false);
        var copy = ReadFile(Backup);
        // A whole journal that says it is another project's is not this one's, wherever it came from: neither read nor written over.
        if ((main?.Read.Value?.Project ?? _project) != _project || (copy?.Read.Value?.Project ?? _project) != _project)
            return new Loaded(JournalState.Empty, JournalCode.OtherProject,
                "The files in this project's journal folder say they are another project's journal. They are not gone by and not written over; put this project's own back, or a person says to start afresh.", false);
        if (main?.Read.Value is { } state)
        {
            // The copy is the journal as it was before the last change, so it is never ahead of the file. A whole
            // file that is behind its copy was put back from an earlier time (a restore, a sync): what it says was
            // kept and unsent may have been sent since. It is not gone on from; the copy is, as after any loss.
            if (copy?.Read.Value is { } ahead && ahead.Revision > state.Revision)
                return new Loaded(Recovered(ahead, $"The journal's file is older (revision {state.Revision}) than the copy before it (revision {ahead.Revision}): it was put back from an earlier time.", seen), null, null, true);
            if (copy?.Read.Value is { } beside && beside.Revision == state.Revision && beside.ToText() != state.ToText())
                return new Loaded(Recovered(state, $"The journal's file and the copy before it are both revision {state.Revision} and say different things.", seen), null, null, true);
            return Current(state, main.Sha, seen);
        }
        // Neither there: a project nothing was kept for yet, unless it is known that something was.
        if (main == null && copy == null) return seen is { Revision: > 0 } ? new Loaded(Gone(seen), null, null, true) : new Loaded(JournalState.Empty, null, null, false);
        if (copy?.Read.Problem == FactProblem.Newer) return new Loaded(JournalState.Empty, JournalCode.Newer, copy.Read.Why, false);
        // A replace that moved the file to the copy's name and could neither finish nor move it back left a note of
        // that, which says which file it moved: while the copy is that very file, it is the journal as it stands.
        // A note beside any other copy says nothing of it.
        if (main == null && copy?.Read.Value is { } moved && MovedNote() == copy.Sha) return Current(moved, copy.Sha, seen);
        var why = Unreadable(main?.Read);
        if (copy?.Read.Value is { } before) return new Loaded(Recovered(before, why, seen), null, null, true);
        return new Loaded(JournalState.Empty, JournalCode.Damaged,
            $"Neither the engineering journal nor the copy before it can be read, so what was under way isn't known. Nothing is written to it until a person says to start afresh. ({why})", false);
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
        if (how.Actor == ReferenceActor.Person && how.By == null)
            return Refuse(JournalCode.PersonOnly, "Being the person is not said by a name: it is what the window's own controls make when the person acts (JournalPerson). Nothing was changed.");
        if (how.By != null && how.Actor is not (null or ReferenceActor.Person)) return Refuse(JournalCode.Invalid, "A change the person makes is asked for as the person's, and as nobody else's.");
        if (how.RequestId != null && how.Actor == null) return Refuse(JournalCode.Invalid, "A request id says nothing without who asks: the same id from someone else is another request.");
        if (how.Actor != null && !Plain(how.Actor, JournalState.MaxName) || how.RequestId != null && !Plain(how.RequestId, JournalState.MaxName))
            return Refuse(JournalCode.Invalid, $"Who asks and the request's id are each a name of at most {JournalState.MaxName} characters.");
        if (how.Watch != null && !FactRules.Id(how.Watch)) return Refuse(JournalCode.Invalid, "The watch a change is made for is named by its link's fingerprint.");
        return null;
    }

    /// <summary>Whether a change is the person's own: asked for with what the window's controls made when the person acted, and no other way.</summary>
    private static bool ByPerson(JournalWrite? how) => how?.By != null;

    /// <summary>How a change that only the person makes is asked for.</summary>
    private static JournalWrite As(JournalPerson by, JournalWrite? how) => (how ?? new JournalWrite()) with { Actor = ReferenceActor.Person, By = by };

    private static readonly JournalAnswer NotThePerson = Refuse(JournalCode.PersonOnly, "This is the person's to say, with what the window's own controls made when the person acted. Nothing was changed.");

    private static readonly JournalAnswer PersonalAnswer = Refuse(JournalCode.Sensitive, "Something given looks like a path, or has this account's name in it. Neither is kept in the journal: name it in words of LlamaTree's own.");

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
        // Whose journal it is, is said in the file: one that turns up in another project's folder is known for that.
        var bytes = Encoding.UTF8.GetBytes((state with { Project = _project }).ToText());
        try
        {
            _files.Write(temp, bytes);
            _files.Replace(temp, Path, Backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Drop(temp);
            throw;
        }
        NoteSeen(new JournalSeen(state.Revision, state.Epoch, Convert.ToHexStringLower(SHA256.HashData(bytes))));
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
            if (Directory.Exists(_seenFolder))
                foreach (var left in Directory.GetFiles(_seenFolder, _project + ".json.*.tmp")) Drop(left);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Why a change made for a watch is not made: the person paused, stopped or forgot that watch, or a recovery holds it. Null when nothing stands in its way.</summary>
    private static (string Code, string Message)? Fenced(JournalState s, string watch) => s.Watch(watch) switch
    {
        null when s.GoneWatches.Contains(watch) => (JournalCode.ForgottenByPerson, "The person forgot this watch: it was stopped and then removed. Nothing was changed for it: whoever reads for it stops for good."),
        { State: WatchState.Paused, By: ReferenceActor.Person } => (JournalCode.PausedByPerson, "The person paused this watch. Nothing was changed for it: whoever reads for it stops now, and only the person sets it going again."),
        { State: WatchState.Stopped, By: ReferenceActor.Person } => (JournalCode.StoppedByPerson, "The person stopped this watch. Nothing was changed for it: whoever reads for it stops now, and only the person sets it going again."),
        { State: WatchState.Held } or { PersonOnly: true } => (JournalCode.PersonOnly, "This watch was held back when the journal was recovered. Nothing was changed for it: only the person sets it going again."),
        _ => null,
    };

    /// <summary>
    /// Why something that is done only under a lease and for a watch that is kept is not done: no lease is acted
    /// under, no watch is named, the watch is not kept, or the person paused, stopped or forgot it (or a recovery
    /// holds it). Null when nothing stands in its way. Whether the lease is still the caller's own is checked before,
    /// as for every change under one.
    /// </summary>
    private static Step? Unfenced(JournalState s, JournalWrite? how, string? watch, string what, bool needsWatch = true)
    {
        if (how?.Under == null) return No(JournalCode.Unfenced, $"{what} is done only by the holder of a lease, acting under it. Nothing was changed.");
        if (watch == null) return needsWatch ? No(JournalCode.Unfenced, $"{what} is done for a watch that is kept, and the watch is named (its link's fingerprint). Nothing was changed.") : null;
        if (Fenced(s, watch) is { } fence) return No(fence.Code, fence.Message, watch);
        return s.Watch(watch) == null ? No(JournalCode.Unknown, "No watch is kept for that link: nothing is done for a pull request that is not watched. Nothing was changed.", watch) : null;
    }

    /// <summary>The watch a cursor is of, going by its name: a kept watch whose link's fingerprint is in the name, as it is or with its colon written as a dot. Null when it is of none.</summary>
    private static string? WatchOf(JournalState s, string cursor) =>
        s.Watches.Select(w => w.Link.Fingerprint).Concat(s.GoneWatches).FirstOrDefault(f => cursor.Contains(f, StringComparison.Ordinal) || cursor.Contains(f.Replace(':', '.'), StringComparison.Ordinal));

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
                if (loaded.Problem is not (JournalCode.Damaged or JournalCode.OtherProject)) return Refuse(JournalCode.WrongState, "The journal can be read. Starting afresh is for one that can't be, and would forget what this one holds.", revision);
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
            if (how?.Watch is { } watch && !ByPerson(how) && Fenced(state, watch) is { } fence) return Refuse(fence.Code, fence.Message, revision, watch);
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

    /// <summary>
    /// Whether <paramref name="lease"/> may be taken from its holder now: only when this window has itself watched
    /// it, unchanged, for its whole length by the count of time passed. The time of day decides nothing.
    /// </summary>
    private bool RanOut(LeaseEntry lease)
    {
        var (now, ttl) = (_time.GetTimestamp(), TimeSpan.FromSeconds(lease.TtlSeconds));
        lock (_watched)
        {
            _watched.TryGetValue(lease.Name, out var seen);
            if (seen == null || seen.Epoch != lease.Epoch || seen.Renewals != lease.Renewals)
                _watched[lease.Name] = seen = new Watched { Epoch = lease.Epoch, Renewals = lease.Renewals, Since = now };
            return _time.GetElapsedTime(seen.Since, now) >= ttl;
        }
    }

    private static string Proof(string holder, string secret) => TokenDigest("lease\n" + holder + "\n" + secret);

    /// <summary>
    /// Takes the lease called <paramref name="name"/> for <paramref name="holder"/>, when nobody holds it, or
    /// whoever did was watched by this window for the lease's whole length without a sign of life, or the caller is
    /// that very holder started again (<paramref name="secret"/>). What comes back
    /// (<see cref="JournalAnswer.Lease"/>) is what the holder acts under.
    /// </summary>
    /// <remarks>
    /// A window that has not watched a lease does not take it on what the time of day says: a clock set forwards
    /// would hand it a lease its holder renewed a moment ago. It asks, is told the lease is held, and asks again;
    /// once it has seen the lease unchanged for its whole length by its own count of time passed, it takes it. So
    /// after a holder dies, another window has the lease one length later at the earliest, whatever any clock says.
    /// <para>The same holder started again need not wait that long. A holder that showed a secret when it took the
    /// lease (kept with the host's own data, never here: the journal keeps a digest of it) is known again by the
    /// same name and secret, and is given the lease at once under a new number, so that whatever its earlier start
    /// still had under way is fenced out like anyone else's. Whoever wires the window (J1) gives each window a
    /// holder's name of its own and a secret of its own, kept where only this account reads, and never one name and
    /// secret to two windows that live at once: they would take the lease from each other.</para>
    /// <para>Leases that were watched for their whole length without a sign of life are removed when another is
    /// taken or renewed, so names that nobody holds any more do not fill the journal.</para>
    /// </remarks>
    /// <param name="secret">Null, or what proves the holder is itself again after a restart: 16 to 200 characters on one line, made up at random by the host and kept with its own data.</param>
    public JournalAnswer Acquire(string name, string holder, TimeSpan ttl, string? secret = null)
    {
        if (Secret(name, holder)) return SensitiveAnswer;
        if (JournalSecrets.Personal(name) || JournalSecrets.Personal(holder, account: true)) return PersonalAnswer;
        if (!Plain(name, JournalState.MaxName) || !Plain(holder, JournalState.MaxName)) return Refuse(JournalCode.Invalid, $"A lease and its holder are each named in at most {JournalState.MaxName} characters on one line.");
        if (ttl < TimeSpan.FromSeconds(1) || ttl > TimeSpan.FromSeconds(MaxLeaseSeconds)) return Refuse(JournalCode.Invalid, "A lease lasts from a second to a day.");
        if (secret != null && (secret.Length < 16 || !Plain(secret, JournalState.MaxName))) return Refuse(JournalCode.Invalid, $"What a holder is known again by is 16 to {JournalState.MaxName} characters on one line.");
        var proof = secret == null ? null : Proof(holder, secret);
        return Change(null, "acquire", null, state =>
        {
            // Every lease is looked at, which is also how this window comes to have watched each of them.
            var dead = state.Leases.Where(RanOut).Select(l => l.Name).ToHashSet(StringComparer.Ordinal);
            if (state.Lease(name) is { } held && !dead.Contains(name) && !(proof != null && held.Proof == proof && held.Holder == holder))
                return No(JournalCode.LeaseHeld, $"{held.Holder} holds \"{name}\" and has not been seen to stop renewing it for its whole length.", name);
            var epoch = state.Epoch + 1;
            var entry = new LeaseEntry(name, holder, epoch, 0, Now, (int)Math.Ceiling(ttl.TotalSeconds), proof);
            return To(state with { Epoch = epoch, Leases = [.. state.Leases.Where(l => l.Name != name && !dead.Contains(l.Name)), entry] }, name, new JournalLease(name, holder, epoch));
        });
    }

    /// <summary>
    /// Says the holder is alive. Refused (<see cref="JournalCode.LeaseLost"/>) when the lease is no longer its own.
    /// </summary>
    /// <param name="watch">
    /// The watch the holder is reading for (its link's fingerprint), when it renews for one. The person pauses,
    /// stops and forgets a watch without the lease; this is where its holder finds out, at the latest: the renewal
    /// is refused with <see cref="JournalCode.PausedByPerson"/>, <see cref="JournalCode.StoppedByPerson"/>,
    /// <see cref="JournalCode.ForgottenByPerson"/> or (for a watch a recovery holds)
    /// <see cref="JournalCode.PersonOnly"/>, and the holder stops reading for that watch. The lease itself is not
    /// taken by that: renewed without a watch, or for another, it is renewed.
    /// </param>
    public JournalAnswer Renew(JournalLease lease, string? watch = null) => Change(new JournalWrite(Under: lease, Watch: watch), "renew", null, state =>
    {
        var kept = state.Lease(lease.Name)!;
        // The others are looked at too, and those seen to have run out are removed: names nobody holds do not stay.
        var dead = state.Leases.Where(l => l.Name != lease.Name && RanOut(l)).Select(l => l.Name).ToHashSet(StringComparer.Ordinal);
        return To(state with { Leases = [.. state.Leases.Where(l => l.Name != lease.Name && !dead.Contains(l.Name)), kept with { Renewals = kept.Renewals + 1, RenewedAt = Now }] }, lease.Name, lease);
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
    /// Who may do what, the person being whoever asks with a <see cref="JournalPerson"/> (<see cref="JournalWrite.By"/>, <see cref="JournalWrite.ByPerson"/>):
    /// <list type="bullet">
    /// <item>The person does anything, and needs no lease for it: pausing, stopping (which is also what unlinking
    /// is), setting going, allowing more or less. The holder of the watcher's lease finds out at its next write or
    /// renewal for the watch (<see cref="JournalWrite.Watch"/>, <see cref="Renew"/>).</item>
    /// <item>Anyone stops a watch, and anyone allows it less, unless the person paused or stopped it: such a watch is
    /// moved by the person alone, in no way and by nobody else (stopping a watch the person paused would make it one
    /// that was not the person's any more).</item>
    /// <item>Only the person allows a watch more than it is kept with (<see cref="Allows"/>), also while stopping or
    /// pausing it; and a watch that is not kept yet is first kept by anyone with no more than
    /// <see cref="PrPolicy.Observe"/>: leave to repair is the person's to give.</item>
    /// <item>Only the person sets going (to watching, or to paused, which goes on by itself) a watch that is
    /// stopped, whoever stopped it; a watch the person paused; and a watch a recovery held back
    /// (<see cref="WatchState.Held"/>). That a watch was held is remembered through a stop
    /// (<see cref="WatchEntry.PersonOnly"/>), so stopping it first is no way round; and only the person forgets a
    /// watch (<see cref="Forget"/>), so forgetting it and keeping it anew is none either. A watch the person forgot
    /// is remembered as forgotten (<see cref="JournalState.GoneWatches"/>) until it is kept anew, which anyone but
    /// the person does with no more than <see cref="PrPolicy.Observe"/>, as for any watch not kept yet; whoever
    /// still reads for it meanwhile is told <see cref="JournalCode.ForgottenByPerson"/>.</item>
    /// <item>LlamaTree pauses a watch that is watching, and sets going again one that LlamaTree paused.</item>
    /// </list>
    /// Refusals say whose it is: <see cref="JournalCode.PausedByPerson"/>, <see cref="JournalCode.StoppedByPerson"/>,
    /// and <see cref="JournalCode.PersonOnly"/> for everything else that is the person's.
    /// </remarks>
    public JournalAnswer Watch(PrLink link, string state, string policy, string? why = null, JournalWrite? how = null)
    {
        if (SecretWords(why) || Secret(link.ToJson())) return SensitiveAnswer;
        if (JournalSecrets.Personal(why)) return PersonalAnswer;
        if (link.Problem is { } problem) return Refuse(JournalCode.Invalid, JournalSecrets.Unquoted(problem, link.ToJson()));
        if (state == WatchState.Held || !WatchState.All.Contains(state) || !PrPolicy.All.Contains(policy)) return Refuse(JournalCode.Invalid, "A watch is set to watching, paused or stopped, under one of the policies there are.");
        if (state == WatchState.Watching != (why == null) || why != null && !Line(why, JournalState.MaxWhy))
            return Refuse(JournalCode.Invalid, $"Why a pull request is paused or stopped is said in a few words on one line (at most {JournalState.MaxWhy} characters), exactly when it is.");
        var person = ByPerson(how);
        var entry = new WatchEntry(link, state, policy, why, person ? ReferenceActor.Person : null);
        var key = link.Fingerprint;
        // What stands in the way of a change for this watch is decided here, where stopping is still anyone's.
        return Change(how == null ? null : how with { Watch = null }, "watch", new JsonObject { ["link"] = key, ["state"] = state, ["policy"] = policy, ["why"] = why }, s =>
        {
            var kept = s.Watch(key);
            // Kept (anew), it is no longer one that was forgotten.
            var gone = s.GoneWatches.Contains(key) ? [.. s.GoneWatches.Where(g => g != key)] : s.GoneWatches;
            if (person) return kept != null && (kept.State, kept.Policy, kept.Why, kept.By, kept.PersonOnly) == (state, policy, why, ReferenceActor.Person, false) ? Same(key) : To(s with { Watches = [.. s.Watches.Where(w => w.Link.Fingerprint != key), entry], GoneWatches = gone }, key);
            if (kept == null)
                return Allows(policy) > Allows(PrPolicy.Observe)
                    ? No(JournalCode.PersonOnly, "A watch is first kept with leave to repair only by the person. Nothing was kept.", key)
                    : To(s with { Watches = [.. s.Watches, entry], GoneWatches = gone }, key);
            if (kept.State == state && kept.Policy == policy && kept.Why == why) return Same(key);
            // What the person paused or stopped is the person's to move, in any way: not stopped, not allowed less, not given another reason.
            if (kept.By == ReferenceActor.Person && kept.State is WatchState.Paused or WatchState.Stopped && kept.By == ReferenceActor.Person)
                return kept.State == WatchState.Paused
                    ? No(JournalCode.PausedByPerson, "The person paused this watch. Only the person moves it from there, also to stop it; nothing was changed.", key)
                    : No(JournalCode.StoppedByPerson, "The person stopped this watch. Only the person moves it from there; nothing was changed.", key);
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
    /// Changes what a kept watch may do (<see cref="PrPolicy"/>) and nothing else of it: whether it is watching, paused
    /// or stopped, why, and whose doing that was (<see cref="WatchEntry.By"/>, <see cref="WatchEntry.PersonOnly"/>)
    /// stay as they were. So the person allows more on a watch LlamaTree paused or stopped without taking that pause
    /// or stop over, which <see cref="Watch"/> cannot do since it writes the whole entry.
    /// </summary>
    /// <param name="watch">The fingerprint of the watch's link.</param>
    /// <param name="by">
    /// The person's own act, where the person asks. Allowing a watch more than it is kept with is the person's alone
    /// (<see cref="JournalCode.PersonOnly"/> without it). Allowing it less is anyone's, also on a watch the person
    /// paused or stopped: less leave moves nothing of the person's.
    /// </param>
    /// <param name="expected">The journal's revision as the caller read it: on another, <see cref="JournalCode.StaleRevision"/>.</param>
    /// <remarks>
    /// No lease is needed, as for the person's other acts on a watch; one given in <paramref name="how"/> is held to
    /// as on any write. A watch that is not kept is <see cref="JournalCode.Unknown"/>, or
    /// <see cref="JournalCode.ForgottenByPerson"/> where the person forgot it; a policy that is the watch's already
    /// changes nothing and is answered as done.
    /// </remarks>
    public JournalAnswer SetWatchPolicy(string watch, string policy, JournalPerson? by, long? expected = null, JournalWrite? how = null)
    {
        if (string.IsNullOrEmpty(watch) || !PrPolicy.All.Contains(policy)) return Refuse(JournalCode.Invalid, "What a watch may do is one of the policies there are, for a watch named by its link's fingerprint.");
        var asked = (by != null ? As(by, how) : how ?? new JournalWrite()) with { Watch = null };
        if (expected != null) asked = asked with { Expected = expected };
        return Change(asked, "watchPolicy", new JsonObject { ["link"] = watch, ["policy"] = policy }, s =>
        {
            if (s.Watch(watch) is not { } kept)
                return s.GoneWatches.Contains(watch)
                    ? No(JournalCode.ForgottenByPerson, "The person forgot this watch. Nothing is kept of it to change.", watch)
                    : No(JournalCode.Unknown, "No such watch is kept.", watch);
            if (kept.Policy == policy) return Same(watch);
            if (Allows(policy) > Allows(kept.Policy) && by == null)
                return No(JournalCode.PersonOnly, $"The watch is kept with the policy \"{kept.Policy}\", and \"{policy}\" allows more. Only the person allows a watch more; nothing was changed.", watch);
            return To(s with { Watches = [.. s.Watches.Select(w => w.Link.Fingerprint == watch ? w with { Policy = policy } : w)] }, watch);
        });
    }

    /// <summary>
    /// Keeps where a reading got to: the host's own opaque value, with the number of the reading it came from. One
    /// that arrives after a later one is refused (<see cref="JournalCode.Late"/>), so an answer that was slow never
    /// puts an older state back.
    /// </summary>
    /// <remarks>
    /// A cursor of a watched link (one written for a watch, <see cref="JournalWrite.Watch"/>, or whose name has a
    /// kept or forgotten watch's fingerprint in it) is kept only by the holder of a lease acting under it, for a
    /// watch that is kept and that the person has not paused, stopped or forgotten: refused without the lease
    /// (<see cref="JournalCode.Unfenced"/>), and not kept by leaving the watch unsaid. The person keeps any cursor.
    /// </remarks>
    public JournalAnswer Cursor(string name, long sequence, string value, JournalWrite? how = null)
    {
        if (Secret(name, value)) return SensitiveAnswer;
        if (!Plain(name, JournalState.MaxName) || !Plain(value, JournalState.MaxCursor) || sequence < 0)
            return Refuse(JournalCode.Invalid, $"A cursor has a name of at most {JournalState.MaxName} characters, a number that is not negative and a value of at most {JournalState.MaxCursor} characters on one line.");
        return Change(how, "cursor", new JsonObject { ["name"] = name, ["sequence"] = sequence, ["value"] = value }, s =>
        {
            if (!ByPerson(how) && (how?.Watch ?? WatchOf(s, name)) is { } watch)
            {
                if (how?.Watch != null && WatchOf(s, name) is { } named && named != watch) return No(JournalCode.Invalid, "The cursor's name is of another watch than the one it is written for.", name);
                if (Unfenced(s, how, watch, "Keeping a watched link's cursor") is { } fence) return fence;
            }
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
    /// (<see cref="JournalCode.PersonOnly"/>). A holder is refused as for any write for a watch the person paused
    /// or stopped, whether it names the watch (<see cref="JournalWrite.Watch"/>) or the cursor's own name does:
    /// what is cleared for such a watch is the person's to clear, and leaving the watch unsaid is no way round. A name that was removed counts from nothing again: a cursor kept under it later is kept
    /// whatever number it has, so whoever removes one makes sure nobody still reads under it (the watch is stopped,
    /// and its writes name the watch).
    /// </remarks>
    public JournalAnswer DropCursors(IReadOnlyCollection<string> names, JournalWrite? how)
    {
        if (names.Count is 0 or > MaxDropped || names.Any(n => !Plain(n, JournalState.MaxName)))
            return Refuse(JournalCode.Invalid, $"Between one and {MaxDropped} cursors are removed at a time, each by its name of at most {JournalState.MaxName} characters.");
        if (!ByPerson(how) && how?.Under == null)
            return Refuse(JournalCode.PersonOnly, "A cursor is removed by the person, or by the holder of a lease acting under it. Nothing was changed.");
        var gone = names.ToHashSet(StringComparer.Ordinal);
        return Change(how, "dropCursors", new JsonObject { ["names"] = new JsonArray([.. gone.Order(StringComparer.Ordinal).Select(n => (JsonNode)n)]) }, s =>
        {
            if (!ByPerson(how))
                foreach (var name in gone)
                    if (WatchOf(s, name) is { } watch && s.Watch(watch) != null && Fenced(s, watch) is { } fence) return No(fence.Code, fence.Message, watch);
            return s.Cursors.Any(c => gone.Contains(c.Name)) ? To(s with { Cursors = [.. s.Cursors.Where(c => !gone.Contains(c.Name))] }, null) : Same(null);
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
    /// <para>A repair is of a pull request, and its child is started only while that pull request is watched: the
    /// watch for the repair's link has to be kept, and not paused, stopped or forgotten by the person nor held by
    /// a recovery. The journal looks that up itself, from the repair; the caller cannot leave it out.</para>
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
        if (Unfenced(s, new JournalWrite(Under: under), kept.Link, "Starting a repair's child") is { } fence) return fence;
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
    public JournalAnswer Prepare(ActionIntent intent, JournalWrite? how = null, string? link = null)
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
            // A journal that no longer knows what was sent keeps an operation only once the host was asked about that very one.
            var asked = JournalState.Mark(ActionIntent.Record, intent.OperationId, intent.Payload, null);
            if (s.AfreshAt != null && !s.Asked.Contains(asked)) return No(JournalCode.AskHost, AskFirst, intent.OperationId);
            return To(s with { Actions = [.. s.Actions, intent], Asked = s.AfreshAt == null ? s.Asked : [.. s.Asked.Where(m => m != asked)] }, intent.OperationId);
        });
    }

    private const string AskFirst = "The journal no longer knows which operations were sent: it was started afresh, was found gone or older than it was last seen, or the person cleared what it remembered. Read the host for this very operation first, and say what it has (HostSaid): only then is it kept, or known to be done.";

    /// <summary>
    /// What the host says of one operation, for a journal that no longer knows which operations were sent
    /// (<see cref="JournalState.AfreshAt"/>): asked about this very operation, the host has it (<paramref name="there"/>:
    /// what was read back of it) or doesn't (null). Not there, the operation may then be kept (<see cref="Prepare"/>),
    /// once; there, it is kept as confirmed by what was read back, and is never sent.
    /// </summary>
    /// <remarks>
    /// This is per operation and never for all at once: nothing says "the host was asked" of an operation it wasn't
    /// asked about. What is read back has to be of this action, as for <see cref="Settle"/> (for a push: the very ref
    /// at the very commit). "Not there" is the caller's word for what it read; a request sent just before the journal
    /// was lost may still be on its way, so whoever asks waits as long as the host can take before saying so. A
    /// journal that knows its operations is told nothing by "not there", and nothing is changed.
    /// </remarks>
    public JournalAnswer HostSaid(ActionIntent intent, RemoteReceipt? there, JournalWrite? how = null)
    {
        if (Secret(intent.ToJson()) || there != null && Secret(there.Name, there.Value)) return SensitiveAnswer;
        if (intent.Problem is { } problem) return Refuse(JournalCode.Invalid, JournalSecrets.Unquoted(problem, intent.ToJson()));
        if (intent.Status != DispatchStatus.Prepared) return Refuse(JournalCode.Invalid, "The operation is given as it would be kept: not sent, and nothing else.");
        var confirmed = there == null ? null : intent with { Status = DispatchStatus.Confirmed, Receipt = there };
        if (confirmed?.Problem is { } unfit) return Refuse(JournalCode.Invalid, JournalSecrets.Unquoted(unfit, confirmed.ToJson()));
        if (there != null && intent.Operation == ActionOperation.Push && (there.What, there.Name, there.Value) != (RemoteWhat.Ref, intent.Destination.Ref, intent.Commit))
            return Refuse(JournalCode.Invalid, "A push is on the host when the ref it went to is at the commit it was of, and by nothing else.");
        var asked = new JsonObject
        {
            ["operation"] = intent.OperationId, ["payload"] = intent.Payload,
            ["there"] = there == null ? null : new JsonObject { ["what"] = there.What, ["name"] = there.Name, ["value"] = there.Value },
        };
        return Change(how, "hostSaid", asked, s =>
        {
            var mark = JournalState.Mark(ActionIntent.Record, intent.OperationId, intent.Payload, null);
            if (s.Action(intent.OperationId) is { } kept)
            {
                if (kept.Payload != intent.Payload) return No(JournalCode.Conflict, "That operation is kept already, for something else. The same id is never taken for another action.", kept.OperationId);
                if (there == null || kept.Status == DispatchStatus.Confirmed && (kept.Receipt!.What, kept.Receipt.Name, kept.Receipt.Value) == (there.What, there.Name, there.Value)) return Same(kept.OperationId);
                return No(JournalCode.WrongState, $"The operation is kept, and is {kept.Status}: what became of it is said with Settle.", kept.OperationId);
            }
            if (s.Forgotten.Any(t => t.Kind == ActionIntent.Record && t.Id == intent.OperationId)) return No(JournalCode.Forgotten, "That operation was kept before, and forgotten. It is not kept a second time.", intent.OperationId);
            var marked = JournalState.Marked(s.GoneActions, ActionIntent.Record, intent.OperationId, intent.Payload, null);
            if (marked.Same) return No(JournalCode.Forgotten, "That very operation was kept before: it was settled and forgotten. It is not kept, or sent, a second time.", intent.OperationId);
            if (marked.Id) return No(JournalCode.Conflict, "That operation's id was used before, for something else, and is not used again.", intent.OperationId);
            var others = s.Asked.Where(m => m != mark).ToList();
            if (confirmed != null) return To(s with { Actions = [.. s.Actions, confirmed], Asked = others }, intent.OperationId);
            if (s.AfreshAt == null || s.Asked.Contains(mark)) return Same(intent.OperationId);
            others.Add(mark);
            return To(s with { Asked = [.. others.Skip(Math.Max(0, others.Count - JournalState.MaxAsked))] }, intent.OperationId);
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
    /// <remarks>
    /// Leave to send is given only to the holder of a lease acting under it (<see cref="JournalWrite.Under"/>), and
    /// for a watch that is kept and that the person has not paused, stopped or forgotten
    /// (<see cref="JournalWrite.Watch"/>): asked for without either, it is refused (<see cref="JournalCode.Unfenced"/>).
    /// An action says where it goes and not which linked pull request it is for, so the caller names the watch;
    /// opening a draft is the one kind there may be no watch for yet (there is no pull request to watch), and it
    /// needs the lease alone, a watch that is named for it being held to all the same. In a journal that no longer
    /// knows which operations were sent, an operation it doesn't hold is answered <see cref="JournalCode.AskHost"/>.
    /// </remarks>
    public JournalAnswer Dispatching(string operationId, JournalWrite? how = null) => Change(how, "dispatching", null, s =>
    {
        if (Unsettled(s)) return No(JournalCode.Recovering, SeenFirst);
        if (s.Action(operationId) is not { } kept)
            return s.AfreshAt != null ? No(JournalCode.AskHost, AskFirst, operationId) : No(JournalCode.Unknown, "No action is kept under that id: nothing is sent that wasn't kept first.");
        if (kept.Status != DispatchStatus.Prepared) return No(JournalCode.WrongState, $"The action is {kept.Status}, not kept and unsent. It is not sent on this: read the host for what became of it.", operationId);
        if (Unfenced(s, how, how?.Watch, "Sending an action", needsWatch: kept.Operation != ActionOperation.CreateDraft) is { } fence) return fence;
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
    public JournalAnswer Abandon(string operationId, string why, JournalPerson by, JournalWrite? how = null)
    {
        if (by == null) return NotThePerson;
        how = As(by, how);
        if (SecretWords(why)) return SensitiveAnswer;
        if (JournalSecrets.Personal(why)) return PersonalAnswer;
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
    /// <remarks>
    /// Leave to start is given only to the holder of a lease acting under it (<see cref="JournalWrite.Under"/>):
    /// asked for without, it is refused (<see cref="JournalCode.Unfenced"/>). A go is for a run and names no pull
    /// request; where it is started for one that is watched, the caller names the watch
    /// (<see cref="JournalWrite.Watch"/>), which then has to be kept and not paused, stopped or forgotten by the person.
    /// </remarks>
    public JournalAnswer BeginInvocation(string reservation, JournalWrite? how = null) => Change(how, "beginInvocation", null, s =>
        Unsettled(s) ? No(JournalCode.Recovering, SeenFirst)
        : s.Invocation(reservation) is not { } kept ? No(JournalCode.Unknown, "No go is reserved under that id: nothing is started that wasn't reserved first.")
        : kept.State != InvocationState.Reserved ? No(JournalCode.WrongState, $"The go is {kept.State}, not reserved and unstarted. It is not started on this.", reservation)
        : Unfenced(s, how, how?.Watch, "Starting a driver's go", needsWatch: false) is { } fence ? fence
        : To(With(s, kept with { State = InvocationState.Started }), reservation));

    /// <summary>
    /// Says how a go ended: finished, naming its evidence by id and fingerprint (the evidence itself is kept where
    /// evidence is kept), or interrupted, saying why. A go that was never started can only be interrupted.
    /// </summary>
    public JournalAnswer EndInvocation(string reservation, string state, string? evidenceId = null, string? evidence = null, string? why = null, JournalWrite? how = null)
    {
        if (Secret(evidenceId, evidence) || SecretWords(why)) return SensitiveAnswer;
        if (JournalSecrets.Personal(why)) return PersonalAnswer;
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
    /// <item>Of a watch its link's fingerprint stays (<see cref="JournalState.GoneWatches"/>, the newest
    /// <see cref="JournalState.MaxGoneWatches"/>) until it is kept anew, so that a window still reading for it is told
    /// it was forgotten and not merely that nothing is kept. Forgetting one is the person's
    /// (<see cref="JournalCode.PersonOnly"/>): a watch that is stopped is set going only by the person, and
    /// forgetting it and keeping it anew would be a way round that.</item>
    /// </list>
    /// At a limit nothing more of that kind is forgotten (<see cref="JournalCode.Full"/>) and nothing remembered is
    /// dropped to make room. That is not for ever: the refusal names the way out, which for goes is
    /// <see cref="ForgetRun"/> and for all three is the person's <see cref="ClearForgotten"/>.
    /// </remarks>
    /// <param name="kind"><see cref="ActionIntent.Record"/>, <see cref="RepairIntent.Record"/>, <see cref="AppInvocation.Record"/> or <see cref="WatchRecord"/>.</param>
    public JournalAnswer Forget(string kind, string id, JournalWrite? how = null)
    {
        if (kind is not (ActionIntent.Record or RepairIntent.Record or AppInvocation.Record or WatchRecord)) return Refuse(JournalCode.Invalid, "That is not a kind of thing the journal keeps and can forget.");
        if (kind == WatchRecord && !ByPerson(how)) return Refuse(JournalCode.PersonOnly, "Forgetting a watch is the person's: once forgotten it could be kept anew and set going, which for a stopped watch only the person does. Nothing was changed.");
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
            if (kind == WatchRecord)
            {
                var gone = s.GoneWatches.Where(g => g != id).Append(id).ToList();
                next = next with { GoneWatches = [.. gone.Skip(Math.Max(0, gone.Count - JournalState.MaxGoneWatches))] };
            }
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
    /// then on the journal no longer knows those operations, requests or needs. For actions that is said in the
    /// journal (<see cref="JournalState.AfreshAt"/>): from then on an operation it doesn't hold is kept only once the
    /// host was asked about that very operation (<see cref="HostSaid"/>), so none is sent a second time on the
    /// journal's not remembering it. For a repair it means a second child could be made, and for a go that it could
    /// run again, should anything still ask for one of them; nothing that is kept and not forgotten is touched.
    /// </remarks>
    /// <param name="kind"><see cref="ActionIntent.Record"/>, <see cref="RepairIntent.Record"/> or <see cref="AppInvocation.Record"/>.</param>
    public JournalAnswer ClearForgotten(string kind, string why, JournalPerson by, JournalWrite? how = null)
    {
        if (by == null) return NotThePerson;
        how = As(by, how);
        if (JournalSecrets.Personal(why)) return PersonalAnswer;
        if (kind is not (ActionIntent.Record or RepairIntent.Record or AppInvocation.Record)) return Refuse(JournalCode.Invalid, "What is remembered of the forgotten is of actions, of repairs or of goes of a driver.");
        if (SecretWords(why)) return SensitiveAnswer;
        if (!Line(why, JournalState.MaxReason)) return Refuse(JournalCode.Invalid, $"Why it is cleared is said in a few words on one line (at most {JournalState.MaxReason} characters).");
        var count = 0;
        var answer = Change(how, "clearForgotten", null, s =>
        {
            count = s.Forgotten.Count(t => t.Kind == kind) + (kind == ActionIntent.Record ? s.GoneActions.Count : kind == RepairIntent.Record ? s.GoneRepairs.Count : 0);
            if (count == 0) return Same(kind);
            var next = s with { Forgotten = [.. s.Forgotten.Where(t => t.Kind != kind)], Cleared = new ClearNote(Now, kind, count, why), Clearings = s.Clearings + 1 };
            // Of actions, the journal now knows nothing it does not hold: the host is asked about each from here on.
            return To(kind == ActionIntent.Record ? next with { GoneActions = [], AfreshAt = s.AfreshAt ?? s.Revision + 1 } : kind == RepairIntent.Record ? next with { GoneRepairs = [] } : next, kind);
        });
        if (!answer.Ok || answer.Replayed) return answer;
        var lost = kind switch
        {
            ActionIntent.Record => "Should one of those operations be asked for again, the journal no longer knows it: from now on the host is asked about every operation before it is kept, so that none is sent twice.",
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
    /// <para>What is given is the runs' own list, read from the runs. A list with nothing in it says "no run holds a
    /// repair", and after a loss that is not taken from whoever happens to ask: it is the person's to say
    /// (<paramref name="noRepairs"/>), having looked; without it an empty list is refused
    /// (<see cref="JournalCode.PersonOnly"/>) and the journal stays as it is. Actions are not rebuilt here: what a
    /// journal that lost more than one change knows of them is nothing, and the host is asked about each
    /// (<see cref="HostSaid"/>).</para>
    /// </remarks>
    /// <param name="noRepairs">The person's own word that the runs hold no repairs, for a list that is empty.</param>
    public JournalAnswer Reconcile(IEnumerable<ChildRef> linked, JournalWrite? how = null, JournalPerson? noRepairs = null)
    {
        var children = linked.ToList();
        if (children.Any(c => Secret(c.ChildRunId, c.IntentId) || Secret(c.Reservations.ToArray()))) return SensitiveAnswer;
        if (children.Any(c => c.Problem != null || !RepairOutcome.All.Contains(c.Outcome))) return Refuse(JournalCode.Invalid, "A repair a run holds is given as the run has it: whole, and standing somewhere a repair stands.");
        return Change(how, "reconcile", new JsonObject { ["children"] = new JsonArray([.. children.OrderBy(c => c.IntentId, StringComparer.Ordinal).Select(c => (JsonNode)$"{c.IntentId}\n{c.ChildRunId}\n{c.Request}\n{c.Outcome}")]) }, s =>
        {
            if (!s.Unreconciled) return Same(null);
            if (children.Count == 0 && noRepairs == null)
                return No(JournalCode.PersonOnly, "After a loss, that no run holds a repair is the person's to say, having looked: an empty list from anyone else is not taken. Give the runs' own list, or the person's word. Nothing was changed.");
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
    public JournalAnswer Acknowledge(JournalPerson by, JournalWrite? how = null)
    {
        if (by == null) return NotThePerson;
        return Change(As(by, how), "acknowledge", new JsonObject(), s =>
            s.Recovered == null ? Same(null)
            : s.Unreconciled ? No(JournalCode.Recovering, ReconcileFirst)
            : To(s with { Recovered = null }, null));
    }

    /// <summary>
    /// For a journal neither copy of which can be read (or whose files say they are another project's), on the
    /// person's own word (<paramref name="by"/>): both files are kept under other names, and an empty journal is
    /// started that says what happened. Its revision and the number its leases start from are taken from the time
    /// of day, and go past what the journal was last seen with, so that nothing decided on, or held under, the
    /// journal that was lost is ever taken for something in this one. Refused for a journal that can be read, and
    /// for one a newer LlamaTree wrote.
    /// </summary>
    /// <remarks>
    /// The journal that was lost knew which operations were sent, and this one does not. That is kept
    /// (<see cref="JournalState.AfreshAt"/>) and is never taken back: every operation is unknown to it, and is kept
    /// (<see cref="Prepare"/>) or given leave to be sent (<see cref="Dispatching"/>) only once the host was asked about
    /// that very operation and what it said was given (<see cref="HostSaid"/>); until then the answer is
    /// <see cref="JournalCode.AskHost"/>. Like a recovery, it also reserves nothing until the runs were asked what
    /// they hold (<see cref="Reconcile"/>) and begins nothing until the person has seen it (<see cref="Acknowledge"/>).
    /// </remarks>
    public JournalAnswer StartAfresh(string why, JournalPerson by)
    {
        if (by == null) return NotThePerson;
        if (SecretWords(why)) return SensitiveAnswer;
        if (JournalSecrets.Personal(why)) return PersonalAnswer;
        if (!Line(why, JournalState.MaxReason)) return Refuse(JournalCode.Invalid, $"Why the journal is started afresh is said in a few words on one line (at most {JournalState.MaxReason} characters).");
        return Change(As(by, null), "afresh", null, _ =>
        {
            var seen = Seen();
            var from = Math.Max(Math.Max(Now.Ticks, 1), (seen?.Revision ?? 0) + 2);
            return To(JournalState.Empty with
            {
                Revision = from, Epoch = Math.Max(from, (seen?.Epoch ?? 0) + 1), Unreconciled = true, AfreshAt = from,
                Recovered = $"The journal was started afresh: it could not be gone by, and its files were set aside. What had been sent or started before isn't known here, so the host is asked about each operation before it is kept. Said why: {why}",
            }, null);
        }, afresh: true);
    }
}

/// <summary>The key a journal is to be sealed with. A shape only as yet (fourth review): nothing is sealed.</summary>
internal sealed class JournalSeal
{
    public JournalSeal(byte[] key)
    {
        if (key == null || key.Length < 32) throw new ArgumentException("A journal is sealed with a key of at least 32 bytes.", nameof(key));
        Key = [.. key];
    }

    internal byte[] Key { get; }
}
