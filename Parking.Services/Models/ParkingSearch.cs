using Parking.Data.Entities;

namespace Parking.Services.Models;

public enum ParkingSearchSort { MostFreeSpaces, Name }

public sealed record ParkingSearchRequest(string City, DateTime StartUtc, DateTime EndUtc, VehicleType VehicleType)
{
    // Part of a car park name or address.
    public string? Text { get; init; }
    public bool OnlyWithFreeSpaces { get; init; }
    public ParkingSearchSort Sort { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}

// EstimatedPriceXaf is null when the car park has no price yet; it cannot be booked then.
public sealed record ParkingSearchItem(int Id, string Name, string Address, string City,
    TimeOnly OpeningTime, TimeOnly ClosingTime, bool IsOpen24Hours, int FreeSpaces, long? EstimatedPriceXaf);
