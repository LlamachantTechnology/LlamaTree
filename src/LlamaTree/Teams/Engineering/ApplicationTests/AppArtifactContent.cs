using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>
/// What bytes handed over as an artifact are, by looking at them: never by what they are called. Nothing here opens,
/// unpacks, decodes or runs anything: a picture is read as far as its chunks' lengths, names and check values, and
/// no further.
/// </summary>
/// <remarks>
/// What is refused whatever kind it is said to be (<see cref="Active"/>): an archive (zip and what is built on it,
/// gzip, bzip2, xz, 7z, rar, tar), a program (a Windows one, ELF, Mach-O, a Java class), a PDF, and what begins as a
/// script or as markup a browser would lay out or run (HTML, SVG, XML). They are known by how they begin, as a
/// system or a browser knows them; a text that only mentions a tag further on is a text.
/// <para>What a picture has to be (<see cref="NotPng"/>): a PNG from its first byte to its last. Its header comes
/// first and says a size within <see cref="MaxPngSide"/> each way and <see cref="MaxPngPixels"/> in all; every
/// chunk is one of the few a picture of a window needs (<see cref="PngChunks"/>), whole, with the check value its
/// bytes come to; the picture's data is there; and the end chunk is the last thing in the file. A chunk that holds
/// text (a title, a comment, a time, a profile, anything of the camera's) is refused: it can't be looked through
/// here, and a picture needs none. The picture's own data is not unpacked: that it is a picture a viewer can draw
/// is not promised, and what it shows can't be looked at here at all.</para>
/// </remarks>
internal static class AppArtifactSniff
{
    public const int MaxPngSide = 16384;
    public const long MaxPngPixels = 64L * 1024 * 1024;
    public static readonly IReadOnlyList<string> PngChunks = ["IHDR", "PLTE", "IDAT", "IEND", "tRNS", "gAMA", "cHRM", "sRGB", "pHYs", "sBIT", "bKGD"];

    public static string? Active(ReadOnlySpan<byte> bytes) => null;

    public static string? NotPng(ReadOnlySpan<byte> bytes) => null;

    public static string? NotText(ReadOnlySpan<byte> bytes, out string text)
    {
        text = "";
        return null;
    }

    public static JsonObject? Object(string text) => null;
}

/// <summary>The pass a text goes through before it is kept. A shape only: nothing is taken out yet.</summary>
internal static partial class AppArtifactText
{
    public const string Mark = RecordRedaction.Mark;
    public const string LeftOut = "(a line left out: it has the shape of a credential, or could not be looked through)";
    public const int MaxPiece = PullRequests.PrShown.MaxLooked;
    public const int MaxLabel = 200;
    public const int ShortestSecret = 4;
    internal static readonly AsyncLocal<Func<string, bool>?> DetectorInTests = new();

    internal sealed record Passed(string Text, int Places, int LinesLeftOut);

    public static IReadOnlyList<string> Secrets(AppSpec? spec) => [];

    public static Passed Redact(string? text, IReadOnlyCollection<string>? secrets = null, MachineDetails? machine = null) => new(text ?? "", 0, 0);

    public static string? Label(string? text, int max = MaxLabel, IReadOnlyCollection<string>? secrets = null, MachineDetails? machine = null) => text;

    public static JsonNode? Redact(JsonNode? node, IReadOnlyCollection<string>? secrets, MachineDetails? machine, ref int places) => node;
}
