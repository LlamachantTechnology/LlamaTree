using BookingSample;

namespace BookingSample.Tests;

public class BookingStoreTests
{
    private static readonly DateTimeOffset Day = new(2030, 1, 15, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_seeded_store_refuses_the_same_time_again_and_keeps_the_booking_after_it()
    {
        var folder = Path.Combine(Path.GetTempPath(), "booking-tests-" + Guid.NewGuid().ToString("N")[..12]);
        try
        {
            var store = new BookingStore(folder, SampleClock.Default);
            store.Seed(BookingStore.SeedName);

            Assert.Equal(Outcome.Overlap, store.Add(Day.AddHours(9), Day.AddHours(12)).Outcome);
            Assert.Equal(Outcome.Overlap, store.Add(Day.AddHours(8), Day.AddHours(10)).Outcome);
            Assert.Single(store.All());
            Assert.Equal(Outcome.Booked, store.Add(Day.AddHours(12), Day.AddHours(13)).Outcome);
            Assert.Equal(2, new BookingStore(folder, SampleClock.Default).All().Count);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
