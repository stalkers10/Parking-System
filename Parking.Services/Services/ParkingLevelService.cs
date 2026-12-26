
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.DTOs;
using Parking.Services.Interfaces;

namespace Parking.Services.Services;

public class ParkingLevelService : IParkingLevelService
{
    private readonly ApplicationDbContext _context;

    public ParkingLevelService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<ParkingLevelDto>>
        GetByParkingLotAsync(int parkingLotId)
    {
        return await _context.ParkingLevels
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
                TotalSpaces = _context.ParkingSpaces.Count(
                    s => s.ParkingLevelId == l.Id)
            })
            .ToListAsync();
    }

    public async Task<ParkingLevelDto?> GetByIdAsync(int id)
    {
        return await _context.ParkingLevels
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
                TotalSpaces = _context.ParkingSpaces.Count(
                    s => s.ParkingLevelId == l.Id)
            })
            .FirstOrDefaultAsync();
    }

    public async Task<ParkingLevelDto> CreateAsync(
        CreateParkingLevelRequest request)
    {
        ValidateRequest(request);

        var parkingLot = await _context.ParkingLots
            .FirstOrDefaultAsync(p =>
                p.Id == request.ParkingLotId && p.IsActive);

        if (parkingLot == null)
        {
            throw new InvalidOperationException(
                "The selected parking lot does not exist or is inactive.");
        }

        bool duplicate = await _context.ParkingLevels.AnyAsync(l =>
            l.ParkingLotId == request.ParkingLotId &&
            l.LevelNumber == request.LevelNumber);

        if (duplicate)
        {
            throw new InvalidOperationException(
                "This level number already exists in the selected parking lot.");
        }

        var level = new ParkingLevel
        {
            ParkingLotId = request.ParkingLotId,
            Name = request.Name.Trim(),
            LevelNumber = request.LevelNumber,
            IsActive = true
        };

        _context.ParkingLevels.Add(level);

        await _context.SaveChangesAsync();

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
        ValidateRequest(request);

        var level = await _context.ParkingLevels
            .FirstOrDefaultAsync(l => l.Id == id);

        if (level == null)
            return false;

        var parkingLot = await _context.ParkingLots
            .FirstOrDefaultAsync(p =>
                p.Id == request.ParkingLotId && p.IsActive);

        if (parkingLot == null)
        {
            throw new InvalidOperationException(
                "The selected parking lot does not exist or is inactive.");
        }

        bool duplicate = await _context.ParkingLevels.AnyAsync(l =>
            l.Id != id &&
            l.ParkingLotId == request.ParkingLotId &&
            l.LevelNumber == request.LevelNumber);

        if (duplicate)
        {
            throw new InvalidOperationException(
                "This level number already exists in the selected parking lot.");
        }

        level.ParkingLotId = request.ParkingLotId;
        level.Name = request.Name.Trim();
        level.LevelNumber = request.LevelNumber;

        await _context.SaveChangesAsync();

        return true;
    }

    public async Task<bool> DeactivateAsync(int id)
    {
        var level = await _context.ParkingLevels
            .FirstOrDefaultAsync(l => l.Id == id);

        if (level == null)
            return false;

        level.IsActive = false;

        await _context.SaveChangesAsync();

        return true;
    }

    private static void ValidateRequest(
        CreateParkingLevelRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ParkingLotId <= 0)
            throw new ArgumentException("A valid parking lot is required.");

        if (string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException("Level name is required.");

        if (request.LevelNumber < 0 || request.LevelNumber > 100)
            throw new ArgumentException("Invalid level number.");
    }
}
