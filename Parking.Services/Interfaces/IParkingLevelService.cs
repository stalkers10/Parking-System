
using Parking.Services.DTOs;

namespace Parking.Services.Interfaces;

public interface IParkingLevelService
{
    Task<IReadOnlyList<ParkingLevelDto>> GetByParkingLotAsync(
        int parkingLotId);

    Task<ParkingLevelDto?> GetByIdAsync(int id);

    Task<ParkingLevelDto> CreateAsync(
        CreateParkingLevelRequest request);

    Task<bool> UpdateAsync(
        int id,
        CreateParkingLevelRequest request);

    Task<bool> DeactivateAsync(int id);

    Task<bool> ActivateAsync(int id);
}
