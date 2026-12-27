using Parking.Data.Entities;

namespace Parking.Services.Models;

public sealed record SpaceListRequest(int ParkingLotId, int? ParkingLevelId = null, ParkingSpaceType? Type = null,
    ParkingSpaceStatus? Status = null, bool Removed = false, string? Search = null, int PageNumber = 1, int PageSize = 20);
