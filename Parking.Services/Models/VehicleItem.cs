using Parking.Data.Entities;

namespace Parking.Services.Models;

public sealed record VehicleItem(int Id, string Plate, VehicleType Type);
