namespace LlamaTree.Tests;

/// <summary>
/// A folder of the test's own under the temp folder, deleted afterwards. A store makes the folder it saves in private
/// (0700, see PrivateFiles), which an ordinary user can't do to Linux's shared /tmp: saved straight into the temp folder,
/// its file is never written there, so a test that reads it back finds nothing (macOS's temp folder is the user's own).
/// </summary>
/// <remarks>
/// It is named by its real path (<see cref="TestTemp.Root"/>): what a process working in it, a build's lists and a
/// runtime name its files by. A test that writes such names itself then writes what a real one would.
/// </remarks>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(TestTemp.Root, "lt-" + Guid.NewGuid().ToString("N")[..12]);

    public TempFolder() => Directory.CreateDirectory(Path);

    /// <summary>A file's path in the folder.</summary>
    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>The one place the tests' temporary folder is named.</summary>
internal static class TestTemp
{
    /// <summary>
    /// The temporary folder as the system gives it. On macOS that is under /var, a link to /private/var, so it is
    /// not the name a process working there gives its files. To have that here, where no link can be read through:
    /// with LLAMATREE_TEST_TEMP_SPELLING=prefixed in the environment of the test run, on Windows, it is written
    /// with the prefix "\\.\", a second spelling of the same folder that <see cref="LlamaTree.Teams.Engineering.OriginPaths.Real(string)"/>
    /// puts back as processes name it.
    /// </summary>
    public static string Raw { get; } = OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("LLAMATREE_TEST_TEMP_SPELLING") == "prefixed"
        ? @"\\.\" + System.IO.Path.GetTempPath() : System.IO.Path.GetTempPath();

    /// <summary>The temporary folder by its real path: what every folder the tests make for themselves is made under.</summary>
    public static string Root { get; } = LlamaTree.Teams.Engineering.OriginPaths.Real(Raw);
}
