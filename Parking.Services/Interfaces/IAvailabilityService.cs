using Parking.Data.Entities;
using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IAvailabilityService
{
    // Cities that have an active car park, in alphabetical order.
    Task<IReadOnlyList<string>> ListCitiesAsync(CancellationToken cancellationToken = default);
    // Active car parks open for the whole slot. Throws BusinessRuleException when the slot itself is not valid.
    Task<PagedResult<ParkingSearchItem>> SearchAsync(ParkingSearchRequest request,
        CancellationToken cancellationToken = default);
    // Both return nothing when the car park is unknown, inactive or closed for part of the slot (BR-02).
    Task<int> CountFreeSpacesAsync(int parkingLotId, DateTime startUtc, DateTime endUtc, VehicleType vehicleType,
        CancellationToken cancellationToken = default);
    // The first space is the best one for automatic assignment.
    Task<IReadOnlyList<FreeSpaceItem>> FindFreeSpacesAsync(int parkingLotId, DateTime startUtc, DateTime endUtc,
        VehicleType vehicleType, CancellationToken cancellationToken = default);
}
