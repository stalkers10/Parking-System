namespace Parking.Data.Entities;

public enum PaymentStatus { Pending, Succeeded, Failed, ReviewRequired }

public class Payment
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string ReservationReference { get; set; } = string.Empty;
    public int AmountXaf { get; set; }
    public PaymentStatus Status { get; set; }
    public string? CamPayReference { get; set; }
    public string? PayerPhone { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public Receipt? Receipt { get; set; }
}

public class Receipt
{
    public Guid Id { get; set; }
    public Guid PaymentId { get; set; }
    public Payment Payment { get; set; } = default!;
    public DateTime IssuedAtUtc { get; set; }
}
