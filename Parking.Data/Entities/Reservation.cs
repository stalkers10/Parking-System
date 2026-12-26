namespace Parking.Data.Entities;

public enum ReservationStatus { Confirmed, InProgress, Completed, Cancelled, Expired, PendingPayment }

public class Reservation
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public int VehicleId { get; set; }
    public Vehicle Vehicle { get; set; } = null!;
    public int ParkingSpaceId { get; set; }
    public ParkingSpace ParkingSpace { get; set; } = null!;
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public ReservationStatus Status { get; set; }
    public int PriceXaf { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    // Until when the space is kept while the driver pays. Cleared once a successful payment has been handled,
    // so a value on an Expired reservation means it was never paid, not that the driver did not come.
    public DateTime? HoldUntilUtc { get; set; }

    // Set only when the driver cancels. The refund depends on this moment (BR-09).
    public DateTime? CancelledAtUtc { get; set; }
}
