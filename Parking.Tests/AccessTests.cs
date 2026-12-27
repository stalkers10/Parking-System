using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Parking.Data.Entities;
using Parking.Services.Exceptions;
using Parking.Services.Implementations;
using Parking.Services.Payments;
using Parking.Services.Models;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

// FR-17 to FR-20, BR-08, BR-11. Vehicle LT123AB has reservation CODE2345 for space A1, from Start for two hours.
public sealed class AccessTests
{
    private static readonly DateTime Start = new(2027, 1, 4, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("CODE2345", 0)]
    [InlineData(" code-2345 ", 30)]
    [InlineData("lt 123-ab", 119)]
    public async Task ValidateEntry_ConfirmedInsideWindow_IsAccepted(string input, int minutes)
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        var now = Start.AddMinutes(minutes);

        var entry = await Service(database, now).ValidateEntryAsync(input);

        Assert.Equal(("CODE2345", "LT123AB", "Alpha", "A1", now),
            (entry.Code, entry.Plate, entry.ParkingLot, entry.SpaceNumber, entry.EntryAtUtc));
        await using var context = database.CreateContext();
        var log = await context.AccessLogs.Include(x => x.Reservation.ParkingSpace).SingleAsync();
        Assert.Equal((now, DateTimeKind.Utc), (log.EntryAtUtc, log.EntryAtUtc.Kind));
        Assert.Equal((ReservationStatus.InProgress, ParkingSpaceStatus.Occupied),
            (log.Reservation.Status, log.Reservation.ParkingSpace.Status));
    }

    [Theory]
    [InlineData(ReservationStatus.PendingPayment, "not paid")]
    [InlineData(ReservationStatus.InProgress, "already inside")]
    [InlineData(ReservationStatus.Completed, "already been used")]
    [InlineData(ReservationStatus.Cancelled, "cancelled")]
    [InlineData(ReservationStatus.Expired, "expired")]
    public async Task ValidateEntry_NotConfirmed_IsRefused(ReservationStatus status, string reason)
    {
        await using var database = await CreateDatabaseAsync(status);
        await RefusedAsync(database, Start, "CODE2345", reason, status);
    }

    [Theory]
    [InlineData(-1, "Too early")]
    [InlineData(120, "Too late")]
    public async Task ValidateEntry_OutsideWindow_IsRefused(int minutes, string reason)
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        await RefusedAsync(database, Start.AddMinutes(minutes), "CODE2345", reason);
    }

    [Theory]
    [InlineData("XX999", "No reservation")]
    [InlineData(" - ", "Enter a reservation code")]
    public async Task ValidateEntry_UnknownOrEmptyInput_IsRefused(string input, string reason)
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        await RefusedAsync(database, Start, input, reason);
    }

    [Fact]
    public async Task ValidateEntry_SpaceNotYetFreed_IsRefused()
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        await using (var context = database.CreateContext())
            await context.ParkingSpaces.ExecuteUpdateAsync(x => x.SetProperty(s => s.Status, ParkingSpaceStatus.Occupied));
        await RefusedAsync(database, Start, "CODE2345", "still occupied");
    }

    [Fact]
    public async Task ValidateEntry_PlateWithOldReservations_UsesTheActiveOne()
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        await using (var context = database.CreateContext())
        {
            context.Reservations.Add(Reservation("OLD23456", ReservationStatus.Completed, Start.AddDays(-1)));
            context.Reservations.Add(Reservation("NEW23456", ReservationStatus.Cancelled, Start.AddDays(1)));
            await context.SaveChangesAsync();
        }
        Assert.Equal("CODE2345", (await Service(database, Start).ValidateEntryAsync("LT123AB")).Code);
    }

    // The clock is read between loading and saving, so it can play the driver who cancels at that moment.
    [Fact]
    public async Task ValidateEntry_ReservationChangesMeanwhile_IsRefusedAndNothingIsSaved()
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        var clock = new Clock(Start, () =>
        {
            using var context = database.CreateContext();
            context.Reservations.ExecuteUpdate(x => x.SetProperty(r => r.Status, ReservationStatus.Cancelled));
        });

        var error = await Assert.ThrowsAsync<BusinessRuleException>(
            () => Service(database, clock).ValidateEntryAsync("CODE2345"));
        Assert.Contains("just changed", error.Message);
        await AssertUnchangedAsync(database, ReservationStatus.Cancelled);
    }

    // FR-19
    [Theory]
    [InlineData(60)]
    [InlineData(120)]
    public async Task ValidateExit_WithoutOverstay_CompletesAndFreesTheSpace(int minutes)
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        await new NotificationService(database, new Clock(Start)).ScheduleReservationEndAsync("driver", "CODE2345", Start.AddHours(2));
        await Service(database, Start).ValidateEntryAsync("CODE2345");
        var now = Start.AddMinutes(minutes);

        var exit = await Service(database, now).ValidateExitAsync("LT-123-AB");

        Assert.Equal((true, 0, now), (exit.Completed, exit.FeeXaf, exit.ExitAtUtc));
        await AssertExitAsync(database, ReservationStatus.Completed, ParkingSpaceStatus.Available);
        await using var context = database.CreateContext();
        Assert.False(await context.Payments.AnyAsync());
        // The reminder was due at 105 minutes: only a driver who left earlier must not get it.
        Assert.Equal(minutes > 105, await context.Notifications.AnyAsync(x => x.Message.Contains("approaching its end")));
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => Service(database, now).ValidateExitAsync("CODE2345"));
        Assert.Contains("already left", error.Message);
    }

    // FR-17, BR-08
    [Fact]
    public async Task ValidateExit_WithOverstay_WaitsUntilTheFeeIsPaid()
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        await Service(database, Start).ValidateEntryAsync("CODE2345");
        var late = Start.AddMinutes(181);

        var due = await Service(database, late).ValidateExitAsync("CODE2345");
        Assert.Equal((false, 1000, null), (due.Completed, due.FeeXaf, due.Payment));
        await AssertExitAsync(database, ReservationStatus.InProgress, ParkingSpaceStatus.Occupied);

        // Paying takes a while: the fee stays as announced.
        var service = Service(database, late.AddHours(1));
        var refused = await service.PayExitFeeAsync("CODE2345", SimulatedCamPayClient.RefusedPhone);
        Assert.Equal((false, 1000, PaymentStatus.Failed), (refused.Completed, refused.FeeXaf, refused.Payment));
        await AssertExitAsync(database, ReservationStatus.InProgress, ParkingSpaceStatus.Occupied);

        var paid = await service.PayExitFeeAsync("CODE2345", "237670000000");
        Assert.Equal((true, late, PaymentStatus.Succeeded), (paid.Completed, paid.ExitAtUtc, paid.Payment));
        await AssertExitAsync(database, ReservationStatus.Completed, ParkingSpaceStatus.Available);
        await using var context = database.CreateContext();
        var payment = await context.Payments.SingleAsync();
        Assert.Equal(("driver", 1000), (payment.UserId, payment.AmountXaf));
        Assert.True(await context.Notifications.AnyAsync(x => x.Message.Contains("exceeded")));
    }

    [Fact]
    public async Task ValidateExit_PaymentStillPending_KeepsTheVehicleInside()
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        await Service(database, Start).ValidateEntryAsync("CODE2345");
        await using (var context = database.CreateContext())
        {
            context.Payments.Add(new Payment
            {
                Id = Guid.NewGuid(), UserId = "driver", ReservationReference = "CODE2345-OVERSTAY", AmountXaf = 500,
                PayerPhone = "237670000000", Status = PaymentStatus.Pending, CreatedAtUtc = Start
            });
            await context.SaveChangesAsync();
        }
        var exit = await Service(database, Start.AddMinutes(121)).ValidateExitAsync("CODE2345");
        Assert.Equal((false, PaymentStatus.Pending), (exit.Completed, exit.Payment));
        await AssertExitAsync(database, ReservationStatus.InProgress, ParkingSpaceStatus.Occupied);
    }

    [Fact]
    public async Task ValidateExit_PriceWasRemoved_LetsTheVehicleOut()
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        await Service(database, Start).ValidateEntryAsync("CODE2345");
        await using (var context = database.CreateContext()) await context.PricingRules.ExecuteDeleteAsync();
        Assert.True((await Service(database, Start.AddHours(5)).ValidateExitAsync("CODE2345")).Completed);
    }

    [Theory]
    [InlineData(ReservationStatus.Confirmed)]
    [InlineData(ReservationStatus.Cancelled)]
    public async Task ValidateExit_VehicleNotInside_IsRefused(ReservationStatus status)
    {
        await using var database = await CreateDatabaseAsync(status);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => Service(database, Start).ValidateExitAsync("CODE2345"));
        Assert.Contains("not entered", error.Message);
        await AssertUnchangedAsync(database, status);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Service(database, Start).PayExitFeeAsync("CODE2345", "237670000000"));
    }

    // FR-20. Start is 11:00 in Cameroon, so today ends 13 hours later.
    [Fact]
    public async Task Lists_ArrivalsAndInside_ShowTheRightVehicles()
    {
        await using var database = await CreateDatabaseAsync(ReservationStatus.Confirmed);
        await using (var context = database.CreateContext())
        {
            context.Reservations.AddRange(
                Reservation("ENDED234", ReservationStatus.Confirmed, Start.AddHours(-3)),
                Reservation("TONIGHT2", ReservationStatus.Confirmed, Start.AddHours(12)),
                Reservation("TOMORROW", ReservationStatus.Confirmed, Start.AddHours(13)),
                Reservation("UNPAID23", ReservationStatus.PendingPayment, Start),
                Reservation("GONE2345", ReservationStatus.Completed, Start));
            await context.SaveChangesAsync();
        }
        var service = Service(database, Start);

        Assert.Equal("CODE2345,TONIGHT2", Codes(await service.ListArrivalsAsync(null, 1, 10)));
        Assert.Equal("TONIGHT2", Codes(await service.ListArrivalsAsync(null, 2, 1)));
        Assert.Equal("TONIGHT2", Codes(await service.ListArrivalsAsync("tonight", 1, 10)));
        Assert.Equal("CODE2345,TONIGHT2", Codes(await service.ListArrivalsAsync("lt 123", 1, 10)));
        Assert.Equal("CODE2345,TONIGHT2", Codes(await service.ListArrivalsAsync("Alph", 1, 10)));
        Assert.Equal("", Codes(await service.ListArrivalsAsync("%", 1, 10)));
        Assert.Equal("", Codes(await service.ListInsideAsync(null, 1, 10)));
        // ENDED234, CODE2345, TONIGHT2 and GONE2345 start today.
        Assert.Equal(4, await service.CountReservationsTodayAsync());

        await service.ValidateEntryAsync("CODE2345");
        Assert.Equal("TONIGHT2", Codes(await service.ListArrivalsAsync(null, 1, 10)));
        var inside = await service.ListInsideAsync(null, 1, 10);
        Assert.Equal("CODE2345", Codes(inside));
        Assert.Equal(Start, inside.Items[0].EntryAtUtc);

        static string Codes(PagedResult<AccessItem> page) => string.Join(",", page.Items.Select(x => x.Code));
    }

    private static async Task AssertExitAsync(TestDbContextFactory database, ReservationStatus status, ParkingSpaceStatus space)
    {
        await using var context = database.CreateContext();
        var reservation = await context.Reservations.Include(x => x.ParkingSpace).SingleAsync();
        Assert.Equal((status, space), (reservation.Status, reservation.ParkingSpace.Status));
    }

    private static async Task RefusedAsync(TestDbContextFactory database, DateTime now, string input, string reason,
        ReservationStatus status = ReservationStatus.Confirmed)
    {
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => Service(database, now).ValidateEntryAsync(input));
        Assert.Contains(reason, error.Message);
        await AssertUnchangedAsync(database, status);
    }

    private static async Task AssertUnchangedAsync(TestDbContextFactory database, ReservationStatus status)
    {
        await using var context = database.CreateContext();
        Assert.Equal(status, (await context.Reservations.SingleAsync()).Status);
        Assert.False(await context.AccessLogs.AnyAsync());
    }

    private static AccessService Service(TestDbContextFactory database, DateTime now) =>
        Service(database, new Clock(now));

    private static AccessService Service(TestDbContextFactory database, TimeProvider clock) => new(database,
        new PaymentService(database, new SimulatedCamPayClient(), clock), new NotificationService(database, clock), clock,
        NullLogger<AccessService>.Instance);

    private sealed class Clock(DateTime now, Action? onRead = null) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            onRead?.Invoke();
            return new(now);
        }
    }

    private static Reservation Reservation(string code, ReservationStatus status, DateTime start) => new()
    {
        Code = code, UserId = "driver", VehicleId = 1, ParkingSpaceId = 1, Status = status,
        StartUtc = start, EndUtc = start.AddHours(2), CreatedAtUtc = Start.AddDays(-2)
    };

    private static async Task<TestDbContextFactory> CreateDatabaseAsync(ReservationStatus status)
    {
        var database = await TestDbContextFactory.CreateAsync();
        await using var context = database.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        context.Vehicles.Add(new Vehicle { Id = 1, UserId = "driver", Plate = "LT123AB" });
        context.ParkingSpaces.Add(new ParkingSpace
        {
            Id = 1, SpaceNumber = "A1",
            ParkingLevel = new ParkingLevel { Name = "Ground", ParkingLot = new ParkingLot { Id = 1, Name = "Alpha" } }
        });
        context.PricingRules.Add(new PricingRule { ParkingLotId = 1, HourlyRate = 500, EffectiveFrom = Start.AddYears(-1) });
        context.Reservations.Add(Reservation("CODE2345", status, Start));
        await context.SaveChangesAsync();
        return database;
    }
}
