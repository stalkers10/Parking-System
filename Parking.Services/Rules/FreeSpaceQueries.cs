using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;

namespace Parking.Services.Rules;

/// <summary>
/// The one definition of a free space. Search uses it to show spaces and booking repeats it inside its
/// transaction, so they take the caller's context.
/// </summary>
internal static class FreeSpaceQueries
{
    // Free spaces of every car park: callers choose the car park and check that it is open.
    public static IQueryable<ParkingSpace> FreeSpaces(this ApplicationDbContext context,
        DateTime startUtc, DateTime endUtc, VehicleType vehicleType, DateTime nowUtc)
    {
        var types = ReservationRules.CompatibleSpaceTypes(vehicleType);
        var taken = context.Reservations.Where(ReservationRules.IsActive(nowUtc))
            .Where(ReservationRules.OverlapsSlot(startUtc, endUtc));
        // BR-10: time that a driver is paying for right now to stay longer.
        var extending = context.ReservationExtensions.Where(x => x.Status == ExtensionStatus.Pending && x.HoldUntilUtc > nowUtc
            && (x.Reservation.Status == ReservationStatus.Confirmed || x.Reservation.Status == ReservationStatus.InProgress)
            && x.OldEndUtc < endUtc && x.NewEndUtc > startUtc);
        // Reserved and Occupied describe the space right now, not during the slot, so only reservations decide.
        return context.ParkingSpaces.AsNoTracking().Where(x =>
            x.ParkingLevel.IsActive
            && x.IsActive && x.Status != ParkingSpaceStatus.OutOfService
            && types.Contains(x.Type)
            && !taken.Any(reservation => reservation.ParkingSpaceId == x.Id)
            && !extending.Any(extension => extension.Reservation.ParkingSpaceId == x.Id));
    }

    public static IOrderedQueryable<ParkingSpace> BestFirst(this IQueryable<ParkingSpace> spaces, VehicleType vehicleType)
    {
        var bestType = ReservationRules.CompatibleSpaceTypes(vehicleType)[0];
        return spaces.OrderBy(x => x.Type == bestType ? 0 : 1)
            .ThenBy(x => x.ParkingLevel.LevelNumber).ThenBy(x => x.SpaceNumber).ThenBy(x => x.Id);
    }

    public static async Task<bool> IsOpenAsync(this ApplicationDbContext context, int parkingLotId,
        DateTime startUtc, DateTime endUtc, CancellationToken cancellationToken)
    {
        var lot = await context.ParkingLots.AsNoTracking()
            .Where(x => x.Id == parkingLotId && x.IsActive)
            .Select(x => new { x.OpeningTime, x.ClosingTime, x.IsOpen24Hours })
            .SingleOrDefaultAsync(cancellationToken);
        return lot is not null && ReservationRules.IsWithinOpeningHours(
            startUtc, endUtc, lot.OpeningTime, lot.ClosingTime, lot.IsOpen24Hours);
    }
}
