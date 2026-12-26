using Parking.Data.Entities;

namespace Parking.Services.Models;

// Without a ParkingSpaceId the best free space is assigned automatically.
public sealed record CreateReservationRequest(int VehicleId, int ParkingLotId, DateTime StartUtc, DateTime EndUtc,
    int? ParkingSpaceId = null);

public sealed record ReservationItem(string Code, ReservationStatus Status, string ParkingLot, string Address,
    string Level, string SpaceNumber, string Plate, DateTime StartUtc, DateTime EndUtc, int PriceXaf,
    DateTime? HoldUntilUtc, PaymentStatus? PaymentStatus);
