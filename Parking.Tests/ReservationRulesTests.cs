using System.Globalization;
using Parking.Services.Rules;

namespace Parking.Tests;

public sealed class ReservationRulesTests
{
    // BR-01: the existing reservation is always 10:00 to 12:00.
    [Theory]
    [InlineData("08:00", "10:00", false)] // ends exactly when the other starts
    [InlineData("12:00", "14:00", false)] // starts exactly when the other ends
    [InlineData("07:00", "08:00", false)]
    [InlineData("13:00", "14:00", false)]
    [InlineData("10:00", "12:00", true)]  // same slot
    [InlineData("09:00", "10:01", true)]  // one minute over the start
    [InlineData("11:59", "13:00", true)]  // one minute before the end
    [InlineData("10:30", "11:30", true)]  // inside the existing slot
    [InlineData("09:00", "13:00", true)]  // around the existing slot
    public void Overlaps_RequestedSlot_ReturnsExpected(string start, string end, bool expected) =>
        Assert.Equal(expected, ReservationRules.Overlaps(
            Utc("2027-01-04 10:00"), Utc("2027-01-04 12:00"),
            Utc($"2027-01-04 {start}"), Utc($"2027-01-04 {end}")));

    // BR-02: slots are in UTC, opening hours are in Cameroon time (UTC+1).
    [Theory]
    [InlineData("2027-01-04 07:00", "2027-01-04 21:00", true)]  // 08:00 to 22:00 local, the whole opening time
    [InlineData("2027-01-04 06:59", "2027-01-04 10:00", false)] // 07:59 local, before opening
    [InlineData("2027-01-04 20:00", "2027-01-04 21:01", false)] // 22:01 local, after closing
    [InlineData("2027-01-04 10:00", "2027-01-05 10:00", false)] // closed during the night
    [InlineData("2027-01-04 10:00", "2027-01-04 10:00", false)] // empty slot
    [InlineData("2027-01-04 12:00", "2027-01-04 10:00", false)] // ends before it starts
    public void IsWithinOpeningHours_DayCarPark_ReturnsExpected(string start, string end, bool expected) =>
        Assert.Equal(expected, ReservationRules.IsWithinOpeningHours(
            Utc(start), Utc(end), new TimeOnly(8, 0), new TimeOnly(22, 0), isOpen24Hours: false));

    [Theory]
    [InlineData("2027-01-04 17:00", "2027-01-05 05:00", true)]  // 18:00 to 06:00 local, the whole night
    [InlineData("2027-01-05 01:00", "2027-01-05 03:00", true)]  // after midnight, opened the day before
    [InlineData("2027-01-04 22:30", "2027-01-04 23:30", true)]  // 23:30 to 00:30 local, across local midnight
    [InlineData("2027-01-04 11:00", "2027-01-04 13:00", false)] // closed during the day
    [InlineData("2027-01-04 20:00", "2027-01-05 05:01", false)] // 06:01 local, after closing
    [InlineData("2027-01-04 20:00", "2027-01-05 20:00", false)] // two nights, closed in between
    public void IsWithinOpeningHours_OvernightCarPark_ReturnsExpected(string start, string end, bool expected) =>
        Assert.Equal(expected, ReservationRules.IsWithinOpeningHours(
            Utc(start), Utc(end), new TimeOnly(18, 0), new TimeOnly(6, 0), isOpen24Hours: false));

    [Theory]
    [InlineData("2027-01-04 22:00", "2027-01-04 23:00", true)]  // 23:00 to midnight local
    [InlineData("2027-01-04 22:00", "2027-01-04 23:01", false)] // one minute after midnight
    public void IsWithinOpeningHours_ClosesAtMidnight_ReturnsExpected(string start, string end, bool expected) =>
        Assert.Equal(expected, ReservationRules.IsWithinOpeningHours(
            Utc(start), Utc(end), new TimeOnly(6, 0), TimeOnly.MinValue, isOpen24Hours: false));

    [Theory]
    [InlineData("2027-01-04 02:00", "2027-01-07 03:00", true)]  // several days
    [InlineData("2027-01-04 12:00", "2027-01-04 10:00", false)] // still must end after it starts
    public void IsWithinOpeningHours_Open24Hours_IgnoresTheTimes(string start, string end, bool expected) =>
        Assert.Equal(expected, ReservationRules.IsWithinOpeningHours(
            Utc(start), Utc(end), new TimeOnly(8, 0), new TimeOnly(22, 0), isOpen24Hours: true));

    [Fact]
    public void IsWithinOpeningHours_LocalTime_IsRejected() =>
        Assert.Throws<ArgumentException>(() => ReservationRules.IsWithinOpeningHours(
            DateTime.SpecifyKind(Utc("2027-01-04 10:00"), DateTimeKind.Local), Utc("2027-01-04 12:00"),
            new TimeOnly(8, 0), new TimeOnly(22, 0), isOpen24Hours: false));

    private static DateTime Utc(string value) => DateTime.ParseExact(value, "yyyy-MM-dd HH:mm",
        CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
