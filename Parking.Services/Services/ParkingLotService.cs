
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.DTOs;
using Parking.Services.Interfaces;

namespace Parking.Services.Services;

public class ParkingLotService(IDbContextFactory<ApplicationDbContext> factory) : IParkingLotService
{
    public async Task<IReadOnlyList<ParkingLotDto>> GetAllAsync()
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.ParkingLots
            .AsNoTracking()
            .OrderBy(p => p.City)
            .ThenBy(p => p.Name)
            .Select(p => new ParkingLotDto
            {
                Id = p.Id,
                Name = p.Name,
                Address = p.Address,
                City = p.City,
                Latitude = p.Latitude,
                Longitude = p.Longitude,
                IsActive = p.IsActive,
                IsOpen24Hours = p.IsOpen24Hours,
                OpeningTime = p.OpeningTime,
                ClosingTime = p.ClosingTime,
                TotalLevels = p.Levels.Count()
            })
            .ToListAsync();
    }

    public async Task<ParkingLotDto?> GetByIdAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.ParkingLots
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new ParkingLotDto
            {
                Id = p.Id,
                Name = p.Name,
                Address = p.Address,
                City = p.City,
                Latitude = p.Latitude,
                Longitude = p.Longitude,
                IsActive = p.IsActive,
                IsOpen24Hours = p.IsOpen24Hours,
                OpeningTime = p.OpeningTime,
                ClosingTime = p.ClosingTime,
                TotalLevels = p.Levels.Count()
            })
            .FirstOrDefaultAsync();
    }

    public async Task<ParkingLotDto> CreateAsync(
        CreateParkingLotRequest request)
    {
        await using var context = await factory.CreateDbContextAsync();
        ValidateRequest(request);

        bool exists = await context.ParkingLots.AnyAsync(p =>
            p.Name == request.Name &&
            p.City == request.City);

        if (exists)
        {
            throw new InvalidOperationException(
                "A car park with this name already exists in this city.");
        }

        var parkingLot = new ParkingLot
        {
            Name = request.Name.Trim(),
            Address = request.Address.Trim(),
            City = request.City.Trim(),
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            OpeningTime = request.OpeningTime,
            ClosingTime = request.ClosingTime,
            IsOpen24Hours = request.IsOpen24Hours,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        context.ParkingLots.Add(parkingLot);

        await context.SaveChangesAsync();

        return new ParkingLotDto
        {
            Id = parkingLot.Id,
            Name = parkingLot.Name,
            Address = parkingLot.Address,
            City = parkingLot.City,
            Latitude = parkingLot.Latitude,
            Longitude = parkingLot.Longitude,
            IsActive = parkingLot.IsActive,
            IsOpen24Hours = parkingLot.IsOpen24Hours,
            OpeningTime = parkingLot.OpeningTime,
            ClosingTime = parkingLot.ClosingTime,
            TotalLevels = 0
        };
    }

    public async Task<bool> UpdateAsync(
        int id,
        CreateParkingLotRequest request)
    {
        await using var context = await factory.CreateDbContextAsync();
        ValidateRequest(request);

        var parkingLot = await context.ParkingLots
            .FirstOrDefaultAsync(p => p.Id == id);

        if (parkingLot == null)
            return false;

        bool duplicate = await context.ParkingLots.AnyAsync(p =>
            p.Id != id &&
            p.Name == request.Name &&
            p.City == request.City);

        if (duplicate)
        {
            throw new InvalidOperationException(
                "Another car park with this name already exists in this city.");
        }

        parkingLot.Name = request.Name.Trim();
        parkingLot.Address = request.Address.Trim();
        parkingLot.City = request.City.Trim();
        parkingLot.Latitude = request.Latitude;
        parkingLot.Longitude = request.Longitude;
        parkingLot.OpeningTime = request.OpeningTime;
        parkingLot.ClosingTime = request.ClosingTime;
        parkingLot.IsOpen24Hours = request.IsOpen24Hours;

        await context.SaveChangesAsync();

        return true;
    }

    public async Task<bool> ActivateAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        return await context.ParkingLots.Where(x => x.Id == id)
            .ExecuteUpdateAsync(x => x.SetProperty(e => e.IsActive, true)) > 0;
    }

    public async Task<bool> DeactivateAsync(int id)
    {
        await using var context = await factory.CreateDbContextAsync();
        var parkingLot = await context.ParkingLots
            .FirstOrDefaultAsync(p => p.Id == id);

        if (parkingLot == null)
            return false;

        parkingLot.IsActive = false;

        await context.SaveChangesAsync();

        return true;
    }

    private static void ValidateRequest(
        CreateParkingLotRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException("Car park name is required.");

        if (string.IsNullOrWhiteSpace(request.Address))
            throw new ArgumentException("Address is required.");

        if (string.IsNullOrWhiteSpace(request.City))
            throw new ArgumentException("City is required.");

        if (request.Latitude is < -90 or > 90)
            throw new ArgumentException("Invalid latitude.");

        if (request.Longitude is < -180 or > 180)
            throw new ArgumentException("Invalid longitude.");
    }
}
