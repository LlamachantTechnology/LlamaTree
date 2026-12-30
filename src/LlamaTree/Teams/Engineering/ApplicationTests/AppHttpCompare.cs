using System.Text.Json;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

/// <summary>Why a reply's body is not read as JSON, in one word each. Shapes only: nothing here reads a body yet.</summary>
internal static class AppHttpNotJson
{
    public const string ContentType = "contentType", Charset = "charset", TooLong = "tooLong", NotUtf8 = "notUtf8", Syntax = "syntax", DuplicateName = "duplicateName", NotText = "notText";
}

/// <summary>A reply's body read as JSON, or why it isn't read as that. Shape only: it reads nothing yet.</summary>
internal sealed class AppHttpJson : IDisposable
{
    public JsonDocument? Document => null;
    public string? Problem => null;
    public string? Why => null;

    public static AppHttpJson Read(string? contentType, ReadOnlyMemory<byte> body, bool cut) => new();

    public void Dispose() { }
}

/// <summary>How the HTTP driver compares and writes what it saw. Shape only: it compares nothing yet.</summary>
internal static class AppHttpCompare
{
    /// <summary>A text as evidence keeps it. Shape only.</summary>
    public static (string Actual, AppCut? Cut) Text(string text) => ("\"\"", null);
}
