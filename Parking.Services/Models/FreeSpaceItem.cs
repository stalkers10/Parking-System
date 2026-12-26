using Parking.Data.Entities;

namespace Parking.Services.Models;

public sealed record FreeSpaceItem(int Id, int LevelNumber, string LevelName, string SpaceNumber, ParkingSpaceType Type);
