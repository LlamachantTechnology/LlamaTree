namespace LlamaTree.Teams.Engineering.Journal;

/// <summary>
/// Every step the journal and the temporary store take on disk, one at a time, so that each can be made to fail on
/// either side of it (the tests do) and what is left behind looked at. Nothing here decides anything.
/// </summary>
/// <remarks>
/// What is relied on, by system. A file is written whole under another name and flushed to the disk before it is
/// given its own: on Windows by ReplaceFile, elsewhere by rename, either of which leaves the old file or the new one
/// under the name and never part of one. The lock is a file one holder has open alone: on Windows the system refuses
/// every other open; on Linux and macOS .NET takes an advisory lock (flock) that every LlamaTree asks for, and that
/// the system gives back when its holder dies. On a file system that has no such lock (some network shares) only
/// the windows of one process are kept apart.
/// <para>
/// On Windows a file that someone has open is in the way for a moment, however it was opened: a reader's handle on
/// the copy keeps the copy's name taken until the handle is closed (so ReplaceFile says it can't remove the replaced
/// file, and has changed nothing), and a plain move onto a file that is open is denied outright. A scanner that
/// opens every new file does the same. So a read, and each step of a save, waits such a refusal out for up to
/// <see cref="Wait"/> and only then lets it be the answer; a folder that really can't be written is therefore said
/// to be so after that long, not at once. The waiting is done on the caller's thread (<see cref="Sleep"/>), and one
/// change of the journal shares one such wait among all its steps (<see cref="Within"/>). Readers open sharing everything, which is as little in the way as a
/// reader can be; it is the waiting that makes a save sure, not the sharing.
/// </para>
/// </remarks>
internal class JournalFiles
{
    /// <summary>How long a read waits for a file that is being put in place, and a save for files that someone has open: then the refusal is the answer.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(5);

    /// <summary>What time is counted by, and how a pause is taken: the system's, unless a test puts its own in their place.</summary>
    protected virtual TimeProvider Time => TimeProvider.System;
    protected virtual void Sleep(TimeSpan time) => Thread.Sleep(time);

    /// <summary>One wait shared by every step taken on this thread until it is disposed.</summary>
    private sealed class Bound(TimeProvider time, TimeSpan length, Bound? outer) : IDisposable
    {
        private readonly long _started = time.GetTimestamp();
        public bool Over => time.GetElapsedTime(_started) >= length;
        public void Dispose() => _bound = outer;
    }

    [ThreadStatic] private static Bound? _bound;

    /// <summary>
    /// From now until what is returned is disposed, every read and every step of a save on this thread shares one
    /// wait of <paramref name="bound"/> in all, however many of them are refused for a while: what one change of the
    /// journal waits is this, once, and not this for each file it touches.
    /// </summary>
    public IDisposable Within(TimeSpan bound) => _bound = new Bound(Time, bound, _bound);

    /// <summary>Whether the wait that began at <paramref name="own"/> (or the one shared by the change this is part of) is over.</summary>
    private bool WaitedOut(long own) => _bound is { } shared ? shared.Over : Time.GetElapsedTime(own) >= Wait;

    // Win32 codes, as the low half of an HRESULT: ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION, and ReplaceFile's
    // ERROR_UNABLE_TO_REMOVE_REPLACED and ERROR_UNABLE_TO_MOVE_REPLACEMENT (both: every file still has its own name),
    // and ERROR_UNABLE_TO_MOVE_REPLACEMENT_2 (the file went to the copy's name, and the new one is still to be put in
    // place). Then the three by which a file system says it has no such operation: ERROR_INVALID_FUNCTION,
    // ERROR_NOT_SUPPORTED, ERROR_CALL_NOT_IMPLEMENTED.
    private const int SharingViolation = 32, LockViolation = 33, NotRemoved = 1175, NotMoved = 1176, MovedToCopy = 1177, InvalidFunction = 1, NotSupported = 50, NotImplemented = 120;

    private static int Code(Exception ex) => ex.HResult & 0xFFFF;

