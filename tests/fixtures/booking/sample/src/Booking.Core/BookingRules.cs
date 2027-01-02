namespace BookingSample;

/// <summary>What may be booked.</summary>
public static class BookingRules
{
    /// <summary>What is wrong with the times asked for, or null: a booking ends after it starts, and doesn't start before <paramref name="now"/>.</summary>
    public static string? Problem(DateTimeOffset start, DateTimeOffset end, DateTimeOffset now) =>
        end <= start ? "A booking has to end after it starts."
        : start < now ? "A booking can't start in the past."
        : null;

    /// <summary>
    /// Whether a booking from <paramref name="start"/> up to, and not including, <paramref name="end"/> can't be kept
    /// beside <paramref name="existing"/>. One that starts as another ends is beside it, not in its way.
    /// </summary>
    public static bool Conflicts(Booking existing, DateTimeOffset start, DateTimeOffset end) =>
        start <= existing.Start && existing.Start < end;
}
