
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.DTOs;
using Parking.Services.Interfaces;

namespace Parking.Services.Services;

public class ManagerDashboardService : IManagerDashboardService
{
    private readonly ApplicationDbContext _context;

    public ManagerDashboardService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<ManagerDashboardDto> GetDashboardAsync()
    {
        var lots = await _context.ParkingLots
            .AsNoTracking()
            .Where(l => l.IsActive)
            .Select(l => new
            {
                l.Id,
                l.Name,
                Spaces = l.Levels
                    .Where(level => level.IsActive)
                    .SelectMany(level => _context.ParkingSpaces
                        .Where(s => s.ParkingLevelId == level.Id
                                    && s.IsActive))
                    .Select(s => s.Status)
            })
            .ToListAsync();

        var result = new ManagerDashboardDto
        {
            TotalParkingLots = lots.Count,
            TotalLevels = await _context.ParkingLevels
                .CountAsync(l => l.IsActive &&
                    l.ParkingLot.IsActive)
        };

        foreach (var lot in lots)
        {
            var statuses = lot.Spaces.ToList();

            int total = statuses.Count;
            int available = statuses.Count(
                s => s == ParkingSpaceStatus.Available);
            int occupied = statuses.Count(
                s => s == ParkingSpaceStatus.Occupied);
            int reserved = statuses.Count(
                s => s == ParkingSpaceStatus.Reserved);
            int outOfService = statuses.Count(
                s => s == ParkingSpaceStatus.OutOfService);

            int operational = total - outOfService;

            decimal occupancy = operational == 0
                ? 0
                : Math.Round((decimal)occupied / operational * 100, 2);

            result.TotalSpaces += total;
            result.AvailableSpaces += available;
            result.OccupiedSpaces += occupied;
            result.ReservedSpaces += reserved;
            result.OutOfServiceSpaces += outOfService;

            result.ParkingLots.Add(new ParkingLotOccupancyDto
            {
                ParkingLotId = lot.Id,
                ParkingLotName = lot.Name,
                TotalSpaces = total,
                AvailableSpaces = available,
                OccupiedSpaces = occupied,
                ReservedSpaces = reserved,
                OutOfServiceSpaces = outOfService,
                OccupancyRate = occupancy
            });
        }

        int totalOperational =
            result.TotalSpaces - result.OutOfServiceSpaces;

        result.OccupancyRate = totalOperational == 0
            ? 0
            : Math.Round(
                (decimal)result.OccupiedSpaces /
                totalOperational * 100, 2);

        return result;
    }
}
