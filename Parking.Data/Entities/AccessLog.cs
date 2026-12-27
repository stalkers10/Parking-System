namespace Parking.Data.Entities;

// One row per reservation, created when an agent accepts the entry.
public class AccessLog
{
    public int Id { get; set; }
    public int ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;
    public DateTime EntryAtUtc { get; set; }
    // Set with the fee when the agent first checks the exit. The vehicle leaves once the fee is paid.
    public DateTime? ExitAtUtc { get; set; }
    public int ExtraFeeXaf { get; set; }
}
