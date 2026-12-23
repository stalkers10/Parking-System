
using System.ComponentModel.DataAnnotations;

namespace Parking.Services.DTOs;

public class CreateParkingLevelRequest
{
    [Required]
    public int ParkingLotId { get; set; }

    [Required]
    [MaxLength(50)]
    public string Name { get; set; } = string.Empty;

    [Range(0, 100)]
    public int LevelNumber { get; set; }
}
