namespace Parking.Services.Rules;

/// <summary>The "Parking" section of appsettings.json.</summary>
public sealed class ParkingOptions
{
    /// <summary>BR-06: how long a confirmed space waits for the driver after the start.</summary>
    public int ToleranceMinutes { get; set; } = 30;
}
