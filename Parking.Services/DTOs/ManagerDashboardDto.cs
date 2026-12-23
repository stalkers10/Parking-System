
namespace Parking.Services.DTOs;

public class ManagerDashboardDto
{
    public int TotalParkingLots { get; set; }

    public int TotalLevels { get; set; }

    public int TotalSpaces { get; set; }

    public int AvailableSpaces { get; set; }

    public int OccupiedSpaces { get; set; }

    public int ReservedSpaces { get; set; }

    public int OutOfServiceSpaces { get; set; }

    public decimal OccupancyRate { get; set; }

    public List<ParkingLotOccupancyDto> ParkingLots { get; set; } = [];
}

public class ParkingLotOccupancyDto
{
    public int ParkingLotId { get; set; }

    public string ParkingLotName { get; set; } = string.Empty;

    public int TotalSpaces { get; set; }

    public int AvailableSpaces { get; set; }

    public int OccupiedSpaces { get; set; }

    public int ReservedSpaces { get; set; }

    public int OutOfServiceSpaces { get; set; }

    public decimal OccupancyRate { get; set; }
}
