namespace Parking.Services.Rules;

/// <summary>
/// Stand-in until IPricingService.CalculatePrice (Member 2, BR-07) exists: one fixed rate per started hour.
/// Replace the call in AvailabilityService, then delete this class. Never charge a driver with it.
/// </summary>
public static class TemporaryPrice
{
    public const int HourlyRateXaf = 500;

    public static long Estimate(DateTime startUtc, DateTime endUtc) =>
        (long)Math.Ceiling((endUtc - startUtc).TotalHours) * HourlyRateXaf;
}
