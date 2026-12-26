
using Parking.Data.Entities;

namespace Parking.Services.DTOs;

public class PricingRuleDto
{
    public int Id { get; set; }

    public int ParkingLotId { get; set; }

    public string ParkingLotName { get; set; } = string.Empty;

    public ParkingSpaceType? SpaceType { get; set; }

    public decimal HourlyRate { get; set; }

    public decimal DailyRate { get; set; }

    public decimal NightRate { get; set; }

    public decimal? MaximumDailyPrice { get; set; }

    public DateTime EffectiveFrom { get; set; }

    public DateTime? EffectiveTo { get; set; }

    public bool IsActive { get; set; }
}
