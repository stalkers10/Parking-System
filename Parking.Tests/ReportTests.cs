using System.Text;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Implementations;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

public class ReportTests
{
    [Fact]
    public async Task RevenueAsync_SelectedDates_CountsOnlySuccessfulPayments()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        await context.SaveChangesAsync();
        var day = new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc);
        context.Payments.AddRange(
            NewPayment("a", 1000, PaymentStatus.Succeeded, day),
            NewPayment("b", 500, PaymentStatus.Succeeded, day.AddHours(23)),
            NewPayment("c", 700, PaymentStatus.Failed, day),
            NewPayment("d", 900, PaymentStatus.Succeeded, day.AddDays(1)));
        await context.SaveChangesAsync();
        context.Refunds.AddRange(
            NewRefund(context, "a", 400, RefundStatus.Paid),
            NewRefund(context, "b", 300, RefundStatus.AwaitingApproval),
            NewRefund(context, "d", 900, RefundStatus.Paid));
        await context.SaveChangesAsync();
        var service = new ReportService(factory);
        var date = new DateOnly(2026, 12, 23);

        var report = await service.RevenueAsync(date, date, 1, 1);

        Assert.Equal(2, report.PaymentCount);
        Assert.Equal(1500L, report.PaidXaf);
        Assert.Equal(400L, report.RefundedXaf);
        Assert.Equal(1100L, report.TotalXaf);
        Assert.Single(report.Page.Items);
        Assert.True(report.Page.HasNextPage);
        var csv = Encoding.UTF8.GetString(await service.ExportRevenueCsvAsync(date, date));
        Assert.Contains("\"a\",2026-12-23 00:00:00,1000,400", csv);
        Assert.Contains("\"b\",2026-12-23 23:00:00,500,0", csv);
        Assert.DoesNotContain("\"c\"", csv);
        Assert.DoesNotContain("\"d\"", csv);
    }

    private static Refund NewRefund(ApplicationDbContext context, string reference, int amount, RefundStatus status) => new()
    {
        Id = Guid.NewGuid(), PaymentId = context.Payments.Single(x => x.ReservationReference == reference).Id,
        AmountXaf = amount, Status = status
    };

    private static Payment NewPayment(string reference, int amount, PaymentStatus status, DateTime date) => new()
    {
        Id = Guid.NewGuid(), UserId = "driver", ReservationReference = reference,
        AmountXaf = amount, Status = status, CreatedAtUtc = date, CompletedAtUtc = date
    };
}
