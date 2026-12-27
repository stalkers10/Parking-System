using Parking.Data.Entities;

namespace Parking.Services.Models;

public sealed record EntryItem(string Code, string Plate, string ParkingLot, string Level, string SpaceNumber,
    DateTime EntryAtUtc, DateTime EndUtc);

// The vehicle may leave only when Completed is true. Payment is null until the fee is requested from the driver.
public sealed record ExitItem(string Code, string Plate, string ParkingLot, string SpaceNumber, DateTime EndUtc,
    DateTime ExitAtUtc, int FeeXaf, PaymentStatus? Payment, bool Completed);

// EntryAtUtc is null for a vehicle that has not arrived yet.
public sealed record AccessItem(string Code, string Plate, string ParkingLot, string SpaceNumber,
    DateTime StartUtc, DateTime EndUtc, DateTime? EntryAtUtc);
