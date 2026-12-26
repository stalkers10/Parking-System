using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Extensions;
using Parking.Services.Interfaces;
using Parking.Services.Models;
using Parking.Services.Rules;

namespace Parking.Services.Implementations;

public sealed class AvailabilityService(IDbContextFactory<ApplicationDbContext> factory, TimeProvider clock)
    : IAvailabilityService
{
    public async Task<IReadOnlyList<string>> ListCitiesAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        return await context.ParkingLots.AsNoTracking().Where(x => x.IsActive)
            .Select(x => x.City).Distinct().OrderBy(x => x)
            .ToListAsync(cancellationToken);
    }

    public async Task<PagedResult<ParkingSearchItem>> SearchAsync(ParkingSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        ReservationRules.EnsureValidSlot(request.StartUtc, request.EndUtc, clock.GetUtcNow().UtcDateTime);

        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var lots = context.ParkingLots.AsNoTracking()
            .Where(x => x.IsActive && x.City == request.City)
            .Where(ReservationRules.IsOpenDuring(request.StartUtc, request.EndUtc));
        var text = request.Text?.Trim();
        if (!string.IsNullOrEmpty(text)) lots = lots.Where(x => x.Name.Contains(text) || x.Address.Contains(text));

        var free = FreeSpaces(context, request.StartUtc, request.EndUtc, request.VehicleType);
        var price = TemporaryPrice.Estimate(request.StartUtc, request.EndUtc);
        var results = lots.Select(x => new
        {
            Lot = x, FreeSpaces = free.Count(space => space.ParkingLevel.ParkingLotId == x.Id)
        });
        if (request.OnlyWithFreeSpaces) results = results.Where(x => x.FreeSpaces > 0);
        var sorted = request.Sort == ParkingSearchSort.Name
            ? results.OrderBy(x => x.Lot.Name)
            : results.OrderByDescending(x => x.FreeSpaces).ThenBy(x => x.Lot.Name);

        return await sorted.ThenBy(x => x.Lot.Id)
            .Select(x => new ParkingSearchItem(x.Lot.Id, x.Lot.Name, x.Lot.Address, x.Lot.City,
                x.Lot.OpeningTime, x.Lot.ClosingTime, x.Lot.IsOpen24Hours, x.FreeSpaces, price))
            .ToPagedResultAsync(request.PageNumber, request.PageSize, cancellationToken);
    }

    public async Task<int> CountFreeSpacesAsync(int parkingLotId, DateTime startUtc, DateTime endUtc,
        VehicleType vehicleType, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        if (!await IsOpenAsync(context, parkingLotId, startUtc, endUtc, cancellationToken)) return 0;
        return await FreeSpaces(context, startUtc, endUtc, vehicleType)
            .CountAsync(x => x.ParkingLevel.ParkingLotId == parkingLotId, cancellationToken);
    }

    public async Task<IReadOnlyList<FreeSpaceItem>> FindFreeSpacesAsync(int parkingLotId, DateTime startUtc,
        DateTime endUtc, VehicleType vehicleType, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        if (!await IsOpenAsync(context, parkingLotId, startUtc, endUtc, cancellationToken)) return [];

        var bestType = ReservationRules.CompatibleSpaceTypes(vehicleType)[0];
        return await FreeSpaces(context, startUtc, endUtc, vehicleType)
            .Where(x => x.ParkingLevel.ParkingLotId == parkingLotId)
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

    // Free spaces of every car park: callers choose the car park and check that it is open.
    private static IQueryable<ParkingSpace> FreeSpaces(ApplicationDbContext context,
        DateTime startUtc, DateTime endUtc, VehicleType vehicleType)
    {
        var types = ReservationRules.CompatibleSpaceTypes(vehicleType);
        var taken = context.Reservations.Where(ReservationRules.TakesSpaceDuring(startUtc, endUtc));
        // Reserved and Occupied describe the space right now, not during the slot, so only reservations decide.
        return context.ParkingSpaces.AsNoTracking().Where(x =>
            x.ParkingLevel.IsActive
            && x.IsActive && x.Status != ParkingSpaceStatus.OutOfService
            && types.Contains(x.Type)
            && !taken.Any(reservation => reservation.ParkingSpaceId == x.Id));
    }
}
