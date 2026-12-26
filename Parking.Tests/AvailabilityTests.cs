using Microsoft.EntityFrameworkCore;
using Parking.Data.Entities;
using Parking.Services.Exceptions;
using Parking.Services.Implementations;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

// The car park opens from 08:00 to 22:00 in Cameroon time, which is 07:00 to 21:00 UTC.
public sealed class AvailabilityTests
{
    private static readonly DateTime Ten = new(2027, 1, 4, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Noon = Ten.AddHours(2);

    // BR-03
    [Theory]
    [InlineData(VehicleType.Car, "A1,A2")]
    [InlineData(VehicleType.Motorbike, "M1")]
    [InlineData(VehicleType.Electric, "E1,A1,A2")]       // charging space first
    [InlineData(VehicleType.DisabledAccess, "D1,A1,A2")] // accessible space first
    public async Task FindFreeSpaces_VehicleType_ReturnsCompatibleSpacesBestFirst(VehicleType vehicle, string expected)
    {
        await using var database = await CreateDatabaseAsync();
        var service = new AvailabilityService(database, TimeProvider.System);

        var spaces = await service.FindFreeSpacesAsync(1, Ten, Noon, vehicle);

        Assert.Equal(expected, string.Join(",", spaces.Select(x => x.SpaceNumber)));
        Assert.Equal(spaces.Count, await service.CountFreeSpacesAsync(1, Ten, Noon, vehicle));
    }

    // BR-01, FR-10: A1 is reserved from 10:00 to 12:00 UTC.
    [Theory]
    [InlineData(-2, 0, 2)]  // ends when the reservation starts
    [InlineData(2, 4, 2)]   // starts when the reservation ends
    [InlineData(1, 3, 1)]
    [InlineData(-1, 3, 1)]
    public async Task CountFreeSpaces_ReservedSpace_IsTakenOnlyWhenSlotsOverlap(int startOffset, int endOffset, int expected)
    {
        await using var database = await CreateDatabaseAsync();
        await ReserveAsync(database, "A1", ReservationStatus.Confirmed);

        Assert.Equal(expected, await new AvailabilityService(database, TimeProvider.System).CountFreeSpacesAsync(
            1, Ten.AddHours(startOffset), Ten.AddHours(endOffset), VehicleType.Car));
    }

    [Theory]
    [InlineData(ReservationStatus.Confirmed, 1)]
    [InlineData(ReservationStatus.InProgress, 1)]
    [InlineData(ReservationStatus.Completed, 2)]
    [InlineData(ReservationStatus.Cancelled, 2)]
    [InlineData(ReservationStatus.Expired, 2)]
    public async Task CountFreeSpaces_ReservationStatus_OnlyActiveOnesTakeTheSpace(ReservationStatus status, int expected)
    {
        await using var database = await CreateDatabaseAsync();
        await ReserveAsync(database, "A1", status);

        Assert.Equal(expected, await new AvailabilityService(database, TimeProvider.System).CountFreeSpacesAsync(1, Ten, Noon, VehicleType.Car));
    }

    [Fact]
    public async Task CountFreeSpaces_UnusableSpaces_AreNotCounted()
    {
        await using var database = await CreateDatabaseAsync();
        await using (var context = database.CreateContext())
        {
            (await context.ParkingSpaces.SingleAsync(x => x.SpaceNumber == "A1")).Status = ParkingSpaceStatus.OutOfService;
            (await context.ParkingSpaces.SingleAsync(x => x.SpaceNumber == "A2")).IsActive = false;
            await context.SaveChangesAsync();
        }

        Assert.Equal(0, await new AvailabilityService(database, TimeProvider.System).CountFreeSpacesAsync(1, Ten, Noon, VehicleType.Car));
    }

    [Fact]
    public async Task CountFreeSpaces_SpaceOccupiedNow_IsStillFreeForALaterSlot()
    {
        await using var database = await CreateDatabaseAsync();
        await using (var context = database.CreateContext())
        {
            (await context.ParkingSpaces.SingleAsync(x => x.SpaceNumber == "A1")).Status = ParkingSpaceStatus.Occupied;
            await context.SaveChangesAsync();
        }

        Assert.Equal(2, await new AvailabilityService(database, TimeProvider.System).CountFreeSpacesAsync(1, Ten, Noon, VehicleType.Car));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CountFreeSpaces_InactiveLotOrLevel_ReturnsZero(bool lot)
    {
        await using var database = await CreateDatabaseAsync();
        await using (var context = database.CreateContext())
        {
            if (lot) (await context.ParkingLots.SingleAsync(x => x.Id == 1)).IsActive = false;
            else (await context.ParkingLevels.SingleAsync(x => x.ParkingLotId == 1)).IsActive = false;
            await context.SaveChangesAsync();
        }

        Assert.Equal(0, await new AvailabilityService(database, TimeProvider.System).CountFreeSpacesAsync(1, Ten, Noon, VehicleType.Car));
    }

    // FR-11
    [Fact]
    public async Task GetMap_CarPark_ShowsTheStateOfEverySpace()
    {
        await using var database = await CreateDatabaseAsync();
        await ReserveAsync(database, "A1", ReservationStatus.Confirmed);
        var service = new AvailabilityService(database, TimeProvider.System);

        var map = await service.GetMapAsync(1, Ten, Noon, VehicleType.Car);

        Assert.Equal("A1:Taken,A2:Free,D1:NotCompatible,E1:NotCompatible,M1:NotCompatible",
            string.Join(",", map.Spaces.Select(x => $"{x.SpaceNumber}:{x.State}")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetMapAsync(1, Ten, Ten.AddHours(12), VehicleType.Car));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.GetMapAsync(99, Ten, Noon, VehicleType.Car));
    }

    // BR-07: the driver sees the price of the space they pick.
    [Fact]
    public async Task GetMap_Prices_FollowTheSpaceType()
    {
        await using var database = await CreateDatabaseAsync();
        var service = new AvailabilityService(database, TimeProvider.System);
        Assert.Null((await service.GetMapAsync(1, Ten, Noon, VehicleType.Electric)).EstimatedPriceXaf);

        await using var context = database.CreateContext();
        context.PricingRules.AddRange(
            new PricingRule { ParkingLotId = 1, HourlyRate = 500, EffectiveFrom = Ten.AddYears(-1) },
            new PricingRule
            {
                ParkingLotId = 1, SpaceType = ParkingSpaceType.ElectricVehicle, HourlyRate = 900, EffectiveFrom = Ten.AddYears(-1)
            });
        await context.SaveChangesAsync();
        var map = await service.GetMapAsync(1, Ten, Noon, VehicleType.Electric);

        Assert.Equal(1800, map.EstimatedPriceXaf);
        Assert.Equal(1800, map.Spaces.Single(x => x.SpaceNumber == "E1").PriceXaf);
        Assert.Equal(1000, map.Spaces.Single(x => x.SpaceNumber == "A1").PriceXaf);
    }

    // BR-02
    [Fact]
    public async Task FindFreeSpaces_ClosedOrUnknownCarPark_ReturnsNothing()
    {
        await using var database = await CreateDatabaseAsync();
        var service = new AvailabilityService(database, TimeProvider.System);

        Assert.Empty(await service.FindFreeSpacesAsync(1, Ten, Ten.AddHours(12), VehicleType.Car));
        Assert.Equal(0, await service.CountFreeSpacesAsync(1, Ten, Ten.AddHours(12), VehicleType.Car));
        Assert.Empty(await service.FindFreeSpacesAsync(99, Ten, Noon, VehicleType.Car));
    }

    [Fact]
    public async Task Database_ReservationEndingBeforeItStarts_IsRejected()
    {
        await using var database = await CreateDatabaseAsync();
        await Assert.ThrowsAsync<DbUpdateException>(
            () => ReserveAsync(database, "A1", ReservationStatus.Confirmed, endUtc: Ten.AddHours(-1)));
    }

    private static async Task ReserveAsync(
        TestDbContextFactory database, string spaceNumber, ReservationStatus status, DateTime? endUtc = null)
    {
        await using var context = database.CreateContext();
        context.Reservations.Add(new Reservation
        {
            Code = "TEST-1", UserId = "driver", VehicleId = 1, Status = status,
            ParkingSpace = await context.ParkingSpaces.SingleAsync(x => x.SpaceNumber == spaceNumber),
            StartUtc = Ten, EndUtc = endUtc ?? Noon, CreatedAtUtc = Ten.AddDays(-1)
        });
        await context.SaveChangesAsync();
    }

    private static async Task<TestDbContextFactory> CreateDatabaseAsync()
    {
        var database = await TestDbContextFactory.CreateAsync();
        await using var context = database.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        context.Vehicles.Add(new Vehicle { Id = 1, UserId = "driver", Plate = "LT123AB", Type = VehicleType.Car });
        context.ParkingSpaces.AddRange(Spaces(CarPark(1),
            ("A2", ParkingSpaceType.Standard), ("A1", ParkingSpaceType.Standard), ("M1", ParkingSpaceType.Motorcycle),
            ("E1", ParkingSpaceType.ElectricVehicle), ("D1", ParkingSpaceType.Accessible)));
        // A second car park proves that results never mix.
        context.ParkingSpaces.AddRange(Spaces(CarPark(2), ("B1", ParkingSpaceType.Standard)));
        await context.SaveChangesAsync();
        return database;
    }

    private static ParkingLevel CarPark(int id) => new()
    {
        Name = "Ground", LevelNumber = 0,
        ParkingLot = new ParkingLot
        {
            Id = id, Name = $"Car park {id}", City = "Yaounde", Address = "Centre",
            OpeningTime = new TimeOnly(8, 0), ClosingTime = new TimeOnly(22, 0)
        }
    };

    private static IEnumerable<ParkingSpace> Spaces(
        ParkingLevel level, params (string Number, ParkingSpaceType Type)[] spaces) =>
        spaces.Select(x => new ParkingSpace { ParkingLevel = level, SpaceNumber = x.Number, Type = x.Type });
}
