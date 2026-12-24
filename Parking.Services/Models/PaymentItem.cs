using Parking.Data.Entities;

namespace Parking.Services.Models;

public sealed record PaymentItem(Guid Id, string ReservationReference, int AmountXaf,
    PaymentStatus Status, DateTime CreatedAtUtc, Guid? ReceiptId, DateTime? IssuedAtUtc,
    RefundStatus? RefundStatus = null, int? RefundXaf = null)
{
    // Short enough to read aloud. The full ID stays the database key.
    public string? ReceiptNumber => ReceiptId?.ToString("N")[..8].ToUpperInvariant();
}

public sealed record PaymentReviewItem(Guid Id, string ReservationReference, string? Driver, int AmountXaf,
    string? PayerPhone, DateTime CreatedAtUtc);
