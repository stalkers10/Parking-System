
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.DTOs;
using Parking.Services.Interfaces;

namespace Parking.Services.Services;

public class ParkingSpaceService : IParkingSpaceService
{
    private readonly ApplicationDbContext _context;

    public ParkingSpaceService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<ParkingSpaceDto>> GetByLevelAsync(
        int parkingLevelId)
    {
        return await _context.ParkingSpaces
            .AsNoTracking()
            .Where(s => s.ParkingLevelId == parkingLevelId)
            .OrderBy(s => s.SpaceNumber)
            .Select(s => new ParkingSpaceDto
            {
                Id = s.Id,
                ParkingLevelId = s.ParkingLevelId,
                LevelName = s.ParkingLevel.Name,
                ParkingLotName = s.ParkingLevel.ParkingLot.Name,
                SpaceNumber = s.SpaceNumber,
                Type = s.Type,
                Status = s.Status,
                IsActive = s.IsActive
            })
            .ToListAsync();
    }

    public async Task<ParkingSpaceDto?> GetByIdAsync(int id)
    {
        return await _context.ParkingSpaces
            .AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new ParkingSpaceDto
            {
                Id = s.Id,
                ParkingLevelId = s.ParkingLevelId,
                LevelName = s.ParkingLevel.Name,
                ParkingLotName = s.ParkingLevel.ParkingLot.Name,
                SpaceNumber = s.SpaceNumber,
                Type = s.Type,
                Status = s.Status,
                IsActive = s.IsActive
            })
            .FirstOrDefaultAsync();
    }

    public async Task<ParkingSpaceDto> CreateAsync(
        CreateParkingSpaceRequest request)
    {
        ValidateRequest(request);

        var level = await _context.ParkingLevels
            .FirstOrDefaultAsync(l =>
                l.Id == request.ParkingLevelId && l.IsActive);

        if (level == null)
        {
            throw new InvalidOperationException(
                "The selected parking level does not exist or is inactive.");
        }

        string number = request.SpaceNumber.Trim();

        bool duplicate = await _context.ParkingSpaces.AnyAsync(s =>
            s.ParkingLevelId == request.ParkingLevelId &&
            s.SpaceNumber == number);

        if (duplicate)
        {
            throw new InvalidOperationException(
                "This space number already exists on this level.");
        }

        var space = new ParkingSpace
        {
            ParkingLevelId = request.ParkingLevelId,
            SpaceNumber = number,
            Type = request.Type,
            Status = ParkingSpaceStatus.Available,
            IsActive = true
        };

        _context.ParkingSpaces.Add(space);
        await _context.SaveChangesAsync();

        return await GetByIdAsync(space.Id)
            ?? throw new InvalidOperationException(
                "The parking space could not be retrieved after creation.");
    }

    public async Task<bool> UpdateAsync(
        int id,
        CreateParkingSpaceRequest request)
    {
        ValidateRequest(request);

        var space = await _context.ParkingSpaces
            .FirstOrDefaultAsync(s => s.Id == id);

        if (space == null)
            return false;

        var level = await _context.ParkingLevels
            .FirstOrDefaultAsync(l =>
                l.Id == request.ParkingLevelId && l.IsActive);

        if (level == null)
        {
            throw new InvalidOperationException(
                "The selected parking level does not exist or is inactive.");
        }

        string number = request.SpaceNumber.Trim();

        bool duplicate = await _context.ParkingSpaces.AnyAsync(s =>
            s.Id != id &&
            s.ParkingLevelId == request.ParkingLevelId &&
            s.SpaceNumber == number);

        if (duplicate)
        {
            throw new InvalidOperationException(
                "This space number already exists on this level.");
        }

        space.ParkingLevelId = request.ParkingLevelId;
        space.SpaceNumber = number;
        space.Type = request.Type;

        await _context.SaveChangesAsync();

        return true;
    }

    public async Task<bool> DeactivateAsync(int id)
    {
        var space = await _context.ParkingSpaces
            .FirstOrDefaultAsync(s => s.Id == id);

        if (space == null)
            return false;

        if (space.Status == ParkingSpaceStatus.Occupied ||
            space.Status == ParkingSpaceStatus.Reserved)
        {
            throw new InvalidOperationException(
                "An occupied or reserved space cannot be deactivated.");
        }

        space.IsActive = false;

        await _context.SaveChangesAsync();

        return true;
    }

    public async Task<int> GenerateSpacesAsync(
        int parkingLevelId,
        int numberOfSpaces,
        string prefix)
    {
        if (numberOfSpaces < 1 || numberOfSpaces > 500)
        {
            throw new ArgumentException(
                "The number of spaces must be between 1 and 500.");
        }

        if (string.IsNullOrWhiteSpace(prefix))
            throw new ArgumentException("A space prefix is required.");

        prefix = prefix.Trim();

        if (prefix.Length > 20)
            throw new ArgumentException(
                "The prefix cannot exceed 20 characters.");

        var level = await _context.ParkingLevels
            .FirstOrDefaultAsync(l =>
                l.Id == parkingLevelId && l.IsActive);

        if (level == null)
        {
            throw new InvalidOperationException(
                "The selected parking level does not exist or is inactive.");
        }

        var existingNumbers = await _context.ParkingSpaces
            .Where(s => s.ParkingLevelId == parkingLevelId)
            .Select(s => s.SpaceNumber)
            .ToListAsync();

        var existing = new HashSet<string>(
            existingNumbers,
            StringComparer.OrdinalIgnoreCase);

        var spaces = new List<ParkingSpace>();

        for (int i = 1; i <= numberOfSpaces; i++)
        {
            string number = $"{prefix}-{i:D3}";

            if (existing.Contains(number))
            {
                throw new InvalidOperationException(
                    $"Space number {number} already exists. No spaces were generated.");
            }

            spaces.Add(new ParkingSpace
            {
                ParkingLevelId = parkingLevelId,
                SpaceNumber = number,
                Type = ParkingSpaceType.Standard,
                Status = ParkingSpaceStatus.Available,
                IsActive = true
            });
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        try
        {
            _context.ParkingSpaces.AddRange(spaces);
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        return spaces.Count;
    }

    private static void ValidateRequest(
        CreateParkingSpaceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ParkingLevelId <= 0)
            throw new ArgumentException("A valid parking level is required.");

        if (string.IsNullOrWhiteSpace(request.SpaceNumber))
            throw new ArgumentException("Space number is required.");

        if (request.SpaceNumber.Trim().Length > 30)
            throw new ArgumentException(
                "Space number cannot exceed 30 characters.");

        if (!Enum.IsDefined(request.Type))
            throw new ArgumentException("Invalid parking space type.");
    }
}
