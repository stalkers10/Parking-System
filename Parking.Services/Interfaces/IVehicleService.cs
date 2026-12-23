using Parking.Data.Entities;
using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IVehicleService
{
    Task<IReadOnlyList<VehicleItem>> ListAsync(string userId, CancellationToken cancellationToken = default);
    Task AddAsync(string userId, string plate, VehicleType type, CancellationToken cancellationToken = default);
    Task UpdateAsync(string userId, int vehicleId, string plate, VehicleType type, CancellationToken cancellationToken = default);
    Task DeleteAsync(string userId, int vehicleId, CancellationToken cancellationToken = default);
}
