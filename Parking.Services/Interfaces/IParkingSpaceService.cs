
using Parking.Services.DTOs;
using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IParkingSpaceService
{
    Task<IReadOnlyList<ParkingSpaceDto>> GetByLevelAsync(
        int parkingLevelId);

    Task<PagedResult<ParkingSpaceDto>> ListAsync(SpaceListRequest request);

    Task<ParkingSpaceDto?> GetByIdAsync(int id);

    Task<ParkingSpaceDto> CreateAsync(
        CreateParkingSpaceRequest request);

    Task<bool> UpdateAsync(
        int id,
        CreateParkingSpaceRequest request);

    Task<bool> SetOutOfServiceAsync(int id, bool outOfService);

    Task<bool> DeactivateAsync(int id);

    Task<bool> ActivateAsync(int id);

    Task<int> GenerateSpacesAsync(
        int parkingLevelId,
        int numberOfSpaces,
        string prefix);
}
