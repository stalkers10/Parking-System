using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Interfaces;
using Parking.Services.Models;

namespace Parking.Services.Implementations;

public sealed class VehicleService(IDbContextFactory<ApplicationDbContext> factory) : IVehicleService
{
    public async Task<IReadOnlyList<VehicleItem>> ListAsync(string userId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        return await context.Vehicles.AsNoTracking().Where(x => x.UserId == userId)
            .OrderBy(x => x.Plate)
            .Select(x => new VehicleItem(x.Id, x.Plate, x.Type))
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(string userId, string plate, VehicleType type, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var vehicle = new Vehicle { UserId = userId };
        context.Vehicles.Add(vehicle);
        await SaveAsync(context, vehicle, plate, type, cancellationToken);
    }

    public async Task UpdateAsync(string userId, int vehicleId, string plate, VehicleType type,
        CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var vehicle = await FindOwnedAsync(context, userId, vehicleId, cancellationToken);
        await SaveAsync(context, vehicle, plate, type, cancellationToken);
    }

    public async Task DeleteAsync(string userId, int vehicleId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        context.Vehicles.Remove(await FindOwnedAsync(context, userId, vehicleId, cancellationToken));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            // Reservations are history, so the database keeps their vehicle.
            if (await context.Reservations.AnyAsync(x => x.VehicleId == vehicleId, cancellationToken))
                throw new InvalidOperationException("This vehicle has reservations, so it cannot be deleted.", ex);
            throw;
        }
    }

    private static async Task<Vehicle> FindOwnedAsync(
        ApplicationDbContext context, string userId, int vehicleId, CancellationToken cancellationToken) =>
        await context.Vehicles.SingleOrDefaultAsync(x => x.Id == vehicleId && x.UserId == userId, cancellationToken)
            ?? throw new KeyNotFoundException("Vehicle not found.");

    private static async Task SaveAsync(
        ApplicationDbContext context, Vehicle vehicle, string plate, VehicleType type, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(type)) throw new ArgumentException("Choose a valid vehicle type.");
        vehicle.Plate = NormalizePlate(plate);
        vehicle.Type = type;
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            // The unique index decides, so two simultaneous registrations cannot both succeed.
            if (await context.Vehicles.AsNoTracking()
                    .AnyAsync(x => x.Plate == vehicle.Plate && x.Id != vehicle.Id, cancellationToken))
                throw new InvalidOperationException("This licence plate is already registered.", ex);
            throw;
        }
    }

    // Stored without separators so "LT 123-AB" and "lt123ab" are the same plate.
    private static string NormalizePlate(string plate)
    {
        ArgumentNullException.ThrowIfNull(plate);
        var normalized = plate.Replace(" ", "").Replace("-", "").ToUpperInvariant();
        if (normalized.Length is < 2 or > 15 || !normalized.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException("A licence plate must have 2 to 15 letters or digits; spaces and hyphens are ignored.");
        return normalized;
    }
}
