using Microsoft.EntityFrameworkCore;
using Parking.Data.Entities;
using Parking.Services.DTOs;
using Parking.Services.Exceptions;
using Parking.Services.Models;
using Parking.Services.Services;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

// FR-07, FR-24. Alpha is open from 08:00 to 18:00 and has spaces A1, A2 and A10. Now is 12:30 in Cameroon.
public sealed class ManagerTests
{
    private static readonly DateTime Now = new(2027, 1, 4, 11, 30, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2027, 1, 4);

    [Fact]
    public async Task ListSpaces_FiltersAndShowsBookedSpacesAsReserved()
    {
        await using var database = await CreateDatabaseAsync();
        await AddAsync(database, Reservation(2, ReservationStatus.Confirmed, Now.AddHours(-1), 2),
            Reservation(3, ReservationStatus.Confirmed, Now.AddHours(1), 2));
        var service = Spaces(database);

        Assert.Equal("A1,A2,A10", await NumbersAsync(new(1)));
        Assert.Equal("A2", await NumbersAsync(new(1, Status: ParkingSpaceStatus.Reserved)));
        Assert.Equal("A1,A10", await NumbersAsync(new(1, Status: ParkingSpaceStatus.Available)));
        Assert.Equal("A10", await NumbersAsync(new(1, Type: ParkingSpaceType.Motorcycle)));
        Assert.Equal("A1,A10", await NumbersAsync(new(1, Search: " A1 ")));
        Assert.Equal("A10", await NumbersAsync(new(1, PageNumber: 2, PageSize: 2)));
        Assert.Equal("", await NumbersAsync(new(1, ParkingLevelId: 99)));

        Assert.True(await service.DeactivateAsync(1));
        Assert.Equal("A2,A10", await NumbersAsync(new(1)));
        Assert.Equal("A1", await NumbersAsync(new(1, Removed: true)));
        Assert.True(await service.ActivateAsync(1));
        Assert.Equal("A1,A2,A10", await NumbersAsync(new(1)));
        Assert.False(await service.ActivateAsync(99));

        async Task<string> NumbersAsync(SpaceListRequest request) =>
            string.Join(",", (await service.ListAsync(request)).Items.Select(x => x.SpaceNumber));
    }

    [Theory]
    [InlineData(ReservationStatus.Confirmed, 24, false)]
    [InlineData(ReservationStatus.InProgress, -5, false)]
    [InlineData(ReservationStatus.Confirmed, -5, true)]
    [InlineData(ReservationStatus.Cancelled, 24, true)]
    public async Task ChangeSpace_InUse_IsRefused(ReservationStatus status, int startsInHours, bool allowed)
    {
        await using var database = await CreateDatabaseAsync();
        await AddAsync(database, Reservation(1, status, Now.AddHours(startsInHours), 2));
        var service = Spaces(database);
        Func<Task<bool>>[] changes =
        [
            () => service.SetOutOfServiceAsync(1, true),
            () => service.UpdateAsync(1, new CreateParkingSpaceRequest { ParkingLevelId = 1, SpaceNumber = "A1", Type = ParkingSpaceType.Accessible }),
            () => service.DeactivateAsync(1)
        ];
        foreach (var change in changes)
        {
            if (allowed) Assert.True(await change());
            else await Assert.ThrowsAsync<BusinessRuleException>(change);
        }
        // A new number does not change what the driver booked.
        Assert.True(await service.UpdateAsync(1, new CreateParkingSpaceRequest
        {
            ParkingLevelId = 1, SpaceNumber = "B1", Type = allowed ? ParkingSpaceType.Accessible : ParkingSpaceType.Standard
        }));
    }

