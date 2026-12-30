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
/// </remarks>
internal class JournalFiles
{
    /// <summary>
    /// The file's bytes; null when there is none. Read without keeping a writer from replacing it meanwhile. While a
    /// file is being put in place the system can refuse to open it for a moment: that is waited out, for a short
    /// while that has an end, so that a reader has the file before the change or after it and not an error between.
    /// </summary>
    public virtual byte[]? Read(string path)
    {
        for (var started = System.Diagnostics.Stopwatch.GetTimestamp(); ; Thread.Sleep(5))
        {
            if (!File.Exists(path)) return null;
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var bytes = new byte[file.Length];
                file.ReadExactly(bytes);
                return bytes;
            }
            catch (FileNotFoundException) { return null; }
            // Being replaced this moment (the open refused, or the file shorter than it was when opened).
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && ex is not DirectoryNotFoundException && System.Diagnostics.Stopwatch.GetElapsedTime(started) < ReadWait) { }
        }
    }

    /// <summary>How long a read waits for a file that is being put in place.</summary>
    private static readonly TimeSpan ReadWait = TimeSpan.FromSeconds(2);

    /// <summary>Writes <paramref name="bytes"/> as <paramref name="path"/>, whole and flushed to the disk, in place of whatever was there under that name.</summary>
    public virtual void Write(string path, byte[] bytes)
    {
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        file.Write(bytes);
        file.Flush(flushToDisk: true);
    }

    /// <summary>
    /// Gives <paramref name="temp"/> the name <paramref name="path"/> in one step. With <paramref name="backup"/>,
    /// what was under that name is kept there.
    /// </summary>
    public virtual void Replace(string temp, string path, string? backup)
    {
        if (backup != null && File.Exists(path))
        {
            try
            {
                File.Replace(temp, path, backup, ignoreMetadataErrors: true);
                return;
            }
            catch (IOException)
            {
                // Some file systems can't replace in one step: the copy is kept by copying, then the file moved as
                // below. (A replace that failed may already have moved the file to the copy.)
                if (File.Exists(path))
                {
                    File.Copy(path, backup, overwrite: true);
                    // A copy takes the file's marks with it: one marked read-only would keep the next copy from being made.
                    if (OperatingSystem.IsWindows()) File.SetAttributes(backup, FileAttributes.Normal);
                }
            }
        }
        File.Move(temp, path, overwrite: true);
    }

    public virtual void Delete(string path) => File.Delete(path);

    /// <summary>Whether <paramref name="folder"/> lies under this account's own folder, which the system already keeps from others.</summary>
    protected virtual bool UnderProfile(string folder)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return profile.Length > 0 && JournalPaths.Inside(folder, profile);
    }

    /// <summary>
    /// The folder, made if it isn't there, and for this account only: on macOS and Linux by its mode, also when it
    /// was there already and open to others; on Windows, where a folder under the account's own is already kept
    /// from others, by a list of its own naming this account alone when it lies anywhere else.
    /// </summary>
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
        if (UnderProfile(folder)) return;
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
