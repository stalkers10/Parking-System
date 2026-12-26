using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Parking.Data.Entities;
using Parking.Services.Exceptions;
using Parking.Services.Implementations;
using Parking.Services.Models;
using Parking.Services.Payments;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

// Car park 1 has two car spaces (A1, A2) and one motorbike space (M1), open 08:00 to 22:00 in Cameroon time.
public sealed class ReservationTests
{
    private const string Phone = "237600000000";
    private static readonly DateTime Now = new(2027, 1, 4, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Ten = Now.AddHours(2);
    private static readonly CreateReservationRequest Request = new(1, 1, Ten, Ten.AddHours(2));

    // FR-11, FR-13
    [Fact]
    public async Task Create_FreeSpace_HoldsItForTenMinutes()
    {
        await using var app = await App.CreateAsync();
        var item = await app.Reservations.CreateAsync("ann", Request);

        Assert.Equal(ReservationStatus.PendingPayment, item.Status);
        Assert.Equal(Now.AddMinutes(10), item.HoldUntilUtc);
        Assert.Equal("A1", item.SpaceNumber);
        Assert.Equal(1000, item.PriceXaf);
        Assert.Matches("^[A-HJKMNP-Z2-9]{8}$", item.Code);
        Assert.Equal(1, await app.FreeCarSpacesAsync());

        app.Clock.Now = Now.AddMinutes(10);
        Assert.Equal(2, await app.FreeCarSpacesAsync());
    }

    // BR-01
    [Fact]
    public async Task Create_SpaceHeldByAnotherDriver_IsRejected()
    {
        await using var app = await App.CreateAsync();
        await app.Reservations.CreateAsync("ann", Request with { ParkingSpaceId = 1 });

        await RefusedAsync(app, "ben", Request with { VehicleId = 2, ParkingSpaceId = 1 }, "no longer free");
        Assert.Equal("A2", (await app.Reservations.CreateAsync("ben", Request with { VehicleId = 2 })).SpaceNumber);
        await RefusedAsync(app, "cat", Request with { VehicleId = 3 }, "No space is free");
    }

    [Fact]
    public async Task Create_AdjacentSlot_IsAccepted()
    {
        await using var app = await App.CreateAsync();
        await app.Reservations.CreateAsync("ann", Request with { ParkingSpaceId = 1 });
        var next = await app.Reservations.CreateAsync("ben", new(2, 1, Ten.AddHours(2), Ten.AddHours(3), 1));
        Assert.Equal("A1", next.SpaceNumber);
    }

    // BR-02, BR-03, BR-05 and ownership
    [Fact]
    public async Task Create_BrokenRule_IsRejected()
    {
        await using var app = await App.CreateAsync();
        await RefusedAsync(app, "ann", Request with { EndUtc = Ten.AddHours(12) }, "not open");
        await RefusedAsync(app, "ann", Request with { EndUtc = Ten }, "after the arrival");
        await RefusedAsync(app, "ann", Request with { StartUtc = Now.AddMinutes(-1) }, "in the past");
        await RefusedAsync(app, "ann", Request with { ParkingLotId = 99 }, "not open");
        await RefusedAsync(app, "ann", Request with { ParkingSpaceId = 3 }, "not made for your vehicle");
        await RefusedAsync(app, "ann", Request with { ParkingSpaceId = 99 }, "no longer free");
        await RefusedAsync(app, "ann", Request with { VehicleId = 2 }, "one of your vehicles");
        Assert.Equal(2, await app.FreeCarSpacesAsync());
    }

    // BR-04
    [Fact]
    public async Task Create_SecondActiveReservationForVehicle_IsRejectedUntilTheHoldEnds()
    {
        await using var app = await App.CreateAsync();
        await app.Reservations.CreateAsync("ann", Request);
        var later = Request with { StartUtc = Ten.AddHours(5), EndUtc = Ten.AddHours(6) };

        await RefusedAsync(app, "ann", later, "already has an active reservation");
        app.Clock.Now = Now.AddMinutes(10);
        await app.Reservations.CreateAsync("ann", later);
    }

    // BR-07: the driver pays the manager's price, and a car park without a price cannot be booked.
    [Fact]
    public async Task Create_Price_ComesFromTheRuleOfTheSpaceType()
    {
        await using var app = await App.CreateAsync();
        await using var context = app.Database.CreateContext();
        var general = await context.PricingRules.SingleAsync();
        context.PricingRules.Add(new PricingRule
        {
            ParkingLotId = 1, SpaceType = ParkingSpaceType.Standard, HourlyRate = 300, EffectiveFrom = general.EffectiveFrom
        });
        await context.SaveChangesAsync();
        Assert.Equal(600, (await app.Reservations.CreateAsync("ann", Request)).PriceXaf);

        await context.PricingRules.ExecuteUpdateAsync(x => x.SetProperty(p => p.IsActive, false));
        await RefusedAsync(app, "ben", Request with { VehicleId = 2 }, "no price");
        await context.PricingRules.ExecuteUpdateAsync(x => x.SetProperty(p => p.IsActive, true)
            .SetProperty(p => p.EffectiveFrom, Request.StartUtc.AddDays(1)));
        await RefusedAsync(app, "ben", Request with { VehicleId = 2 }, "no price");
    }

    [Fact]
    public async Task Pay_Successful_ConfirmsOnceAndNotifies()
    {
        await using var app = await App.CreateAsync();
        var item = await app.Reservations.CreateAsync("ann", Request);

        var paid = await app.Reservations.PayAsync("ann", item.Code, Phone);
        await app.Reservations.SettleAllAsync();
        await app.Reservations.RefreshAsync("ann", item.Code);

        Assert.Equal((ReservationStatus.Confirmed, PaymentStatus.Succeeded, null),
            (paid.Status, paid.PaymentStatus, paid.HoldUntilUtc));
        Assert.Equal(1, await app.NotificationsAsync("is confirmed"));
        Assert.Equal(1, await app.NotificationsAsync("approaching its end"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.PayAsync("ann", item.Code, Phone));

        app.Clock.Now = Now.AddMinutes(11);
        await app.Reservations.SettleAllAsync();
        Assert.Equal(ReservationStatus.Confirmed, await app.StatusAsync(item.Code));
        Assert.Equal(1, await app.FreeCarSpacesAsync());
    }

    [Fact]
    public async Task Pay_FailedPayment_CanBeTriedAgainWhileHeld()
    {
        await using var app = await App.CreateAsync();
        var item = await app.Reservations.CreateAsync("ann", Request);

        app.CamPay.Status = "FAILED";
        var failed = await app.Reservations.PayAsync("ann", item.Code, Phone);
        Assert.Equal((ReservationStatus.PendingPayment, PaymentStatus.Failed), (failed.Status, failed.PaymentStatus));

        app.CamPay.Status = "SUCCESSFUL";
        Assert.Equal(ReservationStatus.Confirmed, (await app.Reservations.PayAsync("ann", item.Code, Phone)).Status);
    }

    [Fact]
    public async Task Pay_AfterTheHold_IsRejectedAndNothingIsCharged()
    {
        await using var app = await App.CreateAsync();
        var item = await app.Reservations.CreateAsync("ann", Request);
        app.Clock.Now = Now.AddMinutes(10);

        await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.PayAsync("ann", item.Code, Phone));
        await app.Reservations.SettleAllAsync();

        Assert.Equal(ReservationStatus.Expired, await app.StatusAsync(item.Code));
        await using var context = app.Database.CreateContext();
        Assert.False(await context.Payments.AnyAsync());
    }

    [Fact]
    public async Task GetPayRefresh_AnotherDriversReservation_IsNotFound()
    {
        await using var app = await App.CreateAsync();
        var item = await app.Reservations.CreateAsync("ann", Request);
        Assert.Null(await app.Reservations.GetAsync("ben", item.Code));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => app.Reservations.PayAsync("ben", item.Code, Phone));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => app.Reservations.RefreshAsync("ben", item.Code));
    }

    [Fact]
    public async Task ListAwaitingPayment_RunningHold_IsListedForItsDriverOnly()
    {
        await using var app = await App.CreateAsync();
        var item = await app.Reservations.CreateAsync("ann", Request);

        Assert.Equal(item.Code, Assert.Single(await app.Reservations.ListAwaitingPaymentAsync("ann")).Code);
        Assert.Empty(await app.Reservations.ListAwaitingPaymentAsync("ben"));
        app.Clock.Now = Now.AddMinutes(10);
        Assert.Empty(await app.Reservations.ListAwaitingPaymentAsync("ann"));
    }

    // FR-26
    [Fact]
    public async Task List_FilterSearchSortAndPage_ReturnOnlyTheDriversOwn()
    {
        await using var app = await App.CreateAsync();
        await using (var context = app.Database.CreateContext())
        {
            context.Vehicles.Add(new Vehicle { Id = 9, UserId = "ann", Plate = "CE999", Type = VehicleType.Car });
            context.Reservations.AddRange(
                Row("AAA", "ann", 1, 1, 500, ReservationStatus.Completed), Row("BBB", "ann", 9, 3, 1500, ReservationStatus.Confirmed),
                Row("CCC", "ann", 1, 2, 2000, ReservationStatus.Completed), Row("DDD", "ben", 2, 4, 9000, ReservationStatus.Completed));
            await context.SaveChangesAsync();
        }

        Assert.Equal("BBB,CCC,AAA", await ListAsync(new()));
        Assert.Equal("AAA,CCC,BBB", await ListAsync(new() { Sort = ReservationSort.EarliestArrival }));
        Assert.Equal("CCC,BBB,AAA", await ListAsync(new() { Sort = ReservationSort.HighestPrice }));
        Assert.Equal("CCC,AAA", await ListAsync(new() { Status = ReservationStatus.Completed }));
        Assert.Equal("CCC", await ListAsync(new() { Text = " CC " }));
        Assert.Equal("BBB", await ListAsync(new() { Text = "CE9" }));
        Assert.Equal("BBB,CCC,AAA", await ListAsync(new() { Text = "Alph" }));
        Assert.Equal("AAA", await ListAsync(new() { PageNumber = 2, PageSize = 2 }));

        async Task<string> ListAsync(ReservationListRequest request) =>
            string.Join(",", (await app.Reservations.ListAsync("ann", request)).Items.Select(x => x.Code));

        static Reservation Row(string code, string user, int vehicle, int day, int price, ReservationStatus status) => new()
        {
            Code = code, UserId = user, VehicleId = vehicle, ParkingSpaceId = 1, PriceXaf = price, Status = status,
            StartUtc = Ten.AddDays(day), EndUtc = Ten.AddDays(day).AddHours(1), CreatedAtUtc = Now
        };
    }

    // The provider can confirm a payment after the hold has ended.
    [Theory]
    [InlineData(0, "A1")]  // still free
    [InlineData(1, "A2")]  // A1 is gone, another car space is free
    public async Task LatePayment_SpaceAvailable_ConfirmsReservation(int otherBookings, string expectedSpace)
    {
        await using var app = await App.CreateAsync();
        var code = await app.PayLateAsync(otherBookings);
        var item = await app.Reservations.GetAsync("ann", code);

        Assert.Equal((ReservationStatus.Confirmed, expectedSpace), (item!.Status, item.SpaceNumber));
    }

    [Fact]
    public async Task LatePayment_NoSpaceLeft_CancelsAndRequestsOneFullRefund()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PayLateAsync(otherBookings: 2);
        await app.Reservations.SettleAllAsync();

        Assert.Equal(ReservationStatus.Cancelled, await app.StatusAsync(code));
        Assert.Equal(1, await app.NotificationsAsync("full refund"));
        await using var context = app.Database.CreateContext();
        var refund = await context.Refunds.SingleAsync();
        // Less than two hours before the start, where a driver who cancels gets only half back.
        Assert.Equal((1000, RefundStatus.AwaitingApproval), (refund.AmountXaf, refund.Status));
    }

    [Fact]
    public async Task LatePayment_DriverBookedAgain_RefundsTheFirstBooking()
    {
        await using var app = await App.CreateAsync();
        var first = await app.HoldWithPendingPaymentAsync();
        app.Clock.Now = Now.AddMinutes(11);
        var second = await app.Reservations.CreateAsync("ann", Request);
        app.CamPay.Status = "SUCCESSFUL";
        await app.Reservations.RefreshAsync("ann", first);

        Assert.Equal(ReservationStatus.Cancelled, await app.StatusAsync(first));
        Assert.Equal(ReservationStatus.PendingPayment, await app.StatusAsync(second.Code));
    }

    // A driver who paid and did not come is Expired too, and must not be confirmed again.
    [Fact]
    public async Task SettleAll_PaidReservationExpiredByNoShow_StaysExpired()
    {
        await using var app = await App.CreateAsync();
        var item = await app.Reservations.CreateAsync("ann", Request);
        await app.Reservations.PayAsync("ann", item.Code, Phone);
        await using (var context = app.Database.CreateContext())
            await context.Reservations.ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, ReservationStatus.Expired));

        await app.Reservations.SettleAllAsync();
        Assert.Equal(ReservationStatus.Expired, await app.StatusAsync(item.Code));
    }

    private static async Task RefusedAsync(App app, string user, CreateReservationRequest request, string message) =>
        Assert.Contains(message, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => app.Reservations.CreateAsync(user, request))).Message);

    private sealed class MutableClock : TimeProvider
    {
        public DateTime Now { get; set; } = ReservationTests.Now;
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private sealed class FakeCamPay : ICamPayClient
    {
        private readonly Dictionary<string, (string Reference, int Amount)> collected = [];
        public string Status { get; set; } = "SUCCESSFUL";

        public Task<string> CollectAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken)
        {
            collected["tx-" + externalReference] = (externalReference, amountXaf);
            return Task.FromResult("tx-" + externalReference);
        }

        public Task<string> WithdrawAsync(int amountXaf, string phone, string externalReference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<CamPayTransaction> GetTransactionAsync(string reference, CancellationToken cancellationToken) =>
            Task.FromResult(new CamPayTransaction(
                reference, collected[reference].Reference, Status, collected[reference].Amount, "XAF"));
    }

    private sealed class App(TestDbContextFactory database) : IAsyncDisposable
    {
        public TestDbContextFactory Database => database;
        public MutableClock Clock { get; } = new();
        public FakeCamPay CamPay { get; } = new();
        public ReservationService Reservations { get; private set; } = null!;

        public static async Task<App> CreateAsync()
        {
            var database = await TestDbContextFactory.CreateAsync();
            await using var context = database.CreateContext();
            string[] drivers = ["ann", "ben", "cat"];
            for (var i = 0; i < drivers.Length; i++)
            {
                context.Users.Add(new ApplicationUser { Id = drivers[i], UserName = drivers[i] });
                context.Vehicles.Add(new Vehicle { Id = i + 1, UserId = drivers[i], Plate = $"LT{i}", Type = VehicleType.Car });
            }
            var level = new ParkingLevel
            {
                Name = "Ground",
                ParkingLot = new ParkingLot
                {
                    Id = 1, Name = "Alpha", City = "Yaounde", Address = "Centre", OpeningTime = new(8, 0), ClosingTime = new(22, 0)
                }
            };
            context.ParkingSpaces.AddRange(
                new ParkingSpace { Id = 1, ParkingLevel = level, SpaceNumber = "A1" },
                new ParkingSpace { Id = 2, ParkingLevel = level, SpaceNumber = "A2" },
                new ParkingSpace { Id = 3, ParkingLevel = level, SpaceNumber = "M1", Type = ParkingSpaceType.Motorcycle });
            context.PricingRules.Add(new PricingRule
            {
                ParkingLot = level.ParkingLot, HourlyRate = 500, EffectiveFrom = ReservationTests.Now.AddYears(-1)
            });
            await context.SaveChangesAsync();

            var app = new App(database);
            app.Reservations = new ReservationService(database, new PaymentService(database, app.CamPay, app.Clock),
                new RefundService(database, app.CamPay, app.Clock, new RefundPolicy()),
                new NotificationService(database, app.Clock), app.Clock, NullLogger<ReservationService>.Instance);
            return app;
        }

        public async Task<string> HoldWithPendingPaymentAsync()
        {
            var item = await Reservations.CreateAsync("ann", Request);
            CamPay.Status = "PENDING";
            var waiting = await Reservations.PayAsync("ann", item.Code, Phone);
            Assert.Equal((ReservationStatus.PendingPayment, PaymentStatus.Pending), (waiting.Status, waiting.PaymentStatus));
            return item.Code;
        }

        // Ann pays, her hold ends, others book, and only then the provider reports success.
        public async Task<string> PayLateAsync(int otherBookings)
        {
            var code = await HoldWithPendingPaymentAsync();
            Clock.Now = ReservationTests.Now.AddMinutes(11);
            await Reservations.SettleAllAsync();
            Assert.Equal(ReservationStatus.Expired, await StatusAsync(code));
            if (otherBookings > 0) await Reservations.CreateAsync("ben", Request with { VehicleId = 2 });
            if (otherBookings > 1) await Reservations.CreateAsync("cat", Request with { VehicleId = 3 });
            CamPay.Status = "SUCCESSFUL";
            await Reservations.RefreshAsync("ann", code);
            return code;
        }

        public Task<int> FreeCarSpacesAsync() => new AvailabilityService(database, Clock)
            .CountFreeSpacesAsync(1, Request.StartUtc, Request.EndUtc, VehicleType.Car);

        public async Task<ReservationStatus> StatusAsync(string code)
        {
            await using var context = database.CreateContext();
            return await context.Reservations.Where(x => x.Code == code).Select(x => x.Status).SingleAsync();
        }

        public async Task<int> NotificationsAsync(string text)
        {
            await using var context = database.CreateContext();
            return await context.Notifications.CountAsync(x => x.Message.Contains(text));
        }

        public ValueTask DisposeAsync() => database.DisposeAsync();
    }
}