    [Fact]
    public async Task SetOutOfService_BackInService_KeepsAnOccupiedSpaceOccupied()
    {
        await using var database = await CreateDatabaseAsync();
        var service = Spaces(database);
        await service.SetOutOfServiceAsync(1, true);
        Assert.Equal(ParkingSpaceStatus.OutOfService, (await service.GetByIdAsync(1))!.Status);
        await service.SetOutOfServiceAsync(1, false);
        Assert.Equal(ParkingSpaceStatus.Available, (await service.GetByIdAsync(1))!.Status);

        await using (var context = database.CreateContext())
            await context.ParkingSpaces.ExecuteUpdateAsync(x => x.SetProperty(s => s.Status, ParkingSpaceStatus.Occupied));
        await service.SetOutOfServiceAsync(1, false);
        Assert.Equal(ParkingSpaceStatus.Occupied, (await service.GetByIdAsync(1))!.Status);
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.SetOutOfServiceAsync(1, true));
    }

    [Fact]
    public async Task Activity_CountsPaidBookingsAndOccupancy()
    {
        await using var database = await CreateDatabaseAsync();
        var unpaid = Reservation(1, ReservationStatus.Expired, Now, 1);
        unpaid.HoldUntilUtc = Now;
        await AddAsync(database, unpaid,
            Reservation(1, ReservationStatus.PendingPayment, Now, 1),
            // 10:30 to 12:30 in Cameroon.
            Reservation(1, ReservationStatus.Completed, Now.AddHours(-2), 2),
            // 12:30 to 13:30.
            Reservation(2, ReservationStatus.InProgress, Now, 1),
            Reservation(3, ReservationStatus.Cancelled, Now, 1),
            Reservation(3, ReservationStatus.Expired, Now.AddHours(-2), 1),
            Reservation(3, ReservationStatus.Confirmed, Now.AddHours(-3), 1),
            // Began yesterday at 23:00 and ends today at 01:00: only the hour of today counts.
            Reservation(2, ReservationStatus.Completed, new(2027, 1, 3, 22, 0, 0, DateTimeKind.Utc), 2));

        var activity = await Dashboard(database).GetActivityAsync(Today, Today);

        Assert.Equal((5, 1, 2), (activity.Reservations, activity.Cancelled, activity.NoShows));
        var lot = Assert.Single(activity.CarParks);
        Assert.Equal((3, 5), (lot.Spaces, lot.Reservations));
        // 4 booked hours of 3 spaces that are open for 10 hours.
        Assert.Equal(4 / 30.0, lot.Occupancy, 6);
        var hours = activity.OccupancyByHour();
        Assert.Equal([1 / 3.0, 0, 0.5 / 3, 1 / 3.0, 1 / 3.0, 0.5 / 3, 0],
            new[] { 0, 1, 10, 11, 12, 13, 14 }.Select(x => hours[x]), (a, b) => Math.Abs(a - b) < 1e-9);
        Assert.Equal(hours, activity.OccupancyByHour(1));

        var twoDays = await Dashboard(database).GetActivityAsync(Today.AddDays(-1), Today);
        Assert.Equal(6, twoDays.Reservations);
        Assert.Equal(5 / 60.0, twoDays.CarParks[0].Occupancy, 6);
    }

    [Fact]
    public async Task Activity_InvalidPeriod_IsRefused_AndNoDataIsZero()
    {
        await using var database = await CreateDatabaseAsync();
        var service = Dashboard(database);
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetActivityAsync(Today, Today.AddDays(-1)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetActivityAsync(Today, Today.AddDays(366)));
        await using (var context = database.CreateContext()) await context.ParkingSpaces.ExecuteDeleteAsync();
        var activity = await service.GetActivityAsync(Today, Today);
        Assert.Equal((0, 0.0), (activity.Reservations, activity.CarParks[0].Occupancy));
        Assert.All(activity.OccupancyByHour(), x => Assert.Equal(0, x));
    }

    private static ParkingSpaceService Spaces(TestDbContextFactory database) => new(database, new Clock());
    private static ManagerDashboardService Dashboard(TestDbContextFactory database) => new(database, new Clock());

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private static Reservation Reservation(int spaceId, ReservationStatus status, DateTime start, int hours) => new()
    {
        Code = Guid.NewGuid().ToString("N")[..8], UserId = "driver", VehicleId = 1, ParkingSpaceId = spaceId, Status = status,
        StartUtc = start, EndUtc = start.AddHours(hours), CreatedAtUtc = start.AddDays(-1)
    };

    private static async Task AddAsync(TestDbContextFactory database, params Reservation[] reservations)
    {
        await using var context = database.CreateContext();
        context.Reservations.AddRange(reservations);
        await context.SaveChangesAsync();
    }

    private static async Task<TestDbContextFactory> CreateDatabaseAsync()
    {
        var database = await TestDbContextFactory.CreateAsync();
        await using var context = database.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        context.Vehicles.Add(new Vehicle { Id = 1, UserId = "driver", Plate = "LT123AB" });
        context.ParkingLevels.Add(new ParkingLevel
        {
            Id = 1, Name = "Ground",
            ParkingLot = new ParkingLot { Id = 1, Name = "Alpha", OpeningTime = new(8, 0), ClosingTime = new(18, 0) }
        });
        context.ParkingSpaces.AddRange(
            new ParkingSpace { Id = 1, ParkingLevelId = 1, SpaceNumber = "A1" },
            new ParkingSpace { Id = 2, ParkingLevelId = 1, SpaceNumber = "A2" },
            new ParkingSpace { Id = 3, ParkingLevelId = 1, SpaceNumber = "A10", Type = ParkingSpaceType.Motorcycle });
        await context.SaveChangesAsync();
        return database;
    }
}
