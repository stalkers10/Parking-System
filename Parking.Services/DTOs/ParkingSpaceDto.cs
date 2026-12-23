
using Parking.Data.Entities;

namespace Parking.Services.DTOs;

public class ParkingSpaceDto
{
    public int Id { get; set; }

    public int ParkingLevelId { get; set; }

    public string LevelName { get; set; } = string.Empty;

    public string ParkingLotName { get; set; } = string.Empty;

    public string SpaceNumber { get; set; } = string.Empty;

    public ParkingSpaceType Type { get; set; }

    public ParkingSpaceStatus Status { get; set; }

    public bool IsActive { get; set; }
}
