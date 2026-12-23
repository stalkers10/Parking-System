namespace Parking.Services.Models;

public sealed record RevenueRow(Guid PaymentId, string ReservationReference, DateTime PaidAtUtc, int AmountXaf);
public sealed record RevenueReport(int PaymentCount, long TotalXaf, PagedResult<RevenueRow> Page);
