
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.DTOs;
using Parking.Services.Exceptions;
using Parking.Services.Extensions;
using Parking.Services.Interfaces;
using Parking.Services.Models;

namespace Parking.Services.Services;

public class ManagerDashboardService(IDbContextFactory<ApplicationDbContext> factory, TimeProvider clock) : IManagerDashboardService
{
    public async Task<ManagerDashboardDto> GetDashboardAsync()
    {
        await using var context = await factory.CreateDbContextAsync();
        var lots = await context.ParkingLots
            .AsNoTracking()
            .Where(l => l.IsActive)
            .Select(l => new
            {
                l.Id,
                l.Name,
                Spaces = l.Levels
                    .Where(level => level.IsActive)
                    .SelectMany(level => context.ParkingSpaces
                        .Where(s => s.ParkingLevelId == level.Id
                                    && s.IsActive))
                    .Select(s => s.Status)
            })
            .ToListAsync();

        var result = new ManagerDashboardDto
        {
            TotalParkingLots = lots.Count,
            TotalLevels = await context.ParkingLevels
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

    public async Task<ManagerActivity> GetActivityAsync(DateOnly from, DateOnly through)
    {
        var days = through.DayNumber - from.DayNumber + 1;
        if (days < 1) throw new BusinessRuleException("'From' must be the same day as 'Through' or earlier.");
        // The slots of the whole period are read into memory.
        if (days > 366) throw new BusinessRuleException("Choose a period of one year or less.");

        var fromUtc = from.ToDateTime(TimeOnly.MinValue).FromCameroonToUtc();
        var untilUtc = fromUtc.AddDays(days);
        var now = clock.GetUtcNow().UtcDateTime;
        await using var context = await factory.CreateDbContextAsync();

        var lots = await context.ParkingLots.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new
            {
                x.Id, x.Name, x.OpeningTime, x.ClosingTime, x.IsOpen24Hours,
                Spaces = context.ParkingSpaces.Count(s => s.ParkingLevel.ParkingLotId == x.Id && s.ParkingLevel.IsActive
                    && s.IsActive && s.Status != ParkingSpaceStatus.OutOfService)
            }).ToListAsync();

        // HoldUntilUtc is only empty once the booking was paid.
        var paid = context.Reservations.AsNoTracking()
            .Where(x => x.HoldUntilUtc == null && x.Status != ReservationStatus.PendingPayment);
        var counts = await paid.Where(x => x.StartUtc >= fromUtc && x.StartUtc < untilUtc)
            .GroupBy(x => new
            {
                x.ParkingSpace.ParkingLevel.ParkingLotId, x.Status,
                // No entry is possible after the end, so the driver did not come even if nothing expired it yet.
                Missed = x.Status == ReservationStatus.Expired || (x.Status == ReservationStatus.Confirmed && x.EndUtc <= now)
            })
            .Select(x => new { x.Key.ParkingLotId, x.Key.Status, x.Key.Missed, Count = x.Count() }).ToListAsync();
        var slots = await paid.Where(x => x.StartUtc < untilUtc && x.EndUtc > fromUtc
                && (x.Status == ReservationStatus.InProgress || x.Status == ReservationStatus.Completed
                    || (x.Status == ReservationStatus.Confirmed && x.EndUtc > now)))
            .Select(x => new { x.ParkingSpace.ParkingLevel.ParkingLotId, x.StartUtc, x.EndUtc }).ToListAsync();

        var bookedHours = lots.ToDictionary(x => x.Id, _ => new double[24]);
        foreach (var slot in slots)
        {
            if (!bookedHours.TryGetValue(slot.ParkingLotId, out var hours)) continue;
            var end = slot.EndUtc < untilUtc ? slot.EndUtc : untilUtc;
            for (var time = slot.StartUtc > fromUtc ? slot.StartUtc : fromUtc; time < end;)
            {
                var nextHour = time.Date.AddHours(time.Hour + 1);
                var next = nextHour < end ? nextHour : end;
                hours[time.ToCameroonDateTime().Hour] += (next - time).TotalHours;
                time = next;
            }
        }

        return new ManagerActivity(
            lots.Select(x =>
            {
                // Closing at the opening time means open all day. Subtracting two times wraps around midnight.
                var openHours = x.IsOpen24Hours || x.OpeningTime == x.ClosingTime ? 24 : (x.ClosingTime - x.OpeningTime).TotalHours;
                return new CarParkActivity(x.Id, x.Name, x.Spaces, counts.Where(c => c.ParkingLotId == x.Id).Sum(c => c.Count),
                    Share(bookedHours[x.Id].Sum(), x.Spaces * days * openHours),
                    bookedHours[x.Id].Select(hours => Share(hours, x.Spaces * days)).ToList());
            }).ToList(),
            counts.Sum(x => x.Count),
            counts.Where(x => x.Status == ReservationStatus.Cancelled).Sum(x => x.Count),
            counts.Where(x => x.Missed).Sum(x => x.Count));

        // Spaces removed since then can still have old bookings, so the share could pass 1.
        static double Share(double booked, double total) => total > 0 ? Math.Min(1, booked / total) : 0;
    }
}
