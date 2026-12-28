
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.DTOs;
using Parking.Services.Exceptions;
using Parking.Services.Extensions;
using Parking.Services.Interfaces;
using Parking.Services.Models;
using Parking.Services.Rules;

namespace Parking.Services.Services;

public class ParkingSpaceService(IDbContextFactory<ApplicationDbContext> factory, TimeProvider clock) : IParkingSpaceService
{
    public async Task<IReadOnlyList<ParkingSpaceDto>> GetByLevelAsync(
        int parkingLevelId)
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.ParkingSpaces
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

    // FR-07, FR-26
    public async Task<PagedResult<ParkingSpaceDto>> ListAsync(SpaceListRequest request)
    {
        await using var context = await factory.CreateDbContextAsync();
        var now = clock.GetUtcNow().UtcDateTime;
        var spaces = context.ParkingSpaces.AsNoTracking()
            .Where(s => s.ParkingLevel.ParkingLotId == request.ParkingLotId && s.IsActive != request.Removed);
        if (request.ParkingLevelId is int levelId) spaces = spaces.Where(s => s.ParkingLevelId == levelId);
        if (request.Type is { } type) spaces = spaces.Where(s => s.Type == type);
        var search = request.Search?.Trim();
        if (!string.IsNullOrEmpty(search)) spaces = spaces.Where(s => s.SpaceNumber.Contains(search));

        // Bookings do not change the stored status, so a booked space only counts as reserved here.
        var items = spaces.Select(s => new
        {
            Space = s,
            Status = s.Status == ParkingSpaceStatus.Available && context.Reservations.Any(r => r.ParkingSpaceId == s.Id
                    && r.Status == ReservationStatus.Confirmed && r.StartUtc <= now && r.EndUtc > now)
                ? ParkingSpaceStatus.Reserved : s.Status
        });
        if (request.Status is { } status) items = items.Where(x => x.Status == status);

        // Shorter numbers first, so that A2 comes before A10.
        return await items.OrderBy(x => x.Space.ParkingLevel.LevelNumber).ThenBy(x => x.Space.ParkingLevelId)
            .ThenBy(x => x.Space.SpaceNumber.Length).ThenBy(x => x.Space.SpaceNumber)
            .Select(x => new ParkingSpaceDto
            {
                Id = x.Space.Id,
                ParkingLevelId = x.Space.ParkingLevelId,
                LevelName = x.Space.ParkingLevel.Name,
                ParkingLotName = x.Space.ParkingLevel.ParkingLot.Name,
                SpaceNumber = x.Space.SpaceNumber,
                Type = x.Space.Type,
                Status = x.Status,
                IsActive = x.Space.IsActive
            })
            .ToPagedResultAsync(request.PageNumber, request.PageSize);
    }

    public async Task<ParkingSpaceDto?> GetByIdAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.ParkingSpaces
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
        await using var context = await factory.CreateDbContextAsync();
        ValidateRequest(request);

        var level = await context.ParkingLevels
            .FirstOrDefaultAsync(l =>
                l.Id == request.ParkingLevelId && l.IsActive);

        if (level == null)
        {
            throw new InvalidOperationException(
                "The selected parking level does not exist or is inactive.");
        }

        string number = request.SpaceNumber.Trim();

        bool duplicate = await context.ParkingSpaces.AnyAsync(s =>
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

        context.ParkingSpaces.Add(space);
        await context.SaveChangesAsync();

        return await GetByIdAsync(space.Id)
            ?? throw new InvalidOperationException(
                "The parking space could not be retrieved after creation.");
    }

    public async Task<bool> UpdateAsync(
        int id,
        CreateParkingSpaceRequest request)
    {
        await using var context = await factory.CreateDbContextAsync();
        ValidateRequest(request);

        var space = await context.ParkingSpaces
            .FirstOrDefaultAsync(s => s.Id == id);

        if (space == null)
            return false;

        var level = await context.ParkingLevels
            .FirstOrDefaultAsync(l =>
                l.Id == request.ParkingLevelId && l.IsActive);

        if (level == null)
        {
            throw new InvalidOperationException(
                "The selected parking level does not exist or is inactive.");
        }

        string number = request.SpaceNumber.Trim();

        bool duplicate = await context.ParkingSpaces.AnyAsync(s =>
            s.Id != id &&
            s.ParkingLevelId == request.ParkingLevelId &&
            s.SpaceNumber == number);

        if (duplicate)
        {
            throw new InvalidOperationException(
                "This space number already exists on this level.");
        }

        // The driver chose this type and place.
        if (space.ParkingLevelId != request.ParkingLevelId || space.Type != request.Type)
            await EnsureNotInUseAsync(context, space);

        space.ParkingLevelId = request.ParkingLevelId;
        space.SpaceNumber = number;
        space.Type = request.Type;

        await context.SaveChangesAsync();

        return true;
    }

    public async Task<bool> SetOutOfServiceAsync(int id, bool outOfService)
    {
        await using var context = await factory.CreateDbContextAsync();
        var space = await context.ParkingSpaces.FirstOrDefaultAsync(s => s.Id == id);
        if (space == null)
            return false;

        if (outOfService)
        {
            await EnsureNotInUseAsync(context, space);
            space.Status = ParkingSpaceStatus.OutOfService;
        }
        else if (space.Status == ParkingSpaceStatus.OutOfService)
        {
            space.Status = ParkingSpaceStatus.Available;
        }

        await context.SaveChangesAsync();

        return true;
    }

    public async Task<bool> ActivateAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.ParkingSpaces.Where(x => x.Id == id)
            .ExecuteUpdateAsync(x => x.SetProperty(e => e.IsActive, true)) > 0;
    }

    public async Task<bool> DeactivateAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        var space = await context.ParkingSpaces
            .FirstOrDefaultAsync(s => s.Id == id);

        if (space == null)
            return false;

        await EnsureNotInUseAsync(context, space);

        space.IsActive = false;

        await context.SaveChangesAsync();

        return true;
    }

    public async Task<int> GenerateSpacesAsync(
        int parkingLevelId,
        int numberOfSpaces,
        string prefix)
    {
        await using var context = await factory.CreateDbContextAsync();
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

        var level = await context.ParkingLevels
            .FirstOrDefaultAsync(l =>
                l.Id == parkingLevelId && l.IsActive);

        if (level == null)
        {
            throw new InvalidOperationException(
                "The selected parking level does not exist or is inactive.");
        }

        var existingNumbers = await context.ParkingSpaces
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
            await context.Database.BeginTransactionAsync();

        try
        {
            context.ParkingSpaces.AddRange(spaces);
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        return spaces.Count;
    }

    private async Task EnsureNotInUseAsync(ApplicationDbContext context, ParkingSpace space)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (space.Status == ParkingSpaceStatus.Occupied
            || await context.Reservations.Where(ReservationRules.IsActive(now)).AnyAsync(r => r.ParkingSpaceId == space.Id
                && (r.EndUtc > now || r.Status == ReservationStatus.InProgress)))
        {
            throw new BusinessRuleException(
                $"Space {space.SpaceNumber} is occupied or has upcoming reservations. Try again once they are over.");
        }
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
