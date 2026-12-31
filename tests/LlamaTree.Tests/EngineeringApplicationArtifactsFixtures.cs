using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Journal;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// What the tests of keeping application evidence share: a run's folder apart from every checkout, secrets that are
/// recognisable fakes (each has "SEEDED" in it, so one look finds any of them anywhere), pictures built byte by
/// byte, and links made as each system makes them. Nothing here starts an application: what is kept is only ever
/// what was handed over.
/// </summary>
internal static class AppKeeping
{
    /// <summary>A test that needs a file of gigabytes with a hole in it: skipped, with the reason said, where the volume makes none.</summary>
    public sealed class HollowFactAttribute : FactAttribute
    {
        public HollowFactAttribute()
        {
            if (NoHollow.Value is { } why) Skip = why;
        }
    }

    public const string Go = "go-1", Marker = "SEEDED", MachineUser = "seeded-account";

    /// <summary>The scenario as it is pinned for the tests of keeping: of a new feature, which holding on the result alone passes.</summary>
    public static readonly AppPinned Feature = Pinned(AppIntent.Feature);

    /// <summary>Secrets nobody was issued, in the shapes real ones have.</summary>
    public const string Issued = "sk-live-SEEDED-0123456789abcdefABCDEF", Password = "hunter2-SEEDED-pw", QueryToken = "SEEDEDquery998877aa",
        Signed = "eyJhbGciOiJIUzI1NiJ9SEEDED.eyJzdWIiOiJzZWVkZWQifQ.c2VlZGVkLXNpZ25hdHVyZQ", CookieValue = "SEEDEDcookie0123456789", Account = "seeded.person";

    public static readonly string HomePath = @"C:\Users\" + Account + @"\AppData\Local\Booking", UnixHome = "/home/" + Account + "/.config/booking";

    /// <summary>The computer the tests say this is: the same on every machine they run on.</summary>
    public static readonly MachineDetails Machine = new(MachineUser, @"C:\Users\seeded-account", @"C:\Temp\seeded-temp", "SEEDED-HOST");

