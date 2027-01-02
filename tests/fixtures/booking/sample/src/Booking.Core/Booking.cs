using System.Globalization;

namespace BookingSample;

/// <summary>A booking: from <paramref name="Start"/> up to, and not including, <paramref name="End"/>. Every time is UTC.</summary>
public sealed record Booking(string Id, DateTimeOffset Start, DateTimeOffset End, DateTimeOffset Created);

/// <summary>The time it is, which never moves: what is given when the program starts, or the first moment of 2030.</summary>
public static class SampleClock
{
    public static readonly DateTimeOffset Default = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
}

/// <summary>Times as they are written and read: UTC, to the second, ending in Z.</summary>
public static class Times
{
    public const string Needed = "Start and end are needed, as UTC times like 2030-01-15T10:00:00Z.";

    private static readonly string[] Formats = ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm'Z'"];

    public static string Text(DateTimeOffset time) => time.UtcDateTime.ToString(Formats[0], CultureInfo.InvariantCulture);

    public static bool TryRead(string? text, out DateTimeOffset time) =>
        DateTimeOffset.TryParseExact(text, Formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);
}
