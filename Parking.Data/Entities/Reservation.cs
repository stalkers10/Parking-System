namespace Parking.Data.Entities;

public enum ReservationStatus { Confirmed, InProgress, Completed, Cancelled, Expired }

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
}
