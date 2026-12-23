using Microsoft.EntityFrameworkCore;
using Parking.Data.Entities;
using Parking.Services.Implementations;
using Parking.Services.Payments;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

public class PaymentTests
{
    private sealed class FakeCamPay : ICamPayClient
    {
        public int Collections { get; private set; }
        public CamPayTransaction? Transaction { get; set; }
        public string? ExternalReference { get; private set; }

        public Task<string> CollectAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken)
        {
            Collections++;
            ExternalReference = externalReference;
            return Task.FromResult("provider-reference");
        }

        public Task<string> WithdrawAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<CamPayTransaction> GetTransactionAsync(string reference, CancellationToken cancellationToken) =>
            Task.FromResult(Transaction ?? throw new InvalidOperationException());
    }

    [Fact]
    public async Task RefreshAsync_SuccessfulPayment_IssuesOneReceipt()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        await context.SaveChangesAsync();
        var client = new FakeCamPay();
        var service = new PaymentService(factory, client, TimeProvider.System);
        var payment = await service.StartAsync("driver", "reservation-1", 1500, "237600000000");
        client.Transaction = new CamPayTransaction("provider-reference", client.ExternalReference, "SUCCESSFUL", 1500, "XAF");

        var completed = await service.RefreshAsync("driver", payment.Id);
        var repeated = await service.RefreshAsync("driver", payment.Id);

        Assert.Equal(PaymentStatus.Succeeded, completed.Status);
        Assert.NotNull(completed.ReceiptId);
        Assert.Equal(completed.ReceiptId, repeated.ReceiptId);
        Assert.Equal(1, client.Collections);
        Assert.Equal(1, await context.Notifications.CountAsync(x => x.UserId == "driver"));
    }

    [Fact]
    public async Task StartAsync_ExistingReservation_DoesNotCollectTwice()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        await context.SaveChangesAsync();
        var client = new FakeCamPay();
        var service = new PaymentService(factory, client, TimeProvider.System);

        var first = await service.StartAsync("driver", "reservation-1", 1500, "237600000000");
        var second = await service.StartAsync("driver", "reservation-1", 1500, "237600000000");

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, client.Collections);
    }

    [Fact]
    public async Task RefreshAsync_MismatchedAmount_DoesNotIssueReceipt()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        await context.SaveChangesAsync();
        var client = new FakeCamPay();
        var service = new PaymentService(factory, client, TimeProvider.System);
        var payment = await service.StartAsync("driver", "reservation-1", 1500, "237600000000");
        client.Transaction = new CamPayTransaction("provider-reference", client.ExternalReference, "SUCCESSFUL", 100, "XAF");

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RefreshAsync("driver", payment.Id));
        Assert.Null((await service.GetAsync("driver", payment.Id))!.ReceiptId);
    }
}
