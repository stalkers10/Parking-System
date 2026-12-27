using Parking.Data.Entities;

namespace Parking.Services.Models;

// Without a ParkingSpaceId the best free space is assigned automatically.
public sealed record CreateReservationRequest(int VehicleId, int ParkingLotId, DateTime StartUtc, DateTime EndUtc,
    int? ParkingSpaceId = null);

public sealed record ReservationItem(string Code, ReservationStatus Status, string ParkingLot, string Address,
    string Level, string SpaceNumber, string Plate, DateTime StartUtc, DateTime EndUtc, int PriceXaf,
    DateTime? HoldUntilUtc, PaymentStatus? PaymentStatus, ExtensionItem? Extension);

// The unpaid extension of a reservation. HoldUntilUtc can be over while the payment is still being checked.
public sealed record ExtensionItem(string Code, DateTime NewEndUtc, int PriceXaf, DateTime HoldUntilUtc, PaymentStatus? PaymentStatus);

public enum ReservationSort { LatestArrival, EarliestArrival, HighestPrice }

public sealed record ReservationListRequest
{
    // Part of a reservation code, car park name or licence plate.
    public string? Text { get; init; }
    public ReservationStatus? Status { get; init; }
    public ReservationSort Sort { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 10;
}
