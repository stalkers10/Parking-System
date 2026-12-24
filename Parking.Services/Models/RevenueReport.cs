namespace Parking.Services.Models;

public sealed record RevenueRow(Guid PaymentId, string ReservationReference, DateTime PaidAtUtc, int AmountXaf, int RefundedXaf);
public sealed record RevenueReport(int PaymentCount, long PaidXaf, long RefundedXaf, PagedResult<RevenueRow> Page)
{
    public long TotalXaf => PaidXaf - RefundedXaf;
}
