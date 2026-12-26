
using System.ComponentModel.DataAnnotations;
using Parking.Data.Entities;

namespace Parking.Services.DTOs;

public class CreateParkingSpaceRequest
{
    [Required]
    public int ParkingLevelId { get; set; }

    [Required]
    [MaxLength(30)]
    public string SpaceNumber { get; set; } = string.Empty;

    public ParkingSpaceType Type { get; set; }
}
