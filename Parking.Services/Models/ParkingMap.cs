using Parking.Data.Entities;

namespace Parking.Services.Models;

public enum MapSpaceState { Free, Taken, NotCompatible }

public sealed record MapSpace(int Id, int LevelNumber, string LevelName, string SpaceNumber, ParkingSpaceType Type,
    MapSpaceState State, long? PriceXaf);

// EstimatedPriceXaf is the price of the space that automatic assignment would choose.
// A price is null when the manager has not set one; such a space cannot be booked.
public sealed record ParkingMap(string Name, string Address, string City, long? EstimatedPriceXaf,
    IReadOnlyList<MapSpace> Spaces);
