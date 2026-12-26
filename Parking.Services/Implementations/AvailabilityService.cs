using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Exceptions;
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
        var now = clock.GetUtcNow().UtcDateTime;
        ReservationRules.EnsureValidSlot(request.StartUtc, request.EndUtc, now);

        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var lots = context.ParkingLots.AsNoTracking()
            .Where(x => x.IsActive && x.City == request.City)
            .Where(ReservationRules.IsOpenDuring(request.StartUtc, request.EndUtc));
        var text = request.Text?.Trim();
        if (!string.IsNullOrEmpty(text)) lots = lots.Where(x => x.Name.Contains(text) || x.Address.Contains(text));

        var free = context.FreeSpaces(request.StartUtc, request.EndUtc, request.VehicleType, now);
        var results = lots.Select(x => new
        {
            Lot = x, FreeSpaces = free.Count(space => space.ParkingLevel.ParkingLotId == x.Id)
        });
        if (request.OnlyWithFreeSpaces) results = results.Where(x => x.FreeSpaces > 0);
        var sorted = request.Sort == ParkingSearchSort.Name
            ? results.OrderBy(x => x.Lot.Name)
            : results.OrderByDescending(x => x.FreeSpaces).ThenBy(x => x.Lot.Name);

        var page = await sorted.ThenBy(x => x.Lot.Id)
            .Select(x => new ParkingSearchItem(x.Lot.Id, x.Lot.Name, x.Lot.Address, x.Lot.City,
                x.Lot.OpeningTime, x.Lot.ClosingTime, x.Lot.IsOpen24Hours, x.FreeSpaces, null))
            .ToPagedResultAsync(request.PageNumber, request.PageSize, cancellationToken);

        var ids = page.Items.Select(x => x.Id).ToList();
        var rules = await context.PricingRulesAsync(ids, request.StartUtc, cancellationToken);
        var freeTypes = await free.Where(x => ids.Contains(x.ParkingLevel.ParkingLotId))
            .Select(x => new { x.ParkingLevel.ParkingLotId, x.Type }).Distinct().ToListAsync(cancellationToken);
        var types = ReservationRules.CompatibleSpaceTypes(request.VehicleType);
        return page with
        {
            Items = page.Items.Select(item => item with
            {
                // The type that automatic assignment would choose.
                EstimatedPriceXaf = rules.PriceFor(item.Id,
                    types.FirstOrDefault(type => freeTypes.Any(x => x.ParkingLotId == item.Id && x.Type == type), types[0]),
                    request.StartUtc, request.EndUtc)
            }).ToList()
        };
    }

    public async Task<int> CountFreeSpacesAsync(int parkingLotId, DateTime startUtc, DateTime endUtc,
        VehicleType vehicleType, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        if (!await context.IsOpenAsync(parkingLotId, startUtc, endUtc, cancellationToken)) return 0;
        return await context.FreeSpaces(startUtc, endUtc, vehicleType, clock.GetUtcNow().UtcDateTime)
            .CountAsync(x => x.ParkingLevel.ParkingLotId == parkingLotId, cancellationToken);
    }

    public async Task<IReadOnlyList<FreeSpaceItem>> FindFreeSpacesAsync(int parkingLotId, DateTime startUtc,
        DateTime endUtc, VehicleType vehicleType, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        if (!await context.IsOpenAsync(parkingLotId, startUtc, endUtc, cancellationToken)) return [];

        return await context.FreeSpaces(startUtc, endUtc, vehicleType, clock.GetUtcNow().UtcDateTime)
            .Where(x => x.ParkingLevel.ParkingLotId == parkingLotId)
            .BestFirst(vehicleType)
            .Select(x => new FreeSpaceItem(
                x.Id, x.ParkingLevel.LevelNumber, x.ParkingLevel.Name, x.SpaceNumber, x.Type))
            .ToListAsync(cancellationToken);
    }

    public async Task<ParkingMap> GetMapAsync(int parkingLotId, DateTime startUtc, DateTime endUtc,
        VehicleType vehicleType, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        ReservationRules.EnsureValidSlot(startUtc, endUtc, now);
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        if (!await context.IsOpenAsync(parkingLotId, startUtc, endUtc, cancellationToken))
            throw new BusinessRuleException("The car park is not open for the whole stay.");

        var lot = await context.ParkingLots.AsNoTracking().SingleAsync(x => x.Id == parkingLotId, cancellationToken);
        var types = ReservationRules.CompatibleSpaceTypes(vehicleType);
        var free = context.FreeSpaces(startUtc, endUtc, vehicleType, now);
        var spaces = await context.ParkingSpaces.AsNoTracking()
            .Where(x => x.ParkingLevel.ParkingLotId == parkingLotId && x.ParkingLevel.IsActive && x.IsActive)
            // Shorter numbers first, so that A2 comes before A10.
            .OrderBy(x => x.ParkingLevel.LevelNumber).ThenBy(x => x.ParkingLevelId)
            .ThenBy(x => x.SpaceNumber.Length).ThenBy(x => x.SpaceNumber)
            .Select(x => new MapSpace(x.Id, x.ParkingLevel.LevelNumber, x.ParkingLevel.Name, x.SpaceNumber, x.Type,
                !types.Contains(x.Type) ? MapSpaceState.NotCompatible
                    : free.Any(f => f.Id == x.Id) ? MapSpaceState.Free : MapSpaceState.Taken, null))
            .ToListAsync(cancellationToken);
        var rules = await context.PricingRulesAsync([parkingLotId], startUtc, cancellationToken);
        var bestType = types.FirstOrDefault(type => spaces.Any(x => x.Type == type && x.State == MapSpaceState.Free), types[0]);
        return new ParkingMap(lot.Name, lot.Address, lot.City, PriceOf(bestType),
            spaces.Select(x => x with { PriceXaf = PriceOf(x.Type) }).ToList());

        long? PriceOf(ParkingSpaceType type) => rules.PriceFor(parkingLotId, type, startUtc, endUtc);
    }
}
