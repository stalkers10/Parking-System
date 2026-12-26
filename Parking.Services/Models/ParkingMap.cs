using Parking.Data.Entities;

namespace Parking.Services.Models;

public enum MapSpaceState { Free, Taken, NotCompatible }

public sealed record MapSpace(int Id, int LevelNumber, string LevelName, string SpaceNumber, ParkingSpaceType Type,
    MapSpaceState State);

public sealed record ParkingMap(string Name, string Address, string City, long EstimatedPriceXaf,
    IReadOnlyList<MapSpace> Spaces);
