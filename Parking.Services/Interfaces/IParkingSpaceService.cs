
using Parking.Services.DTOs;

namespace Parking.Services.Interfaces;

public interface IParkingSpaceService
{
    Task<IReadOnlyList<ParkingSpaceDto>> GetByLevelAsync(
        int parkingLevelId);

    Task<ParkingSpaceDto?> GetByIdAsync(int id);

    Task<ParkingSpaceDto> CreateAsync(
        CreateParkingSpaceRequest request);

    Task<bool> UpdateAsync(
        int id,
        CreateParkingSpaceRequest request);

    Task<bool> DeactivateAsync(int id);

    Task<int> GenerateSpacesAsync(
        int parkingLevelId,
        int numberOfSpaces,
        string prefix);
}
