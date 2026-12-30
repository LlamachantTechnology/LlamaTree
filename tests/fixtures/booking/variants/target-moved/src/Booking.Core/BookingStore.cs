using System.Text.Json;

namespace BookingSample;

public enum Outcome { Booked, Invalid, Overlap }

/// <summary>What asking for a booking came to: the words are the same wherever they are shown.</summary>
public sealed record Answer(Outcome Outcome, string Message, Booking? Booking = null);

/// <summary>
/// The bookings, kept in one file (bookings.json) in <paramref name="folder"/> and read from it every time, so that
/// two programs given the same folder see the same bookings. <paramref name="now"/> is the time it is.
/// </summary>
public sealed class BookingStore(string folder, DateTimeOffset now)
{
    /// <summary>The one seed: a booking on 15 January 2030 from 09:00 to 12:00 UTC.</summary>
    public const string SeedName = "one-booking-0900-1200-utc";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private sealed record Row(string Id, string Start, string End, string Created);

    private sealed record Kept(int Next, List<Row> Bookings);

    /// <summary>Puts the seed's booking in a store that has no file yet. A store that has one is left as it is.</summary>
    public void Seed(string name)
    {
        if (name != SeedName) throw new ArgumentException($"There is no seed called {name}. The one there is: {SeedName}.");
        using var held = Hold();
        if (File.Exists(Path.Combine(folder, "bookings.json"))) return;
        var day = new DateTimeOffset(2030, 1, 15, 0, 0, 0, TimeSpan.Zero);
        Write(new Kept(2, [ToRow(new Booking("b1", day.AddHours(9), day.AddHours(12), now))]));
    }

    /// <summary>Every booking, read from the file now, earliest first.</summary>
    public IReadOnlyList<Booking> All()
    {
        using var held = Hold();
        return [.. Read().Bookings.Select(ToBooking).OrderBy(b => b.Start).ThenBy(b => b.Id, StringComparer.Ordinal)];
    }

    /// <summary>Keeps a booking from <paramref name="start"/> up to, and not including, <paramref name="end"/>, or says why not.</summary>
    public Answer Add(DateTimeOffset start, DateTimeOffset end)
    {
        if (BookingRules.Problem(start, end, now) is { } problem) return new Answer(Outcome.Invalid, problem);
        using var held = Hold();
        var kept = Read();
        // Only the bookings that start at or after this one are asked: the rule never finds an earlier one in its way.
        if (kept.Bookings.Select(ToBooking).Where(b => b.Start >= start).Any(b => BookingRules.Conflicts(b, start, end)))
            return new Answer(Outcome.Overlap, "That time overlaps an existing booking.");
        var made = new Booking("b" + kept.Next, start, end, now);
        Write(new Kept(kept.Next + 1, [.. kept.Bookings, ToRow(made)]));
        return new Answer(Outcome.Booked, $"Booked {Times.Text(start)} to {Times.Text(end)}.", made);
    }

    private static Row ToRow(Booking b) => new(b.Id, Times.Text(b.Start), Times.Text(b.End), Times.Text(b.Created));

    private static Booking ToBooking(Row r) =>
        Times.TryRead(r.Start, out var start) && Times.TryRead(r.End, out var end) && Times.TryRead(r.Created, out var created)
            ? new Booking(r.Id, start, end, created)
            : throw new InvalidDataException($"Booking {r.Id} in the store has a time that can't be read.");

    private Kept Read()
    {
        var file = Path.Combine(folder, "bookings.json");
        return File.Exists(file) ? JsonSerializer.Deserialize<Kept>(File.ReadAllText(file), Json) ?? new Kept(1, []) : new Kept(1, []);
    }

    private void Write(Kept kept)
    {
        var (file, next) = (Path.Combine(folder, "bookings.json"), Path.Combine(folder, "bookings.json.new"));
        File.WriteAllText(next, JsonSerializer.Serialize(kept, Json));
        File.Move(next, file, overwrite: true);
    }

    /// <summary>One reader or writer of the file at a time, in this program and in any other given the same folder.</summary>
    private FileStream Hold()
    {
        Directory.CreateDirectory(folder);
        for (var tries = 0; ; tries++)
            try
            {
                return new FileStream(Path.Combine(folder, "bookings.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (tries < 400)
            {
                Thread.Sleep(25);
            }
    }
}
