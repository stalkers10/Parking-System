
using System.ComponentModel.DataAnnotations;

namespace Parking.Data.Entities;

public class ParkingLevel
{
    public int Id { get; set; }

    [Required]
    public int ParkingLotId { get; set; }

    [Required]
    [MaxLength(50)]
    public string Name { get; set; } = string.Empty;

    [Required]
    public int LevelNumber { get; set; }

    public bool IsActive { get; set; } = true;

    // Navigation property
    public ParkingLot ParkingLot { get; set; } = null!;
}
