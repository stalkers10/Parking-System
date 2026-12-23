namespace Parking.Data.Entities;

public enum RefundStatus { AwaitingApproval, Processing, Paid, Rejected, ReviewRequired, NoRefund }

public class Refund
{
    public Guid Id { get; set; }
    public Guid PaymentId { get; set; }
    public Payment Payment { get; set; } = default!;
    public int AmountXaf { get; set; }
    public RefundStatus Status { get; set; }
    public DateTime RequestedAtUtc { get; set; }
    public string? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public string? CamPayReference { get; set; }
}
