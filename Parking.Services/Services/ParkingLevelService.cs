
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.DTOs;
using Parking.Services.Interfaces;

namespace Parking.Services.Services;

public class ParkingLevelService(IDbContextFactory<ApplicationDbContext> factory) : IParkingLevelService
{
    public async Task<IReadOnlyList<ParkingLevelDto>>
        GetByParkingLotAsync(int parkingLotId)
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.ParkingLevels
            .AsNoTracking()
            .Where(l => l.ParkingLotId == parkingLotId)
            .OrderBy(l => l.LevelNumber)
            .Select(l => new ParkingLevelDto
            {
                Id = l.Id,
                ParkingLotId = l.ParkingLotId,
                ParkingLotName = l.ParkingLot.Name,
                Name = l.Name,
                LevelNumber = l.LevelNumber,
                IsActive = l.IsActive,
                TotalSpaces = context.ParkingSpaces.Count(
                    s => s.ParkingLevelId == l.Id)
            })
            .ToListAsync();
    }

    public async Task<ParkingLevelDto?> GetByIdAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.ParkingLevels
            .AsNoTracking()
            .Where(l => l.Id == id)
            .Select(l => new ParkingLevelDto
            {
                Id = l.Id,
                ParkingLotId = l.ParkingLotId,
                ParkingLotName = l.ParkingLot.Name,
                Name = l.Name,
                LevelNumber = l.LevelNumber,
                IsActive = l.IsActive,
                TotalSpaces = context.ParkingSpaces.Count(
                    s => s.ParkingLevelId == l.Id)
            })
            .FirstOrDefaultAsync();
    }

    public async Task<ParkingLevelDto> CreateAsync(
        CreateParkingLevelRequest request)
    {
        await using var context = await factory.CreateDbContextAsync();
        ValidateRequest(request);

        var parkingLot = await context.ParkingLots
            .FirstOrDefaultAsync(p =>
                p.Id == request.ParkingLotId && p.IsActive);

        if (parkingLot == null)
        {
            throw new InvalidOperationException(
                "The selected car park does not exist or is inactive.");
        }

        bool duplicate = await context.ParkingLevels.AnyAsync(l =>
            l.ParkingLotId == request.ParkingLotId &&
            l.LevelNumber == request.LevelNumber);

        if (duplicate)
        {
            throw new InvalidOperationException(
                "This level number already exists in the selected car park.");
        }

        var level = new ParkingLevel
        {
            ParkingLotId = request.ParkingLotId,
            Name = request.Name.Trim(),
            LevelNumber = request.LevelNumber,
            IsActive = true
        };

        context.ParkingLevels.Add(level);

        await context.SaveChangesAsync();

        return new ParkingLevelDto
        {
            Id = level.Id,
            ParkingLotId = level.ParkingLotId,
            ParkingLotName = parkingLot.Name,
            Name = level.Name,
            LevelNumber = level.LevelNumber,
            IsActive = level.IsActive,
            TotalSpaces = 0
        };
    }

    public async Task<bool> UpdateAsync(
        int id,
        CreateParkingLevelRequest request)
    {
        await using var context = await factory.CreateDbContextAsync();
        ValidateRequest(request);

        var level = await context.ParkingLevels
            .FirstOrDefaultAsync(l => l.Id == id);

        if (level == null)
            return false;

        var parkingLot = await context.ParkingLots
            .FirstOrDefaultAsync(p =>
                p.Id == request.ParkingLotId && p.IsActive);

        if (parkingLot == null)
        {
            throw new InvalidOperationException(
                "The selected car park does not exist or is inactive.");
        }

        bool duplicate = await context.ParkingLevels.AnyAsync(l =>
            l.Id != id &&
            l.ParkingLotId == request.ParkingLotId &&
            l.LevelNumber == request.LevelNumber);

        if (duplicate)
        {
            throw new InvalidOperationException(
                "This level number already exists in the selected car park.");
        }

        level.ParkingLotId = request.ParkingLotId;
        level.Name = request.Name.Trim();
        level.LevelNumber = request.LevelNumber;

        await context.SaveChangesAsync();

        return true;
    }

    public async Task<bool> ActivateAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.ParkingLevels.Where(x => x.Id == id)
            .ExecuteUpdateAsync(x => x.SetProperty(e => e.IsActive, true)) > 0;
    }

    public async Task<bool> DeactivateAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        var level = await context.ParkingLevels
            .FirstOrDefaultAsync(l => l.Id == id);

        if (level == null)
            return false;

        level.IsActive = false;

        await context.SaveChangesAsync();

        return true;
    }

    private static void ValidateRequest(
        CreateParkingLevelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ParkingLotId <= 0)
            throw new ArgumentException("A valid car park is required.");

        if (string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException("Level name is required.");

        if (request.LevelNumber < 0 || request.LevelNumber > 100)
            throw new ArgumentException("Invalid level number.");
    }
}
