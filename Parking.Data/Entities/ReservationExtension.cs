namespace Parking.Data.Entities;

// Pending: the added time is kept while the driver pays, or its payment is still being checked.
// Refused: paid, but the added time could no longer be given, so the payment is refunded.
public enum ExtensionStatus { Pending, Applied, Refused, Expired }

/// <summary>A longer stay that the driver asked for (BR-10). The reservation changes only once it is paid.</summary>
public class ReservationExtension
{
    public int Id { get; set; }
    public int ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;

    // The reference of its payment, for example QV9RM6TZ-E1. Each payment needs its own reference.
    public string Code { get; set; } = string.Empty;
    public DateTime OldEndUtc { get; set; }
    public DateTime NewEndUtc { get; set; }
    public int PriceXaf { get; set; }
    public ExtensionStatus Status { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime HoldUntilUtc { get; set; }

    // Set just before the payment provider is asked for money. From then on the extension cannot be replaced
    // by another one, unless that payment failed, so that the driver never pays for two.
    public DateTime? PaymentStartedAtUtc { get; set; }
}