    /// <summary>
    /// Whether a refusal is of the kind that passes: the file is open elsewhere, locked, or (which on Windows is said
    /// of a file that is open, of a name whose file is being deleted, and of a file marked read-only alike) denied.
    /// </summary>
    private static bool Passing(Exception ex) => ex is UnauthorizedAccessException
        || ex is IOException and not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException) && Code(ex) is SharingViolation or LockViolation or NotRemoved or NotMoved;

    /// <summary>Whether a refusal says that this file system can't replace one file by another in one step at all. Nothing else is taken to say so: not a full disk, not a name that went away.</summary>
    private static bool NoSuchStep(Exception ex) => ex is NotSupportedException || ex is IOException && Code(ex) is InvalidFunction or NotSupported or NotImplemented;

    /// <summary>The folders found to be on a file system that can't replace in one step: found out once, by what the system said, and gone by from then on.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> CopyInstead = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Does <paramref name="step"/>, again after a pause for as long as it is refused in a way that passes and the wait is not over. Any other refusal, and the last one, is thrown.</summary>
    private void Patiently(Action step)
    {
        for (var own = Time.GetTimestamp(); ; Sleep(Pause))
        {
            try
            {
                step();
                return;
            }
            catch (Exception ex) when (Passing(ex) && !WaitedOut(own)) { }
        }
    }

    /// <summary>
    /// The file's bytes; null when there is none. Read without keeping a writer from replacing it meanwhile. While a
    /// file is being put in place the system can refuse to open it for a moment: that is waited out, for a short
    /// while that has an end, so that a reader has the file before the change or after it and not an error between.
    /// When the wait is over the refusal is thrown.
    /// </summary>
    public virtual byte[]? Read(string path)
    {
        for (var own = Time.GetTimestamp(); ; Sleep(Pause))
        {
            if (!File.Exists(path)) return null;
            try { return ReadWhole(path); }
            catch (FileNotFoundException) { return null; }
            // Being replaced this moment (the open refused, or the file shorter than it was when opened).
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && ex is not DirectoryNotFoundException && !WaitedOut(own)) { }
        }
    }

    /// <summary>One try at reading the whole file, sharing everything: as little in a writer's way as a reader can be.</summary>
    protected virtual byte[] ReadWhole(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Writes <paramref name="bytes"/> as <paramref name="path"/>, whole and flushed to the disk, in place of whatever was there under that name.</summary>
    public virtual void Write(string path, byte[] bytes)
    {
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        file.Write(bytes);
        file.Flush(flushToDisk: true);
    }

    /// <summary>The one step each of these is on the system, for a test to refuse.</summary>
    protected virtual void ReplaceFile(string temp, string path, string backup) => File.Replace(temp, path, backup, ignoreMetadataErrors: true);
    public virtual void MoveDirectory(string from, string to) => Directory.Move(from, to);
    protected virtual void MoveFile(string from, string to) => File.Move(from, to, overwrite: true);
    protected virtual void CopyFile(string from, string to) => File.Copy(from, to, overwrite: true);

    /// <summary>
    /// What is added to a file's name for the note that says: the file was moved to the copy's name by a replace
    /// that then could not finish, and could not be moved back. While the note is there and the file is not, the
    /// copy is the file as it stands, and reading it is no recovery.
    /// </summary>
    public const string MovedName = ".moved";

    private static void Quietly(Action step)
    {
        try { step(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Gives <paramref name="temp"/> the name <paramref name="path"/> in one step. With <paramref name="backup"/>,
    /// what was under that name is kept there.
    /// </summary>
    /// <remarks>
    /// <para>A refusal that passes (a reader has a file open, see the class) is waited out, each step tried again
    /// within one wait in all; when it doesn't pass, the last refusal is thrown, with the file and its copy as they
    /// were and the new file still under its other name, which is the caller's to remove.</para>
    /// <para>The copy is made by copying only on a file system that said it can't replace in one step, which is
    /// found out once for a folder and by that answer alone: no other failure (a full disk, a name that went away,
    /// a file that is open) is ever a reason to copy. There the copy is written beside its name and given it before
    /// the new file is given the file's: the copy is then the file as it stands, and one change behind it once the
    /// new file is in place. A copy that can't be given its name fails the save with the file untouched. So the copy
    /// is never two changes behind the file, here or by the one step, which is what recovering from it counts on
    /// (the revision a recovered journal goes on from is one the lost file cannot have had).</para>
    /// <para>The system can move the file to the copy's name and then fail to put the new one in place. The new one
    /// is then moved in here; if that is refused to the end, the file is moved back under its own name; and if that
    /// is refused too, a note is left beside it (<see cref="MovedName"/>) saying which file the copy now is: a digest
    /// of its bytes, so the note speaks for that file and for no other that later has the copy's name.</para>
    /// </remarks>
    public virtual void Replace(string temp, string path, string? backup)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        if (backup != null && File.Exists(path))
        {
            if (!CopyInstead.ContainsKey(folder))
            {
                try
                {
                    Patiently(() => ReplaceFile(temp, path, backup));
                    Quietly(() => File.Delete(path + MovedName));
                    return;
                }
                catch (Exception ex) when (NoSuchStep(ex)) { CopyInstead[folder] = true; }
                catch (IOException ex) when (Code(ex) == MovedToCopy)
                {
                    try { Patiently(() => MoveFile(temp, path)); }
                    catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
                    {
                        try { MoveFile(backup, path); }
                        catch (Exception again) when (again is IOException or UnauthorizedAccessException)
                        {
                            // Which file it is that now has the copy's name, by a digest of its bytes: the note says nothing of any other.
                            Quietly(() => File.WriteAllText(path + MovedName, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(backup))) + "\n"));
                        }
                        throw;
                    }
                    Quietly(() => File.Delete(path + MovedName));
                    return;
                }
            }
            // No replace in one step here. The copy is made beside its name, given its name, and only then is the new
            // file put in place: were the file put in place first and the copy then refused its name, the copy left
            // there would be two changes behind the file.
            var aside = backup + "." + Guid.NewGuid().ToString("N") + ".new";
            Patiently(() => CopyFile(path, aside));
            try
            {
                // A copy takes the file's marks with it: one marked read-only would keep the next copy from being made.
                if (OperatingSystem.IsWindows()) File.SetAttributes(aside, FileAttributes.Normal);
                Patiently(() => MoveFile(aside, backup));
            }
            catch
            {
                Quietly(() => File.Delete(aside));
                throw;
            }
            // The copy is the file as it stands. A new file that is now refused its place leaves both whole and the same.
            Patiently(() => MoveFile(temp, path));
            Quietly(() => File.Delete(path + MovedName));
            return;
        }
        Patiently(() => MoveFile(temp, path));
        Quietly(() => File.Delete(path + MovedName));
    }

    public virtual void Delete(string path) => File.Delete(path);

    /// <summary>
    /// The folder, made if it isn't there, and for this account only, wherever it lies: on macOS and Linux by its
    /// mode (0700); on Windows by a list of its own that names this account alone and takes nothing over from the
    /// folder above. Also under the account's own folder: what lies there is not kept from everyone else by that
    /// alone (a group a sandbox runs as can be given reading on the account's application data).
    /// </summary>
    /// <remarks>
    /// A folder that was there already with wider access gets the same: its list is replaced by the one naming this
    /// account alone, and what it took over from above is cut off. On Windows the files and folders in it that
    /// took their access from it take the new one with that; one that was given access of its own, by name, keeps
    /// that entry (nothing here writes such a file). On macOS and Linux the mode of the folder is set; the files in
    /// it are each written for this account alone already, and nobody else can reach into the folder.
    /// </remarks>
    public virtual void MakeFolder(string folder)
    {
        const UnixFileMode mine = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        if (!OperatingSystem.IsWindows())
        {
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder, mine);
            else if (File.GetUnixFileMode(folder) != mine) File.SetUnixFileMode(folder, mine);
            return;
        }
        var made = !Directory.Exists(folder);
        if (made) Directory.CreateDirectory(folder);
        var info = new DirectoryInfo(folder);
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var acl = made ? new System.Security.AccessControl.DirectorySecurity() : info.GetAccessControl();
        var rules = acl.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
        if (acl.AreAccessRulesProtected && rules.Count > 0 && rules.All(r => r.IdentityReference.Equals(me) && r.AccessControlType == System.Security.AccessControl.AccessControlType.Allow)) return;
        acl = new System.Security.AccessControl.DirectorySecurity();
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(me, System.Security.AccessControl.FileSystemRights.FullControl,
            System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.None,
            System.Security.AccessControl.AccessControlType.Allow));
        info.SetAccessControl(acl);
    }

    /// <summary>
    /// Whether the file at <paramref name="path"/> can be read and written by this account and by nobody else, as
    /// it is found: this looks and changes nothing. For whoever keeps a key or another secret in a file: one found
    /// open to anyone else is not trusted and not quietly closed (whoever could read it has read it, whoever could
    /// write it may have written it), but refused until a person has looked. A folder that holds no such file yet
    /// may be made this account's alone (<see cref="MakeFolder"/>), which is what the journal does with its own.
    /// A file that is not there, or whose access can't be read, is not this account's alone.
    /// </summary>
    /// <remarks>
    /// On Windows: every entry of the file's access list, its own and those it takes from above, allows and names
    /// this account. On macOS and Linux: the mode gives nothing to the group or to others. Who owns the file is not
    /// looked at, and neither are the folders above it.
    /// </remarks>
    public virtual bool OwnAlone(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            if (!OperatingSystem.IsWindows())
                return (File.GetUnixFileMode(path) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) == 0;
            var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
            var rules = new FileInfo(path).GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
            return rules.Count > 0 && rules.All(r => r.IdentityReference.Equals(me) && r.AccessControlType == System.Security.AccessControl.AccessControlType.Allow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    // The windows of one process take their turn here first: the file's lock is then asked for by one of them at a time.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Turns = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private sealed class Held(SemaphoreSlim turn, IDisposable file) : IDisposable
    {
        private int let;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref let, 1) != 0) return;
            try { file.Dispose(); }
            catch (IOException) { }
            turn.Release();
        }
    }

    /// <summary>
    /// Takes the lock at <paramref name="path"/>: held until what is returned is disposed, or its holder's process
    /// ends. Null when another holds it now, in this process or another. Throws when the file can't be made at all
    /// (<see cref="UnauthorizedAccessException"/>, <see cref="DirectoryNotFoundException"/>).
    /// </summary>
    public virtual IDisposable? Lock(string path)
    {
        // One name for the file however its folder was reached (on macOS the temporary folder lies behind a link).
        var turn = Turns.GetOrAdd(OriginPaths.Real(Path.GetFullPath(path)), _ => new SemaphoreSlim(1, 1));
        if (!turn.Wait(0)) return null;
        try
        {
            if (LockFile(path) is { } file) return new Held(turn, file);
        }
        catch
        {
            turn.Release();
            throw;
        }
        turn.Release();
        return null;
    }

    /// <summary>The lock on the file itself, which is what two processes share: null when another has it.</summary>
    protected IDisposable? LockFile(string path)
    {
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1); }
        catch (DirectoryNotFoundException) { throw; }
        catch (IOException) { return null; }
    }
}
