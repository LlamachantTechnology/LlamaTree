using BookingSample;

namespace BookingSample.Tests;

public class BookingRulesTests
{
    private static readonly DateTimeOffset Day = new(2030, 1, 15, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(int hour) => Day.AddHours(hour);

    private static Booking Morning => new("b1", At(9), At(12), SampleClock.Default);

    [Fact]
    public void The_same_time_as_an_existing_booking_is_in_its_way() => Assert.True(BookingRules.Conflicts(Morning, At(9), At(12)));

    [Fact]
    public void A_booking_that_runs_into_the_start_of_another_is_in_its_way() => Assert.True(BookingRules.Conflicts(Morning, At(8), At(10)));

    [Fact]
    public void A_booking_inside_an_existing_one_is_in_its_way() => Assert.True(BookingRules.Conflicts(Morning, At(10), At(11)));

    [Fact]
    public void A_booking_that_starts_inside_another_and_ends_after_it_is_in_its_way() => Assert.True(BookingRules.Conflicts(Morning, At(11), At(13)));

    [Fact]
    public void A_booking_that_starts_as_another_ends_is_beside_it() => Assert.False(BookingRules.Conflicts(Morning, At(12), At(13)));

    [Fact]
    public void A_booking_that_ends_as_another_starts_is_beside_it() => Assert.False(BookingRules.Conflicts(Morning, At(8), At(9)));

    [Fact]
    public void A_booking_has_to_end_after_it_starts_and_not_start_in_the_past()
    {
        Assert.NotNull(BookingRules.Problem(At(13), At(13), SampleClock.Default));
        Assert.NotNull(BookingRules.Problem(At(13), At(12), SampleClock.Default));
        Assert.NotNull(BookingRules.Problem(SampleClock.Default.AddHours(-1), SampleClock.Default.AddHours(1), SampleClock.Default));
        Assert.Null(BookingRules.Problem(At(12), At(13), SampleClock.Default));
    }
}
