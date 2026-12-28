using Parking.Services.DTOs;

namespace Parking.Services.Interfaces;

public interface IParkingLotService
{
    Task<IReadOnlyList<ParkingLotDto>> GetAllAsync();

    Task<ParkingLotDto?> GetByIdAsync(int id);

    Task<ParkingLotDto> CreateAsync(CreateParkingLotRequest request);

    Task<bool> UpdateAsync(int id, CreateParkingLotRequest request);

    Task<bool> DeactivateAsync(int id);

    Task<bool> ActivateAsync(int id);
}