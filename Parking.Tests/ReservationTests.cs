using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Parking.Data.Entities;
using Parking.Services.Exceptions;
using Parking.Services.Implementations;
using Parking.Services.Models;
using Parking.Services.Payments;
using Parking.Services.Rules;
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

    // FR-12, BR-09: the stay costs 1000 XAF and starts two hours after Now.
    [Theory]
    [InlineData(0, 1000, RefundStatus.AwaitingApproval)]  // exactly two hours before
    [InlineData(1, 500, RefundStatus.AwaitingApproval)]
    [InlineData(119, 500, RefundStatus.AwaitingApproval)]
    [InlineData(120, 0, RefundStatus.NoRefund)]           // the stay has started
    public async Task Cancel_PaidReservation_RefundsByCancellationTime(int minutesLater, int expected, RefundStatus status)
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        app.Clock.Now = Now.AddMinutes(minutesLater);

        var refund = await app.Reservations.GetCancellationRefundAsync("ann", code);
        var item = await app.Reservations.CancelAsync("ann", code, refund);

        Assert.Equal((expected, ReservationStatus.Cancelled), (refund, item.Status));
        Assert.Equal([(expected, status)], await app.RefundsAsync());
        Assert.Equal(0, await app.NotificationsAsync("approaching its end"));
        Assert.Equal(1, await app.NotificationsAsync("is cancelled"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.CancelAsync("ann", code, 0));
        await app.Reservations.SettleAllAsync();
        Assert.Single(await app.RefundsAsync());
    }

    [Fact]
    public async Task Cancel_RefundChangedSinceShown_IsRejected()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        app.Clock.Now = Now.AddMinutes(1);

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.CancelAsync("ann", code, 1000));
        Assert.Contains("500 XAF", error.Message);
        Assert.Equal(ReservationStatus.Confirmed, await app.StatusAsync(code));
        Assert.Empty(await app.RefundsAsync());
    }

    [Theory]
    [InlineData(0, 1000)]    // the last moment for a full refund
    [InlineData(120, 500)]   // the last moment before the start
    public async Task Cancel_ClockPassesALimitMeanwhile_PaysTheAgreedRefund(int minutesLater, int expected)
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        app.Clock.Now = Now.AddMinutes(minutesLater).AddMilliseconds(minutesLater == 0 ? 0 : -1);
        app.Clock.Step = TimeSpan.FromMilliseconds(1);

        await app.Reservations.CancelAsync("ann", code, expected);
        Assert.Equal([(expected, RefundStatus.AwaitingApproval)], await app.RefundsAsync());
    }

    [Fact]
    public async Task Cancel_InterruptedRefund_IsRequestedLaterWithTheSameAmount()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        await app.Reservations.CancelAsync("ann", code, 1000);
        // As if the application had stopped between the cancellation and the refund request.
        await using (var context = app.Database.CreateContext()) await context.Refunds.ExecuteDeleteAsync();

        app.Clock.Now = Now.AddHours(3);
        await app.Reservations.SettleAllAsync();
        Assert.Equal([(1000, RefundStatus.AwaitingApproval)], await app.RefundsAsync());
    }

    [Fact]
    public async Task Cancel_UnpaidHold_FreesSpaceAndVehicleAtOnce()
    {
        await using var app = await App.CreateAsync();
        var item = await app.Reservations.CreateAsync("ann", Request);
        await app.Reservations.CancelAsync("ann", item.Code, 0);

        Assert.Equal(2, await app.FreeCarSpacesAsync());
        await app.Reservations.CreateAsync("ann", Request);
        await app.Reservations.SettleAllAsync();
        Assert.Equal(ReservationStatus.Cancelled, await app.StatusAsync(item.Code));
        Assert.Empty(await app.RefundsAsync());
    }

    [Fact]
    public async Task Cancel_HoldWithPaymentUnderway_RefundsInFullIfItArrives()
    {
        await using var app = await App.CreateAsync();
        var code = await app.HoldWithPendingPaymentAsync();
        await app.Reservations.CancelAsync("ann", code, 0);
        app.Clock.Now = Now.AddMinutes(5);
        app.CamPay.Status = "SUCCESSFUL";
        await app.Reservations.RefreshAsync("ann", code);

        Assert.Equal(ReservationStatus.Cancelled, await app.StatusAsync(code));
        Assert.Equal([(1000, RefundStatus.AwaitingApproval)], await app.RefundsAsync());
    }

    [Fact]
    public async Task Cancel_NotAllowed_ChangesNothing()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => app.Reservations.GetCancellationRefundAsync("ben", code));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => app.Reservations.CancelAsync("ben", code, 1000));

        await using (var context = app.Database.CreateContext())
            await context.Reservations.ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, ReservationStatus.InProgress));
        await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.CancelAsync("ann", code, 0));
        Assert.Equal(ReservationStatus.InProgress, await app.StatusAsync(code));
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

    // FR-14, BR-06
    [Fact]
    public async Task SettleAll_DriverDoesNotArrive_ExpiresAfterTheToleranceAndFreesTheSpace()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();

        app.Clock.Now = Ten.AddMinutes(30);
        await app.Reservations.SettleAllAsync();
        Assert.Equal(ReservationStatus.Confirmed, await app.StatusAsync(code));

        app.Clock.Now = Ten.AddMinutes(31);
        await app.Reservations.SettleAllAsync();
        await app.Reservations.SettleAllAsync();
        Assert.Equal(ReservationStatus.Expired, await app.StatusAsync(code));
        Assert.Equal(2, await app.FreeCarSpacesAsync());
        Assert.Equal(1, await app.NotificationsAsync("did not arrive"));
        Assert.Equal(0, await app.NotificationsAsync("approaching its end"));
        Assert.Empty(await app.RefundsAsync());
    }

    [Fact]
    public async Task SettleAll_DriverArrived_DoesNotExpire()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        await app.SetStatusAsync(ReservationStatus.InProgress);
        app.Clock.Now = Ten.AddHours(1);
        await app.Reservations.SettleAllAsync();
        Assert.Equal(ReservationStatus.InProgress, await app.StatusAsync(code));
    }

    // FR-12, BR-10: the stay is 11:00 to 13:00 in Cameroon time and costs 1000 XAF.
    [Theory]
    [InlineData(ReservationStatus.Confirmed)]
    [InlineData(ReservationStatus.InProgress)]
    public async Task Extend_FreeSpace_ChangesTheStayOnlyOncePaid(ReservationStatus status)
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        await app.SetStatusAsync(status);

        var asked = await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(3));
        Assert.Equal((Ten.AddHours(2), 1000), (asked.EndUtc, asked.PriceXaf));
        Assert.Equal((code + "-E1", 500, Now.AddMinutes(10)),
            (asked.Extension!.Code, asked.Extension.PriceXaf, asked.Extension.HoldUntilUtc));

        var paid = await app.Reservations.PayExtensionAsync("ann", code, Phone);
        await app.Reservations.SettleAllAsync();
        Assert.Equal((status, Ten.AddHours(3), 1500, null), (paid.Status, paid.EndUtc, paid.PriceXaf, paid.Extension));
        Assert.Equal(1, await app.NotificationsAsync("now ends on"));
        await using (var context = app.Database.CreateContext())
            Assert.Equal(Ten.AddHours(3).AddMinutes(-15), (await context.Notifications.SingleAsync(x => x.Message.Contains("approaching"))).AvailableAtUtc);

        Assert.Equal(code + "-E2", (await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(4))).Extension!.Code);
        Assert.Empty(await app.RefundsAsync());
    }

    [Fact]
    public async Task Extend_WithinThePaidHour_IsFreeAndImmediate()
    {
        await using var app = await App.CreateAsync();
        var item = await app.Reservations.CreateAsync("ann", Request with { EndUtc = Ten.AddMinutes(90) });
        await app.Reservations.PayAsync("ann", item.Code, Phone);
        var longer = await app.Reservations.ExtendAsync("ann", item.Code, Ten.AddHours(2));
        Assert.Equal((Ten.AddHours(2), 1000, null), (longer.EndUtc, longer.PriceXaf, longer.Extension));
    }

    // BR-07: the manager's price, with a maximum of 1200 XAF per day.
    [Fact]
    public async Task Extend_Price_FollowsTheManagersRule()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        await using var context = app.Database.CreateContext();
        await context.PricingRules.ExecuteUpdateAsync(x => x.SetProperty(p => p.MaximumDailyPrice, 1200));
        Assert.Equal(200, (await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(6))).Extension!.PriceXaf);

        await context.PricingRules.ExecuteUpdateAsync(x => x.SetProperty(p => p.IsActive, false));
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.ExtendAsync("ann", code, Ten.AddHours(6)));
        Assert.Contains("no price", error.Message);
    }

    [Fact]
    public async Task Extend_BrokenRule_IsRejected()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        await app.Reservations.CreateAsync("ben", new(2, 1, Ten.AddHours(3), Ten.AddHours(4), 1));

        await NoAsync(Ten.AddHours(4), "not free");        // Ben has the space from Ten + 3 hours
        await NoAsync(Ten.AddHours(2), "after the current one");
        await NoAsync(Ten.AddHours(12), "closed");
        await Assert.ThrowsAsync<KeyNotFoundException>(() => app.Reservations.ExtendAsync("ben", code, Ten.AddHours(3)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.PayExtensionAsync("ann", code, Phone));
        Assert.NotNull((await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(3))).Extension);  // up to Ben exactly

        app.Clock.Now = Ten.AddHours(2);
        await NoAsync(Ten.AddHours(3), "no longer be extended");

        async Task NoAsync(DateTime end, string message) => Assert.Contains(message,
            (await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.ExtendAsync("ann", code, end))).Message);
    }

    [Fact]
    public async Task Extend_Unpaid_KeepsTheAddedTimeForTenMinutesOnly()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(4));
        await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(3));  // changed their mind
        var after = new CreateReservationRequest(2, 1, Ten.AddHours(2), Ten.AddHours(3), 1);
        await RefusedAsync(app, "ben", after, "no longer free");

        app.Clock.Now = Now.AddMinutes(10);
        await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.PayExtensionAsync("ann", code, Phone));
        await app.Reservations.SettleAllAsync();
        Assert.Null((await app.Reservations.GetAsync("ann", code))!.Extension);
        await app.Reservations.CreateAsync("ben", after);
        Assert.Equal(ReservationStatus.Confirmed, await app.StatusAsync(code));
    }

    // Two clicks at once: the second must not replace an extension whose payment is just starting.
    [Fact]
    public async Task Extend_PaymentOfTheLastOneBegan_IsRejectedUntilItFails()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(3));
        await using (var context = app.Database.CreateContext())
            await context.ReservationExtensions.ExecuteUpdateAsync(x => x.SetProperty(e => e.PaymentStartedAtUtc, Now));
        await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.ExtendAsync("ann", code, Ten.AddHours(4)));

        app.CamPay.Status = "FAILED";
        app.Clock.Now = Now.AddMinutes(1);
        Assert.Equal(PaymentStatus.Failed, (await app.Reservations.PayExtensionAsync("ann", code, Phone)).Extension!.PaymentStatus);
        app.CamPay.Status = "SUCCESSFUL";
        Assert.Equal(1000, (await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(4))).Extension!.PriceXaf);
        Assert.Equal(Ten.AddHours(4), (await app.Reservations.PayExtensionAsync("ann", code, Phone)).EndUtc);
    }

    // The payment succeeds after the ten minutes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Extend_PaidLate_AppliesOrRefundsInFull(bool spaceTaken)
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        app.CamPay.Status = "PENDING";
        await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(3));
        await app.Reservations.PayExtensionAsync("ann", code, Phone);
        await Assert.ThrowsAsync<BusinessRuleException>(() => app.Reservations.ExtendAsync("ann", code, Ten.AddHours(4)));

        app.Clock.Now = Now.AddMinutes(11);
        await app.Reservations.SettleAllAsync();
        if (spaceTaken) await app.Reservations.CreateAsync("ben", new(2, 1, Ten.AddHours(2), Ten.AddHours(3), 1));
        app.CamPay.Status = "SUCCESSFUL";
        var item = await app.Reservations.RefreshAsync("ann", code);
        await app.Reservations.SettleAllAsync();

        Assert.Equal((ReservationStatus.Confirmed, Ten.AddHours(spaceTaken ? 2 : 3), null), (item.Status, item.EndUtc, item.Extension));
        Assert.Equal(spaceTaken ? [(500, RefundStatus.AwaitingApproval)] : [], await app.RefundsAsync());
    }

    [Fact]
    public async Task Cancel_ExtendedReservation_RefundsBothPayments()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(3));
        await app.Reservations.PayExtensionAsync("ann", code, Phone);
        app.Clock.Now = Now.AddMinutes(1);

        Assert.Equal(750, await app.Reservations.GetCancellationRefundAsync("ann", code));
        await app.Reservations.CancelAsync("ann", code, 750);
        await using (var context = app.Database.CreateContext())  // as if the application stopped before the second refund
            await context.Refunds.Where(x => x.AmountXaf == 250).ExecuteDeleteAsync();
        app.Clock.Now = Now.AddHours(3);
        await app.Reservations.SettleAllAsync();
        Assert.Equal([250, 500], (await app.RefundsAsync()).Select(x => x.Item1).Order());
    }

    [Fact]
    public async Task Cancel_ExtensionPaymentUnderway_RefundsItInFullIfItArrives()
    {
        await using var app = await App.CreateAsync();
        var code = await app.PaidAsync();
        app.CamPay.Status = "PENDING";
        await app.Reservations.ExtendAsync("ann", code, Ten.AddHours(3));
        await app.Reservations.PayExtensionAsync("ann", code, Phone);
        app.Clock.Now = Now.AddMinutes(1);
        await app.Reservations.CancelAsync("ann", code, 500);

        app.CamPay.Status = "SUCCESSFUL";
        await app.Reservations.RefreshAsync("ann", code);
        Assert.Equal(ReservationStatus.Cancelled, await app.StatusAsync(code));
        Assert.Equal([(500, RefundStatus.AwaitingApproval), (500, RefundStatus.AwaitingApproval)], await app.RefundsAsync());
    }

    private static async Task RefusedAsync(App app, string user, CreateReservationRequest request, string message) =>
        Assert.Contains(message, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => app.Reservations.CreateAsync(user, request))).Message);

    private sealed class MutableClock : TimeProvider
    {
        public DateTime Now { get; set; } = ReservationTests.Now;
        // Added after every reading, like a real clock that never stands still.
        public TimeSpan Step { get; set; }
        public override DateTimeOffset GetUtcNow()
        {
            var now = Now;
            Now += Step;
            return new(now);
        }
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
                new NotificationService(database, app.Clock), new RefundPolicy(), new ParkingOptions(),
                app.Clock, NullLogger<ReservationService>.Instance);
            return app;
        }

        public async Task<string> PaidAsync()
        {
            var item = await Reservations.CreateAsync("ann", Request);
            Assert.Equal(ReservationStatus.Confirmed, (await Reservations.PayAsync("ann", item.Code, Phone)).Status);
            return item.Code;
        }

        public async Task SetStatusAsync(ReservationStatus status)
        {
            await using var context = database.CreateContext();
            await context.Reservations.ExecuteUpdateAsync(x => x.SetProperty(r => r.Status, status));
        }

        public async Task<List<(int, RefundStatus)>> RefundsAsync()
        {
            await using var context = database.CreateContext();
            return (await context.Refunds.ToListAsync()).Select(x => (x.AmountXaf, x.Status)).ToList();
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
