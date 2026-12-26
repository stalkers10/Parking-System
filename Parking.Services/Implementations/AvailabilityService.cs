using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Interfaces;
using Parking.Services.Models;
using Parking.Services.Rules;

namespace Parking.Services.Implementations;

public sealed class AvailabilityService(IDbContextFactory<ApplicationDbContext> factory) : IAvailabilityService
{
    public async Task<int> CountFreeSpacesAsync(int parkingLotId, DateTime startUtc, DateTime endUtc,
        VehicleType vehicleType, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        if (!await IsOpenAsync(context, parkingLotId, startUtc, endUtc, cancellationToken)) return 0;
        return await FreeSpaces(context, parkingLotId, startUtc, endUtc, vehicleType).CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<FreeSpaceItem>> FindFreeSpacesAsync(int parkingLotId, DateTime startUtc,
        DateTime endUtc, VehicleType vehicleType, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        if (!await IsOpenAsync(context, parkingLotId, startUtc, endUtc, cancellationToken)) return [];

        var bestType = ReservationRules.CompatibleSpaceTypes(vehicleType)[0];
        return await FreeSpaces(context, parkingLotId, startUtc, endUtc, vehicleType)
            .OrderBy(x => x.Type == bestType ? 0 : 1)
            .ThenBy(x => x.ParkingLevel.LevelNumber).ThenBy(x => x.SpaceNumber).ThenBy(x => x.Id)
            .Select(x => new FreeSpaceItem(
                x.Id, x.ParkingLevel.LevelNumber, x.ParkingLevel.Name, x.SpaceNumber, x.Type))
            .ToListAsync(cancellationToken);
    }

    private static async Task<bool> IsOpenAsync(ApplicationDbContext context, int parkingLotId,
        DateTime startUtc, DateTime endUtc, CancellationToken cancellationToken)
    {
        var lot = await context.ParkingLots.AsNoTracking()
            .Where(x => x.Id == parkingLotId && x.IsActive)
            .Select(x => new { x.OpeningTime, x.ClosingTime, x.IsOpen24Hours })
            .SingleOrDefaultAsync(cancellationToken);
        return lot is not null && ReservationRules.IsWithinOpeningHours(
            startUtc, endUtc, lot.OpeningTime, lot.ClosingTime, lot.IsOpen24Hours);
    }

    private static IQueryable<ParkingSpace> FreeSpaces(ApplicationDbContext context, int parkingLotId,
        DateTime startUtc, DateTime endUtc, VehicleType vehicleType)
    {
        var types = ReservationRules.CompatibleSpaceTypes(vehicleType);
        var taken = context.Reservations.Where(ReservationRules.TakesSpaceDuring(startUtc, endUtc));
        // Reserved and Occupied describe the space right now, not during the slot, so only reservations decide.
        return context.ParkingSpaces.AsNoTracking().Where(x =>
            x.ParkingLevel.ParkingLotId == parkingLotId && x.ParkingLevel.IsActive
            && x.IsActive && x.Status != ParkingSpaceStatus.OutOfService
            && types.Contains(x.Type)
            && !taken.Any(reservation => reservation.ParkingSpaceId == x.Id));
    }
}
