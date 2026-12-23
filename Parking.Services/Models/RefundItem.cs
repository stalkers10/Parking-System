using Parking.Data.Entities;

namespace Parking.Services.Models;

public sealed record RefundItem(Guid Id, string ReservationReference, string UserId, int OriginalAmountXaf,
    int AmountXaf, RefundStatus Status, DateTime RequestedAtUtc, string? ReviewedByUserId);
