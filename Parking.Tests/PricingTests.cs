using Parking.Data.Entities;
using Parking.Services.Rules;

namespace Parking.Tests;

// BR-07, BR-08. Times are in Cameroon (UTC+1). Day 500 per hour, night (22:00 to 06:00) 200 per hour.
public sealed class PricingTests
{
    [Theory]
    [InlineData(10, 60, 0, 0, 500)]
    [InlineData(10, 61, 0, 0, 1000)]              // each started hour counts
    [InlineData(20, 4 * 60, 0, 0, 1400)]          // 2 day hours and 2 night hours
    [InlineData(5, 2 * 60, 0, 0, 700)]            // the night ends at 06:00
    [InlineData(8, 10 * 60, 0, 3000, 3000)]       // maximum daily price
    [InlineData(8, 10 * 60, 2500, 3000, 2500)]    // the daily rate is lower
    [InlineData(8, 24 * 60, 0, 0, 9600)]          // 16 day hours and 8 night hours
    [InlineData(8, 49 * 60, 0, 3000, 6500)]       // two capped days and one hour
    public void Calculate_Stay_FollowsTheRule(int localHour, int minutes, int daily, int maximum, long expected)
    {
        var rule = new PricingRule
        {
            HourlyRate = 500, NightRate = 200, DailyRate = daily, MaximumDailyPrice = maximum == 0 ? null : maximum
        };
        var start = new DateTime(2027, 1, 4, 0, 0, 0, DateTimeKind.Utc).AddHours(localHour - 1);
        Assert.Equal(expected, Pricing.Calculate(rule, start, start.AddMinutes(minutes)));
    }

    // BR-08
    [Theory]
    [InlineData(-30, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 500)]
    [InlineData(60, 500)]
    [InlineData(61, 1000)]
    public void CalculateOverstayFee_EachStartedHour_CostsTheHourlyRate(int minutesLate, long expected)
    {
        var end = new DateTime(2027, 1, 4, 23, 0, 0, DateTimeKind.Utc);
        var rule = new PricingRule { HourlyRate = 500, NightRate = 200, MaximumDailyPrice = 600 };
        Assert.Equal(expected, Pricing.CalculateOverstayFee(rule, end, end.AddMinutes(minutesLate)));
    }

    [Fact]
    public void Calculate_NoNightRate_UsesTheHourlyRate()
    {
        var start = new DateTime(2027, 1, 4, 22, 0, 0, DateTimeKind.Utc);
        Assert.Equal(1000, Pricing.Calculate(new PricingRule { HourlyRate = 500 }, start, start.AddHours(2)));
    }
}
