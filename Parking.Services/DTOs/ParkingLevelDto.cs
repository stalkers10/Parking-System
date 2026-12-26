
namespace Parking.Services.DTOs;

public class ParkingLevelDto
{
    public int Id { get; set; }

    public int ParkingLotId { get; set; }

    public string ParkingLotName { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public int LevelNumber { get; set; }

    public bool IsActive { get; set; }

    public int TotalSpaces { get; set; }
}
