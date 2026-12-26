using System.ComponentModel.DataAnnotations;

namespace Parking.Data.Entities;

public class PricingRule
{
    public int Id { get; set; }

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

    public bool IsActive { get; set; } = true;

    public ParkingLot ParkingLot { get; set; } = null!;
}