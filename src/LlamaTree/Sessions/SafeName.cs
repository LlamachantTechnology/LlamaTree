using System.Text;

namespace LlamaTree.Sessions;

/// <summary>
/// A name that came from outside the app (a plugin's title, a name given in an agent with /rename), made safe to keep:
/// such names are shown, and typed into other sessions' terminals in the line that says a message has come (security
/// findings N-M5 and L-R3), where an Esc could end a bracketed paste and leave the rest to be typed as keys.
/// </summary>
internal static class SafeName
{
    public const int MaxLength = 100;

    /// <summary>
    /// <paramref name="name"/> without control characters (C0 with Esc, DEL and C1), trimmed, and cut at
    /// <paramref name="max"/> characters, never through the middle of a surrogate pair. "" when nothing is left.
    /// </summary>
    public static string Clean(string? name, int max = MaxLength)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var sb = new StringBuilder(Math.Min(name.Length, max));
        foreach (var c in name)
            if (!char.IsControl(c)) sb.Append(c);
        var clean = sb.ToString().Trim();
        if (clean.Length <= max) return clean;
        return clean[..(char.IsHighSurrogate(clean[max - 1]) ? max - 1 : max)].TrimEnd();
    }
}
