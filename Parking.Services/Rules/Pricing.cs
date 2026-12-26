using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Extensions;

namespace Parking.Services.Rules;

/// <summary>BR-07: the price of a stay. Search and booking both use it, so the estimate and the charge always agree.</summary>
public static class Pricing
{
    private const int NightStartsAt = 22;
    private const int NightEndsAt = 6;

    /// <summary>
    /// Each started hour costs the night rate when it starts between 22:00 and 06:00 in Cameroon, else the hourly rate.
    /// Every 24 hours from the arrival cost at most the daily rate and the maximum daily price.
    /// A night or daily rate of 0 means that the manager did not set one.
    /// </summary>
    public static long Calculate(PricingRule rule, DateTime startUtc, DateTime endUtc)
    {
        var hours = (long)Math.Ceiling((endUtc - startUtc).TotalHours);
        var firstHour = startUtc.ToCameroonDateTime().Hour;
        // Every full day starts at the same time of day, so they all cost the same.
        var total = hours / 24 * PriceWithinOneDay(24) + PriceWithinOneDay((int)(hours % 24));
        return (long)Math.Round(total, MidpointRounding.AwayFromZero);

        decimal PriceWithinOneDay(int count)
        {
            var sum = Enumerable.Range(firstHour, count).Sum(hour => IsNight(hour % 24) && rule.NightRate > 0
                ? rule.NightRate : rule.HourlyRate);
            if (rule.DailyRate > 0) sum = Math.Min(sum, rule.DailyRate);
            return rule.MaximumDailyPrice > 0 ? Math.Min(sum, rule.MaximumDailyPrice.Value) : sum;
        }
    }

    /// <summary>BR-08: every started hour after the reserved end costs the hourly rate.</summary>
    public static long CalculateOverstayFee(PricingRule rule, DateTime endUtc, DateTime exitUtc) => exitUtc <= endUtc ? 0
        : (long)Math.Round((long)Math.Ceiling((exitUtc - endUtc).TotalHours) * rule.HourlyRate, MidpointRounding.AwayFromZero);

    /// <summary>The rules in force at the given time, for the given car parks.</summary>
    internal static async Task<IReadOnlyList<PricingRule>> PricingRulesAsync(this ApplicationDbContext context,
        IReadOnlyCollection<int> parkingLotIds, DateTime atUtc, CancellationToken cancellationToken) =>
        await context.PricingRules.AsNoTracking()
            .Where(x => parkingLotIds.Contains(x.ParkingLotId) && x.IsActive
                && x.EffectiveFrom <= atUtc && (x.EffectiveTo == null || x.EffectiveTo >= atUtc))
            .ToListAsync(cancellationToken);

    /// <summary>A rule for the space type wins over the general rule of the car park.</summary>
    internal static PricingRule? RuleFor(this IEnumerable<PricingRule> rules, int parkingLotId, ParkingSpaceType spaceType) =>
        rules.Where(x => x.ParkingLotId == parkingLotId && (x.SpaceType is null || x.SpaceType == spaceType))
            .OrderBy(x => x.SpaceType is null).ThenByDescending(x => x.EffectiveFrom).FirstOrDefault();

    /// <summary>Null when there is no price: such a space must not be booked.</summary>
    internal static long? PriceFor(this IEnumerable<PricingRule> rules, int parkingLotId, ParkingSpaceType spaceType,
        DateTime startUtc, DateTime endUtc)
    {
        var rule = rules.RuleFor(parkingLotId, spaceType);
        return rule is not null && Calculate(rule, startUtc, endUtc) is > 0 and var price ? price : null;
    }

    private static bool IsNight(int hour) => hour is >= NightStartsAt or < NightEndsAt;
}
