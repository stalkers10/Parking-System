using Microsoft.AspNetCore.Identity;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Implementations;
using Parking.Services.Payments;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

public class RefundTests
{
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    }

    private sealed class FakePayout : ICamPayClient
    {
        public int Withdrawals { get; private set; }
        public string? ExternalReference { get; private set; }
        public string? Phone { get; private set; }
        public int Amount { get; private set; }

        public Task<string> WithdrawAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken)
        {
            Withdrawals++;
            Amount = amountXaf;
            Phone = phone;
            ExternalReference = externalReference;
            return Task.FromResult("withdrawal-1");
        }

        public Task<CamPayTransaction> GetTransactionAsync(string reference, CancellationToken cancellationToken) =>
            Task.FromResult(new CamPayTransaction(reference, ExternalReference, "SUCCESSFUL", Amount, "XAF"));

        public Task<string> CollectAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    [Theory]
    [InlineData(120, 5000)]
    [InlineData(119, 2500)]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    public void Calculate_CancellationTime_ReturnsExpectedAmount(int minutesBeforeStart, int expected)
    {
        var now = new FixedClock().GetUtcNow().UtcDateTime;
        Assert.Equal(expected, new RefundPolicy().Calculate(5000, now.AddMinutes(minutesBeforeStart), now));
    }

    [Fact]
    public async Task ApproveAsync_Admin_SendsOnceAndConfirmsRefund()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.AddRange(new ApplicationUser { Id = "driver", UserName = "driver", FullName = "Awa Ngo", Email = "awa@example.test" },
            new ApplicationUser { Id = "admin", UserName = "admin" });
        context.Roles.Add(new IdentityRole { Id = "admin-role", Name = AppRoles.Administrator, NormalizedName = "ADMINISTRATOR" });
        context.UserRoles.Add(new IdentityUserRole<string> { UserId = "admin", RoleId = "admin-role" });
        var paymentId = Guid.NewGuid();
        context.Payments.Add(new Payment
        {
            Id = paymentId, UserId = "driver", ReservationReference = "booking-1",
            AmountXaf = 5000, Status = PaymentStatus.Succeeded, PayerPhone = "237600000000"
        });
        await context.SaveChangesAsync();
        var client = new FakePayout();
        var clock = new FixedClock();
        var service = new RefundService(factory, client, clock, new RefundPolicy());
        var request = await service.RequestAsync("driver", paymentId, clock.GetUtcNow().UtcDateTime.AddHours(1));

        Assert.Equal(RefundStatus.AwaitingApproval, request.Status);
        Assert.Equal(0, client.Withdrawals);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ApproveAsync("driver", request.Id));
        await service.ApproveAsync("admin", request.Id);
        Assert.Equal(1, client.Withdrawals);
        Assert.Equal(2500, client.Amount);
        Assert.Equal("237600000000", client.Phone);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAsync("admin", request.Id));
        await service.RefreshAsync(request.Id);
        await service.RefreshAsync(request.Id);
        var result = Assert.Single((await service.ListForAdminAsync("admin", 1, 20)).Items);
        Assert.Equal(RefundStatus.Paid, result.Status);
        Assert.Equal("Awa Ngo (awa@example.test)", result.Driver);
        Assert.Equal(1, await new NotificationService(factory, clock).UnreadCountAsync("driver"));
    }
    [Fact]
    public async Task RejectAsync_Admin_TellsDriverAndLeavesQueue()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.AddRange(new ApplicationUser { Id = "driver", UserName = "driver" }, new ApplicationUser { Id = "admin", UserName = "admin" });
        context.Roles.Add(new IdentityRole { Id = "admin-role", Name = AppRoles.Administrator, NormalizedName = "ADMINISTRATOR" });
        context.UserRoles.Add(new IdentityUserRole<string> { UserId = "admin", RoleId = "admin-role" });
        var paymentId = Guid.NewGuid();
        context.Payments.Add(new Payment
        {
            Id = paymentId, UserId = "driver", ReservationReference = "booking-1",
            AmountXaf = 5000, Status = PaymentStatus.Succeeded, PayerPhone = "237600000000"
        });
        await context.SaveChangesAsync();
        var client = new FakePayout();
        var clock = new FixedClock();
        var service = new RefundService(factory, client, clock, new RefundPolicy());
        var request = await service.RequestAsync("driver", paymentId, clock.GetUtcNow().UtcDateTime.AddHours(1));

        Assert.Equal("237600000000", Assert.Single((await service.ListForAdminAsync("admin", 1, 20, needsActionOnly: true)).Items).PayerPhone);
        await service.RejectAsync("admin", request.Id);

        Assert.Equal(0, client.Withdrawals);
        Assert.Empty((await service.ListForAdminAsync("admin", 1, 20, needsActionOnly: true)).Items);
        Assert.Single((await service.ListForAdminAsync("admin", 1, 20)).Items);
        var notifications = new NotificationService(factory, clock);
        Assert.Equal("Your refund of 2500 XAF for reservation booking-1 was not approved.",
            Assert.Single((await notifications.ListAsync("driver", 1, 20)).Items).Message);
        var payment = Assert.Single((await new PaymentService(factory, client, clock).ListAsync("driver", 1, 20)).Items);
        Assert.Equal(RefundStatus.Rejected, payment.RefundStatus);
        Assert.Equal(2500, payment.RefundXaf);
    }
}
