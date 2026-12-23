using Parking.Data.Entities;

namespace Parking.Services.Models;

public sealed record PaymentItem(Guid Id, string ReservationReference, int AmountXaf,
    PaymentStatus Status, DateTime CreatedAtUtc, Guid? ReceiptId, DateTime? IssuedAtUtc);
