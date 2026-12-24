using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Extensions;
using Parking.Services.Interfaces;
using Parking.Services.Models;

namespace Parking.Services.Implementations;

public sealed class ReportService(IDbContextFactory<ApplicationDbContext> factory) : IReportService
{
    private static IQueryable<Payment> RevenueQuery(ApplicationDbContext context, DateOnly from, DateOnly through)
    {
        if (through < from || through == DateOnly.MaxValue)
            throw new ArgumentException("Choose a valid date range.");
        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = through.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        return context.Payments.AsNoTracking()
            .Where(x => x.Status == PaymentStatus.Succeeded && x.CompletedAtUtc >= start && x.CompletedAtUtc < end)
            .OrderByDescending(x => x.CompletedAtUtc).ThenByDescending(x => x.Id);
    }

    // A refund counts against the payment it belongs to, so rows and totals always agree.
    private static IQueryable<RevenueRow> Rows(ApplicationDbContext context, IQueryable<Payment> payments) =>
        payments.Select(x => new RevenueRow(x.Id, x.ReservationReference, x.CompletedAtUtc!.Value, x.AmountXaf,
            context.Refunds.Where(r => r.PaymentId == x.Id && r.Status == RefundStatus.Paid).Sum(r => r.AmountXaf)));

    public async Task<RevenueReport> RevenueAsync(DateOnly from, DateOnly through, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var query = RevenueQuery(context, from, through);
        var paid = await query.SumAsync(x => (long)x.AmountXaf, cancellationToken);
        var refunded = await context.Refunds
            .Where(r => r.Status == RefundStatus.Paid && query.Any(x => x.Id == r.PaymentId))
            .SumAsync(r => (long)r.AmountXaf, cancellationToken);
        var page = await Rows(context, query).ToPagedResultAsync(pageNumber, pageSize, cancellationToken);
        return new RevenueReport(page.TotalCount, paid, refunded, page);
    }

    public async Task<byte[]> ExportRevenueCsvAsync(DateOnly from, DateOnly through, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var rows = await Rows(context, RevenueQuery(context, from, through)).ToListAsync(cancellationToken);
        var csv = new StringBuilder("Payment ID,Reservation,Paid at UTC,Amount XAF,Refunded XAF\r\n");
        foreach (var row in rows)
        {
            csv.Append(row.PaymentId).Append(',')
                .Append('"').Append(row.ReservationReference.Replace("\"", "\"\"")).Append('"').Append(',')
                .Append(row.PaidAtUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(',')
                .Append(row.AmountXaf.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(row.RefundedXaf.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        }
        return Encoding.UTF8.GetBytes(csv.ToString());
    }
}