    public static readonly DateTime Start = new(2031, 3, 4, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>A run's folder in LlamaTree's data folder, a repository and a worktree apart from it, and a clock the test moves.</summary>
    public sealed class Place : IDisposable
    {
        private readonly TempFolder temp = new();

        public Place()
        {
            foreach (var folder in new[] { Repo, FolderOf(Run), Outside }) Directory.CreateDirectory(folder);
        }

        public JournalClock Clock { get; } = new(Start);
        public string Repo => Path.Combine(temp.Path, "repo");
        /// <summary>Somewhere that is nobody's store: what a link leads to.</summary>
        public string Outside => Path.Combine(temp.Path, "somebody's");
        public string FolderOf(string run) => Path.Combine(temp.Path, "data", "engineering", run);
        public string Root(string run = Run) => Path.Combine(FolderOf(run), AppArtifacts.FolderName);
        public string KeptFile(string id, string run = Run) => Path.Combine(Root(run), AppArtifacts.KeptFolder, id + AppArtifacts.KeptEnding);
        public string Index(string run = Run) => Path.Combine(Root(run), AppArtifacts.IndexFile);

        public string StagingFile(AppStaged staged, string run = Run) => Path.Combine(Root(run), AppArtifacts.StagingFolder, AppArtifacts.StagedName(staged));

        public AppArtifacts Store(string run = Run, byte[]? key = null, AppArtifactLimits? limits = null, JournalFiles? files = null) =>
            new(FolderOf(run), run, [Repo], Clock, files, key, limits, Machine);

        public void Dispose() => temp.Dispose();
    }

    public static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
    public static string Text(byte[] bytes) => new UTF8Encoding(false).GetString(bytes);

    public static AppArtifactRef Ref(AppArtifact a, string run = Run) => new(run, a.Id, a.Digest);

    /// <summary>The evidence an honest driver delivers for the go <paramref name="go"/> at the candidate, as the bytes it is handed over as.</summary>
    public static byte[] EvidenceBytes(string go = Go, AppPinned? pinned = null, params (string Name, string Actual)[] saw) =>
        Utf8(Seen(pinned ?? Feature, Candidate(), go, saw).ToJson().ToJsonString());

    public static AppArtifactOffer Evidence(string go = Go, params (string Name, string Actual)[] saw) => new(AppArtifactKind.Evidence, go, Scenario, EvidenceBytes(go, null, saw));

    public static AppArtifactOffer Console(string text, string go = Go) => new(AppArtifactKind.Console, go, Scenario, Utf8(text));

    public static AppArtifactOffer Crash(string text, string go = Go) => new(AppArtifactKind.Crash, go, Scenario, Utf8(text));

    public static AppArtifactOffer Trace(JsonObject trace, string go = Go) => new(AppArtifactKind.Trace, go, Scenario, Utf8(trace.ToJsonString()));

    public static AppArtifactOffer Shot(byte[]? png = null, string go = Go, bool masked = true) => new(AppArtifactKind.Screenshot, go, Scenario, png ?? Png()) { MaskedAtCapture = masked };

    /// <summary>What a driver keeps beside a go, with the application's own words in it.</summary>
    public static JsonObject TraceOf(string why = "ok") => new()
    {
        ["scenario"] = Scenario, ["scenarioVersion"] = 1, ["completion"] = AppCompletion.Complete, ["why"] = why, ["unknownOutcome"] = null, ["again"] = false, ["target"] = "http://127.0.0.1:5123", ["closed"] = AppCleanup.Complete,
        ["exchanges"] = new JsonArray(new JsonObject { ["step"] = "contained", ["method"] = "POST", ["route"] = "/bookings", ["given"] = "{}", ["result"] = "answered", ["tries"] = 1, ["durationMs"] = 12, ["status"] = 201 }),
    };

    private static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    })];

    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        var c = 0xFFFFFFFF;
        foreach (var b in bytes) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFF;
    }

    /// <summary>One chunk of a PNG: its length, its name, its bytes and the check value they come to (or <paramref name="check"/>, to say another).</summary>
    public static byte[] Chunk(string name, byte[] body, uint? check = null)
    {
        var chunk = new byte[12 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint)body.Length);
        Encoding.ASCII.GetBytes(name, chunk.AsSpan(4));
        body.CopyTo(chunk, 8);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + body.Length), check ?? Crc(chunk.AsSpan(4, 4 + body.Length)));
        return chunk;
    }

    public static byte[] Header(uint width, uint height, byte depth = 8, byte colour = 2)
    {
        var body = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(body, width);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(4), height);
        (body[8], body[9]) = (depth, colour);
        return Chunk("IHDR", body);
    }

    public static readonly byte[] PngHead = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The rows of a picture as a PNG holds them before they are packed: each a filter byte (none) and its bytes.</summary>
    public static byte[] Packed(long row, long rows, System.IO.Compression.CompressionLevel level = System.IO.Compression.CompressionLevel.Optimal, byte filter = 0, int more = 0)
    {
        using var packed = new MemoryStream();
        using (var pack = new System.IO.Compression.ZLibStream(packed, level, leaveOpen: true))
        {
            var line = new byte[row + 1];
            for (var x = 1; x < line.Length; x++) line[x] = (byte)(x * 7);
            line[0] = filter;
            for (var y = 0L; y < rows; y++) pack.Write(line);
            pack.Write(new byte[more]);
        }
        return packed.ToArray();
    }

    /// <summary>
    /// A PNG as one is built: its first bytes, a header, its data and its end, with <paramref name="more"/> chunks
    /// before the data and <paramref name="tail"/> after the end. The data is a real picture's (rows of colour, three
    /// bytes a point, packed), so that it unpacks to what the header says. With <paramref name="fill"/> the picture
    /// is made taller and stored unpacked, so that the file is about that many bytes. A header that says a size no
    /// picture is kept with gets data that is none: such a one is refused by its header.
    /// </summary>
    public static byte[] Png(uint width = 4, uint height = 3, byte[]? tail = null, int fill = 16, params byte[][] more)
    {
        byte[] data;
        if (width == 0 || height == 0 || width > 16384 || height > 16384 || (long)width * height > 16384L * 4096) data = [0x78, 0x9C, 1, 2, 3, 4];
        else
        {
            if (fill > 16) height = Math.Max(height, (uint)((fill + width * 3) / (width * 3 + 1)));
            data = Packed(width * 3, height, fill > 16 ? System.IO.Compression.CompressionLevel.NoCompression : System.IO.Compression.CompressionLevel.Optimal);
        }
        return [.. PngHead, .. Header(width, height), .. more.SelectMany(m => m), .. Chunk("IDAT", data), .. Chunk("IEND", []), .. tail ?? []];
    }

    /// <summary>A PNG of the header and the chunks given, exactly: for pictures that are not as a PNG is.</summary>
    public static byte[] PngOf(byte[] header, params byte[][] chunks) => [.. PngHead, .. header, .. chunks.SelectMany(c => c), .. Chunk("IEND", [])];

    /// <summary>The host's key, as the tests have one.</summary>
    public static readonly byte[] Key = [.. Enumerable.Range(1, 32).Select(i => (byte)i)];

    /// <summary>What there is to hand to the judge for the goes, as the store answers for each: nothing for a go it has no delivery of.</summary>
    public static IReadOnlyList<AppObservation> Delivered(AppArtifacts store, params string[] goes) =>
        [.. goes.Select(go => Kept(store.Observation(Run, go, Scenario))).Where(d => d.State != AppDeliveredState.None).Select(d => d.Observation!)];

    /// <summary>What the scenario comes to when the judge is given exactly what the store gives for the goes the host started.</summary>
    public static AppScenarioResult Judged(AppArtifacts store, AppPinned pinned, params string[] goes) =>
        Only(Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], Candidate().Hosting(pinned, goes), Delivered(store, goes))));

    /// <summary>
    /// Makes <paramref name="path"/> a file of <paramref name="length"/> bytes that takes no room to speak of (a file
    /// with a hole in it); null where that was done, and why not where the volume can't.
    /// </summary>
    public static string? Hollow(string path, long length)
    {
        try
        {
            using (File.Create(path)) { }
            if (OperatingSystem.IsWindows() && Shell("fsutil.exe", "sparse", "setflag", path) != 0) return "This volume makes no file with a hole in it (fsutil sparse setflag was refused), and a test does not write gigabytes.";
            using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
            file.SetLength(length);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.ComponentModel.Win32Exception) { return "This volume makes no file of that length with a hole in it: " + ex.Message; }
    }

    /// <summary>Why no large file with a hole in it can be made where the tests keep their files; null where one can.</summary>
    public static readonly Lazy<string?> NoHollow = new(() =>
    {
        using var temp = new TempFolder();
        return Hollow(Path.Combine(temp.Path, "hollow.dat"), 3L * 1024 * 1024 * 1024);
    });

    /// <summary>A file store that counts what is read whole, by the name of the file.</summary>
    public sealed class ReadCounting : JournalFiles
    {
        public List<string> Read_ { get; } = [];

        public override byte[]? Read(string path)
        {
            lock (Read_) Read_.Add(Path.GetFileName(path));
            return base.Read(path);
        }
    }

    private static int Shell(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        using var made = Process.Start(start)!;
        made.StandardOutput.ReadToEnd();
        made.StandardError.ReadToEnd();
        made.WaitForExit();
        return made.ExitCode;
    }

    /// <summary>Makes <paramref name="link"/> a link to the folder <paramref name="target"/> (a junction on Windows, a symbolic link elsewhere); false where this account can't.</summary>
    public static bool LinkFolder(string link, string target)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return Shell("cmd.exe", "/d", "/c", "mklink", "/J", link, target) == 0 && new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint);
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>Gives the file <paramref name="target"/> a second name, <paramref name="link"/> (a hard link); false where this account can't.</summary>
    public static bool SecondName(string link, string target)
    {
        try { return (OperatingSystem.IsWindows() ? Shell("cmd.exe", "/d", "/c", "mklink", "/H", link, target) : Shell("ln", target, link)) == 0 && File.Exists(link); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>Removes a link to a folder as a link, so that clearing the test's folder away never goes through it.</summary>
    public static void Unlink(string link)
    {
        try { if (Directory.Exists(link)) Directory.Delete(link); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>What was asked for; the test fails with the refusal where it was refused.</summary>
    public static T Kept<T>(AppOutcome<T> outcome) where T : class
    {
        Assert.True(outcome.Value != null, outcome.Code + ": " + outcome.Why);
        Assert.Null(outcome.Code);
        return outcome.Value!;
    }

    /// <summary>The code it was refused under; the test fails where it was not refused, or was refused without words.</summary>
    public static string No<T>(AppOutcome<T> outcome) where T : class
    {
        Assert.Null(outcome.Value);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Why), "A refusal says why, in words.");
        return outcome.Code!;
    }

    /// <summary>Does <paramref name="call"/> again for as long as it is answered busy, with a bound that no working machine reaches: busy is an answer, and a busy machine is not a failure.</summary>
    public static AppOutcome<T> Patiently<T>(Func<AppOutcome<T>> call) where T : class
    {
        var started = Stopwatch.StartNew();
        while (true)
        {
            var outcome = call();
            if (outcome.Code != AppRefused.Busy || started.Elapsed > TimeSpan.FromMinutes(5)) return outcome;
            Thread.Sleep(20);
        }
    }

    /// <summary>Every file under <paramref name="folder"/> with its contents as text, links not gone through: what a look for a seeded secret reads.</summary>
    public static IEnumerable<(string Path, string Text)> Files(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Select(f => (f.FullName, Encoding.Latin1.GetString(File.ReadAllBytes(f.FullName))));
}
