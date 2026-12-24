using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Implementations;
using Parking.Services.Payments;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

// What happens when CamPay refuses, fails or never answers. These rules stop money from being sent twice.
public class PaymentRecoveryTests
{
    private const string Phone = "237600000000";

    private sealed class MutableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class BrokenCamPay : ICamPayClient
    {
        public int Calls { get; private set; }
        public Task<string> CollectAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken) => Fail();
        public Task<string> WithdrawAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken) => Fail();
        public Task<CamPayTransaction> GetTransactionAsync(string reference, CancellationToken cancellationToken) => throw new NotSupportedException();
        private Task<string> Fail()
        {
            Calls++;
            throw new HttpRequestException("The answer was lost.");
        }
    }

    // Runs an action just before the first save, like a second request that wins the race.
    private sealed class RacingFactory(TestDbContextFactory inner, Action<ApplicationDbContext> winner) : IDbContextFactory<ApplicationDbContext>
    {
        private bool raced;
        public ApplicationDbContext CreateDbContext()
        {
            var context = inner.CreateContext();
            context.SavingChanges += (_, _) =>
            {
                if (raced) return;
                raced = true;
                using var other = inner.CreateContext();
                winner(other);
                other.SaveChanges();
            };
            return context;
        }
    }

    [Fact]
    public async Task StartAsync_AfterRefusedPayment_CollectsAgain()
    {
        await using var factory = await SeedAsync();
        var service = new PaymentService(factory, new SimulatedCamPayClient(), new MutableClock());
        var first = await service.StartAsync("driver", "booking-1", 1500, SimulatedCamPayClient.RefusedPhone);
        Assert.Equal(PaymentStatus.Failed, (await service.RefreshAsync("driver", first.Id)).Status);

        var second = await service.StartAsync("driver", "booking-1", 1500, Phone);
        var paid = await service.RefreshAsync("driver", second.Id);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(PaymentStatus.Succeeded, paid.Status);
        Assert.NotNull(paid.ReceiptId);
        Assert.Single((await service.ListAsync("driver", 1, 20)).Items);
    }

    [Fact]
    public async Task StartAsync_LostAnswer_WaitsForReviewAndNeverCollectsAgain()
    {
        await using var factory = await SeedAsync();
        var client = new BrokenCamPay();
        var service = new PaymentService(factory, client, new MutableClock());

        await Assert.ThrowsAsync<HttpRequestException>(() => service.StartAsync("driver", "booking-1", 1500, Phone));
        var repeated = await service.StartAsync("driver", "booking-1", 1500, Phone);

        Assert.Equal(PaymentStatus.ReviewRequired, repeated.Status);
        Assert.Equal(1, client.Calls);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ListForReviewAsync("driver", 1, 20));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ResolveAsync("driver", repeated.Id, paid: true));
        Assert.Equal(repeated.Id, Assert.Single((await service.ListForReviewAsync("admin", 1, 20)).Items).Id);

        await service.ResolveAsync("admin", repeated.Id, paid: true);

        var resolved = await service.GetAsync("driver", repeated.Id);
        Assert.Equal(PaymentStatus.Succeeded, resolved!.Status);
        Assert.NotNull(resolved.ReceiptId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResolveAsync("admin", repeated.Id, paid: false));
    }

    [Fact]
    public async Task StartAsync_TwoClicksAtOnce_ReturnsTheFirstAttemptWithoutCollecting()
    {
        await using var factory = await SeedAsync();
        var winnerId = Guid.NewGuid();
        var racing = new RacingFactory(factory, context => context.Payments.Add(new Payment
        {
            Id = winnerId, UserId = "driver", ReservationReference = "booking-1", AmountXaf = 1500
        }));
        var client = new BrokenCamPay();

        var result = await new PaymentService(racing, client, new MutableClock()).StartAsync("driver", "booking-1", 1500, Phone);

        Assert.Equal(winnerId, result.Id);
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task FlagInterruptedAsync_OldRowsWithoutReference_NeedReview()
    {
        await using var factory = await SeedAsync();
        var clock = new MutableClock();
        var now = clock.Now.UtcDateTime;
        var paid = NewPayment("paid", PaymentStatus.Succeeded, now);
        await using (var context = factory.CreateContext())
        {
            context.Payments.AddRange(paid, NewPayment("old", PaymentStatus.Pending, now.AddMinutes(-6)),
                NewPayment("new", PaymentStatus.Pending, now.AddMinutes(-1)));
            context.Refunds.Add(new Refund { Id = Guid.NewGuid(), Payment = paid, AmountXaf = 100, Status = RefundStatus.Processing, ReviewedAtUtc = now.AddMinutes(-6) });
            await context.SaveChangesAsync();
        }

        await new PaymentService(factory, new BrokenCamPay(), clock).FlagInterruptedAsync();
        await new RefundService(factory, new BrokenCamPay(), clock, new RefundPolicy()).FlagInterruptedAsync();

        await using var check = factory.CreateContext();
        Assert.Equal(PaymentStatus.ReviewRequired, check.Payments.Single(x => x.ReservationReference == "old").Status);
        Assert.Equal(PaymentStatus.Pending, check.Payments.Single(x => x.ReservationReference == "new").Status);
        Assert.Equal(RefundStatus.ReviewRequired, check.Refunds.Single().Status);
    }

    [Fact]
    public async Task ApproveAsync_LostAnswer_NeedsReviewBeforeMoneyCanBeSentAgain()
    {
        await using var factory = await SeedAsync();
        var clock = new MutableClock();
        var payment = NewPayment("paid", PaymentStatus.Succeeded, clock.Now.UtcDateTime);
        await using (var context = factory.CreateContext())
        {
            context.Payments.Add(payment);
            await context.SaveChangesAsync();
        }
        var client = new BrokenCamPay();
        var service = new RefundService(factory, client, clock, new RefundPolicy());
        var refund = await service.RequestAsync("driver", payment.Id, clock.Now.UtcDateTime.AddDays(1));

        await Assert.ThrowsAsync<HttpRequestException>(() => service.ApproveAsync("admin", refund.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAsync("admin", refund.Id));
        Assert.Equal(1, client.Calls);
        Assert.Equal(RefundStatus.ReviewRequired, await StatusAsync());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ResolveAsync("driver", refund.Id, paid: true));
        await service.ResolveAsync("admin", refund.Id, paid: false);
        Assert.Equal(RefundStatus.AwaitingApproval, await StatusAsync());

        await Assert.ThrowsAsync<HttpRequestException>(() => service.ApproveAsync("admin", refund.Id));
        await service.ResolveAsync("admin", refund.Id, paid: true);
        Assert.Equal(RefundStatus.Paid, await StatusAsync());
        Assert.Equal(1, await new NotificationService(factory, clock).UnreadCountAsync("driver"));

        async Task<RefundStatus> StatusAsync() => Assert.Single((await service.ListForAdminAsync("admin", 1, 20)).Items).Status;
    }

    [Fact]
    public async Task RefundActions_LockedAdministrator_AreRefused()
    {
        await using var factory = await SeedAsync();
        await using (var context = factory.CreateContext())
        {
            context.Users.Single(x => x.Id == "admin").LockoutEnd = DateTimeOffset.MaxValue;
            await context.SaveChangesAsync();
        }
        var service = new RefundService(factory, new BrokenCamPay(), new MutableClock(), new RefundPolicy());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ListForAdminAsync("admin", 1, 20));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ApproveAsync("admin", Guid.NewGuid()));
    }

    private static Payment NewPayment(string reference, PaymentStatus status, DateTime createdAtUtc) => new()
    {
        Id = Guid.NewGuid(), UserId = "driver", ReservationReference = reference, AmountXaf = 1500,
        PayerPhone = Phone, Status = status, CreatedAtUtc = createdAtUtc
    };

    private static async Task<TestDbContextFactory> SeedAsync()
    {
        var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.AddRange(new ApplicationUser { Id = "driver", UserName = "driver" },
            new ApplicationUser { Id = "admin", UserName = "admin" });
        context.Roles.Add(new IdentityRole { Id = "admin-role", Name = AppRoles.Administrator, NormalizedName = "ADMINISTRATOR" });
        context.UserRoles.Add(new IdentityUserRole<string> { UserId = "admin", RoleId = "admin-role" });
        await context.SaveChangesAsync();
        return factory;
    }
}
