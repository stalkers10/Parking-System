
using System.ComponentModel.DataAnnotations;
using Parking.Data.Entities;

namespace Parking.Services.DTOs;

public class CreatePricingRuleRequest
{
    [Required]
    public int ParkingLotId { get; set; }

    public ParkingSpaceType? SpaceType { get; set; }

    [Range(0, 1000000)]
    public decimal HourlyRate { get; set; }

    [Range(0, 1000000)]
    public decimal DailyRate { get; set; }

    [Range(0, 1000000)]
    public decimal NightRate { get; set; }

    [Range(0, 10000000)]
    public decimal? MaximumDailyPrice { get; set; }

    public DateTime EffectiveFrom { get; set; } = DateTime.UtcNow;

    public DateTime? EffectiveTo { get; set; }
}
