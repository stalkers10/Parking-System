using Parking.Services.Extensions;

namespace Parking.Services.Rules;

/// <summary>Reservation rules that need no database, so they can be tested on their own.</summary>
public static class ReservationRules
{
    /// <summary>
    /// BR-01: true when two slots share some time. A slot may start exactly when another ends.
    /// </summary>
    public static bool Overlaps(
        DateTime existingStart, DateTime existingEnd, DateTime requestedStart, DateTime requestedEnd) =>
        existingStart < requestedEnd && existingEnd > requestedStart;

    /// <summary>
    /// BR-02: true when the slot ends after it starts and the car park stays open for all of it.
    /// The slot is in UTC; opening hours are in Cameroon time.
    /// </summary>
    public static bool IsWithinOpeningHours(
        DateTime startUtc, DateTime endUtc, TimeOnly opens, TimeOnly closes, bool isOpen24Hours)
    {
        if (startUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Start must be UTC.", nameof(startUtc));
        if (endUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("End must be UTC.", nameof(endUtc));

        if (endUtc <= startUtc) return false;
        if (isOpen24Hours) return true;

        var start = startUtc.ToCameroonDateTime();
        var end = endUtc.ToCameroonDateTime();

        // Before today's opening time, only an overnight period that began yesterday can still be open.
        var openingDay = TimeOnly.FromDateTime(start) >= opens ? start.Date : start.Date.AddDays(-1);
        // Closing at or before the opening time means closing on the next day, for example 18:00 to 06:00.
        var closingDay = closes > opens ? openingDay : openingDay.AddDays(1);

        return end <= closingDay + closes.ToTimeSpan();
    }
}
