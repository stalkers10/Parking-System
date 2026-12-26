using System.Linq.Expressions;
using Parking.Data.Entities;
using Parking.Services.Exceptions;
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

    /// <summary>How long a space is kept for a driver who has not paid yet.</summary>
    public static readonly TimeSpan PaymentHold = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Reservations that count for BR-01 and BR-04: Confirmed, InProgress, and those waiting for payment
    /// until their hold ends. The hold ends by the clock, so no background job is needed to free the space.
    /// </summary>
    public static Expression<Func<Reservation, bool>> IsActive(DateTime nowUtc) =>
        x => x.Status == ReservationStatus.Confirmed || x.Status == ReservationStatus.InProgress
            || (x.Status == ReservationStatus.PendingPayment && x.HoldUntilUtc > nowUtc);

    /// <summary>
    /// BR-01 for database queries. Same comparison as <see cref="Overlaps"/>, written so EF Core can translate it to SQL.
    /// </summary>
    public static Expression<Func<Reservation, bool>> OverlapsSlot(DateTime startUtc, DateTime endUtc) =>
        x => x.StartUtc < endUtc && x.EndUtc > startUtc;

    /// <summary>
    /// BR-03: the space types a vehicle may use, best one first, so that automatic assignment
    /// keeps standard spaces for vehicles that have no other choice.
    /// </summary>
    public static IReadOnlyList<ParkingSpaceType> CompatibleSpaceTypes(VehicleType vehicleType) => vehicleType switch
    {
        VehicleType.Car => [ParkingSpaceType.Standard],
        VehicleType.Motorbike => [ParkingSpaceType.Motorcycle],
        VehicleType.Electric => [ParkingSpaceType.ElectricVehicle, ParkingSpaceType.Standard],
        VehicleType.DisabledAccess => [ParkingSpaceType.Accessible, ParkingSpaceType.Standard],
        _ => throw new ArgumentOutOfRangeException(nameof(vehicleType))
    };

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

    /// <summary>
    /// BR-02 for database queries: car parks that stay open for the whole slot.
    /// Same result as <see cref="IsWithinOpeningHours"/>, written so EF Core can translate it to SQL.
    /// </summary>
    public static Expression<Func<ParkingLot, bool>> IsOpenDuring(DateTime startUtc, DateTime endUtc)
    {
        var start = startUtc.ToCameroonDateTime();
        var end = endUtc.ToCameroonDateTime();
        var from = TimeOnly.FromDateTime(start);
        var until = TimeOnly.FromDateTime(end);
        var sameDay = start.Date == end.Date;
        var endsNextDay = end.Date == start.Date.AddDays(1);

        return x => x.IsOpen24Hours
            // Closes on the day it opens.
            || (x.ClosingTime > x.OpeningTime && sameDay && from >= x.OpeningTime && until <= x.ClosingTime)
            // Overnight, arriving after opening: open until the next day's closing time.
            || (x.ClosingTime <= x.OpeningTime && from >= x.OpeningTime
                && (sameDay || (endsNextDay && until <= x.ClosingTime)))
            // Overnight, arriving before opening: still open from the day before.
            || (x.ClosingTime <= x.OpeningTime && from < x.OpeningTime && sameDay && until <= x.ClosingTime);
    }

    /// <summary>BR-02 and BR-05: the slot must end after it starts and cannot start in the past.</summary>
    /// <exception cref="BusinessRuleException">The slot breaks one of these rules.</exception>
    public static void EnsureValidSlot(DateTime startUtc, DateTime endUtc, DateTime nowUtc)
    {
        if (endUtc <= startUtc) throw new BusinessRuleException("The departure must be after the arrival.");
        // Drivers choose whole minutes, so the current minute is not in the past yet.
        if (startUtc < nowUtc.AddTicks(-(nowUtc.Ticks % TimeSpan.TicksPerMinute)))
            throw new BusinessRuleException("The arrival cannot be in the past.");
    }
}
