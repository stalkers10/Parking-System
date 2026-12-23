using System.Text;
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
        var service = new ReportService(factory);
        var date = new DateOnly(2026, 12, 23);

        var report = await service.RevenueAsync(date, date, 1, 1);

        Assert.Equal(2, report.PaymentCount);
        Assert.Equal(1500L, report.TotalXaf);
        Assert.Single(report.Page.Items);
        Assert.True(report.Page.HasNextPage);
        var csv = Encoding.UTF8.GetString(await service.ExportRevenueCsvAsync(date, date));
        Assert.Contains("\"a\"", csv);
        Assert.Contains("\"b\"", csv);
        Assert.DoesNotContain("\"c\"", csv);
        Assert.DoesNotContain("\"d\"", csv);
    }

    private static Payment NewPayment(string reference, int amount, PaymentStatus status, DateTime date) => new()
    {
        Id = Guid.NewGuid(), UserId = "driver", ReservationReference = reference,
        AmountXaf = amount, Status = status, CreatedAtUtc = date, CompletedAtUtc = date
    };
}
