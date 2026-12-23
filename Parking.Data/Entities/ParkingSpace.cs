using System.ComponentModel.DataAnnotations;

namespace Parking.Data.Entities;

public class ParkingSpace
{
    public int Id { get; set; }

    [Required]
    public int ParkingLevelId { get; set; }

    [Required]
    [MaxLength(30)]
    public string SpaceNumber { get; set; } = string.Empty;

    public ParkingSpaceType Type { get; set; }

    public ParkingSpaceStatus Status { get; set; }
        = ParkingSpaceStatus.Available;

    public bool IsActive { get; set; } = true;

    public ParkingLevel ParkingLevel { get; set; } = null!;
}

public enum ParkingSpaceType
{
    Standard,
    Accessible,
    ElectricVehicle,
    Motorcycle
}

public enum ParkingSpaceStatus
{
    Available,
    Occupied,
    Reserved,
    OutOfService
}