using System.Text;
using Parking.Data.Entities;
using Parking.Services.Implementations;
using Parking.Services.Payments;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

public class PaymentFlowTests
{
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    }

    private sealed class DemoCamPay : ICamPayClient
    {
        private string? externalReference;
        public string Status { get; set; } = "PENDING";

        public Task<string> CollectAsync(int amountXaf, string phone, string reference, CancellationToken cancellationToken)
        {
            externalReference = reference;
            return Task.FromResult("demo-transaction");
        }

        public Task<string> WithdrawAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<CamPayTransaction> GetTransactionAsync(string reference, CancellationToken cancellationToken) =>
            Task.FromResult(new CamPayTransaction(reference, externalReference, Status, 2500, "XAF"));
    }

    [Fact]
    public async Task PaymentFlow_Success_CreatesReceiptNotificationAndRevenue()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        await context.SaveChangesAsync();
        var clock = new FixedClock();
        var client = new DemoCamPay();
        var payments = new PaymentService(factory, client, clock);
        var notifications = new NotificationService(factory, clock);
        var reports = new ReportService(factory);

        var started = await payments.StartAsync("driver", "booking-123", 2500, "237600000000");
        var pending = await payments.RefreshAsync("driver", started.Id);
        Assert.Equal(PaymentStatus.Pending, pending.Status);
        Assert.Null(pending.ReceiptId);
        Assert.Equal(0, await notifications.UnreadCountAsync("driver"));

        client.Status = "SUCCESSFUL";
        var completed = await payments.RefreshAsync("driver", started.Id);
        Assert.Equal(PaymentStatus.Succeeded, completed.Status);
        Assert.NotNull(completed.ReceiptId);
        Assert.Equal(1, await notifications.UnreadCountAsync("driver"));

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var report = await reports.RevenueAsync(today, today, 1, 20);
        Assert.Equal(2500L, report.TotalXaf);
        Assert.Single(report.Page.Items);
        var csv = Encoding.UTF8.GetString(await reports.ExportRevenueCsvAsync(today, today));
        Assert.Contains("booking-123", csv);

        await payments.RefreshAsync("driver", started.Id);
        Assert.Equal(1, await notifications.UnreadCountAsync("driver"));
    }
}
