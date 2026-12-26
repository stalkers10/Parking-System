using Parking.Data.Entities;
using Parking.Services.Exceptions;
using Parking.Services.Extensions;
using Parking.Services.Implementations;
using Parking.Services.Models;
using Parking.Services.Rules;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

// Car parks in Yaounde: Alpha (2 car spaces, 08:00 to 22:00), Beta (3 car spaces, always open),
// Gamma (motorbikes only, 08:00 to 22:00), Hidden (inactive). In Douala: Delta (1 car space, overnight).
public sealed class ParkingSearchTests
{
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private static readonly DateTime Now = new(2027, 1, 4, 9, 0, 30, DateTimeKind.Utc);
    private static readonly DateTime Ten = new(2027, 1, 4, 10, 0, 0, DateTimeKind.Utc);
    private static readonly ParkingSearchRequest Request = new("Yaounde", Ten, Ten.AddHours(2), VehicleType.Car);

    [Fact]
    public async Task ListCities_ActiveCarParks_ReturnsEachCityOnce()
    {
        await using var database = await CreateDatabaseAsync();
        Assert.Equal(["Douala", "Yaounde"], await Service(database).ListCitiesAsync());
    }

    // FR-09, FR-10
    [Fact]
    public async Task Search_CityAndSlot_ReturnsActiveCarParksWithFreeSpaces()
    {
        await using var database = await CreateDatabaseAsync();
        await ReserveAsync(database, "A1");

        var result = await Service(database).SearchAsync(Request);

        Assert.Equal("Beta:3,Alpha:1,Gamma:0", Describe(result));
    }

    [Theory]
    [InlineData(VehicleType.Motorbike, "Gamma:1,Alpha:0,Beta:0")]
    [InlineData(VehicleType.Electric, "Beta:3,Alpha:2,Gamma:0")]
    public async Task Search_VehicleType_CountsOnlyCompatibleSpaces(VehicleType vehicle, string expected)
    {
        await using var database = await CreateDatabaseAsync();
        Assert.Equal(expected, Describe(await Service(database).SearchAsync(Request with { VehicleType = vehicle })));
    }

    // The search and the booking check must never disagree.
    [Fact]
    public async Task Search_FreeSpaces_MatchesCountFreeSpaces()
    {
        await using var database = await CreateDatabaseAsync();
        await ReserveAsync(database, "B2");
        var service = Service(database);

        foreach (var item in (await service.SearchAsync(Request)).Items)
            Assert.Equal(item.FreeSpaces, await service.CountFreeSpacesAsync(
                item.Id, Request.StartUtc, Request.EndUtc, Request.VehicleType));
    }

    // BR-02
    [Fact]
    public async Task Search_SlotOutsideOpeningHours_LeavesClosedCarParksOut()
    {
        await using var database = await CreateDatabaseAsync();
        Assert.Equal("Beta:3", Describe(await Service(database).SearchAsync(
            Request with { StartUtc = Ten, EndUtc = Ten.AddHours(14) })));
    }

    [Fact]
    public async Task Search_FiltersAndSort_AreApplied()
    {
        await using var database = await CreateDatabaseAsync();
        var service = Service(database);

        Assert.Equal("Alpha:2,Beta:3,Gamma:0",
            Describe(await service.SearchAsync(Request with { Sort = ParkingSearchSort.Name })));
        Assert.Equal("Beta:3,Alpha:2", Describe(await service.SearchAsync(Request with { OnlyWithFreeSpaces = true })));
        Assert.Equal("Alpha:2", Describe(await service.SearchAsync(Request with { Text = " Alp " })));
        Assert.Equal("Gamma:0", Describe(await service.SearchAsync(Request with { Text = "Gamma street" })));
        Assert.Empty((await service.SearchAsync(Request with { Text = "%" })).Items);
    }

    [Fact]
    public async Task Search_SecondPage_ReturnsTheRest()
    {
        await using var database = await CreateDatabaseAsync();
        var result = await Service(database).SearchAsync(Request with { PageNumber = 2, PageSize = 2 });

        Assert.Equal("Gamma:0", Describe(result));
        Assert.Equal(3, result.TotalCount);
    }

    [Theory]
    [InlineData(0, 0)]    // ends when it starts
    [InlineData(2, 1)]    // ends before it starts
    [InlineData(-2, 2)]   // starts in the past (BR-05)
    public async Task Search_InvalidSlot_Throws(int startOffset, int endOffset)
    {
        await using var database = await CreateDatabaseAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => Service(database).SearchAsync(
            Request with { StartUtc = Ten.AddHours(startOffset), EndUtc = Ten.AddHours(endOffset) }));
    }

    [Fact]
    public void EnsureValidSlot_CurrentMinute_IsNotInThePast()
    {
        ReservationRules.EnsureValidSlot(Now.AddSeconds(-30), Ten, Now);
        Assert.Throws<BusinessRuleException>(
            () => ReservationRules.EnsureValidSlot(Now.AddSeconds(-31), Ten, Now));
    }

    // BR-02 is written twice, once for C# and once for SQL: both must agree on every half hour.
    [Theory]
    [InlineData(8, 22, false)]
    [InlineData(18, 6, false)]
    [InlineData(8, 8, false)]
    [InlineData(0, 0, false)]
    [InlineData(8, 22, true)]
    public void IsOpenDuring_AnySlot_AgreesWithIsWithinOpeningHours(int opens, int closes, bool always)
    {
        var lot = new ParkingLot { OpeningTime = new(opens, 0), ClosingTime = new(closes, 0), IsOpen24Hours = always };
        for (var from = 0; from < 48; from++)
        for (var length = 1; length <= 100; length++)
        {
            var start = Ten.Date.AddMinutes(30 * from);
            var end = start.AddMinutes(30 * length);
            Assert.True(ReservationRules.IsWithinOpeningHours(start, end, lot.OpeningTime, lot.ClosingTime, always)
                == ReservationRules.IsOpenDuring(start, end).Compile()(lot), $"{start:u} to {end:u}");
        }
    }

    // FR-10
    [Theory]
    [InlineData(60, 500)]
    [InlineData(61, 1000)]
    [InlineData(120, 1000)]
    public async Task Search_PriceEstimate_ChargesEachStartedHour(int minutes, long expected)
    {
        await using var database = await CreateDatabaseAsync();
        var result = await Service(database).SearchAsync(Request with { EndUtc = Ten.AddMinutes(minutes) });
        Assert.All(result.Items, x => Assert.Equal(expected, x.EstimatedPriceXaf));
    }

    // An electric car gets a charging space while one is free, then a standard space, each at its own price.
    [Fact]
    public async Task Search_PriceEstimate_FollowsTheSpaceTypeThatWouldBeAssigned()
    {
        await using var database = await CreateDatabaseAsync();
        await using var context = database.CreateContext();
        var alpha = context.ParkingLots.Single(x => x.Name == "Alpha");
        context.PricingRules.Add(new PricingRule
        {
            ParkingLot = alpha, SpaceType = ParkingSpaceType.ElectricVehicle, HourlyRate = 900, EffectiveFrom = Now.AddYears(-1)
        });
        context.ParkingSpaces.Add(new ParkingSpace
        {
            ParkingLevel = context.ParkingLevels.Single(x => x.ParkingLot == alpha), SpaceNumber = "E1",
            Type = ParkingSpaceType.ElectricVehicle
        });
        await context.SaveChangesAsync();
        var request = Request with { VehicleType = VehicleType.Electric, Text = "Alpha" };

        Assert.Equal(1800, (await Service(database).SearchAsync(request)).Items.Single().EstimatedPriceXaf);
        await ReserveAsync(database, "E1");
        Assert.Equal(1000, (await Service(database).SearchAsync(request)).Items.Single().EstimatedPriceXaf);

        context.PricingRules.RemoveRange(context.PricingRules);
        await context.SaveChangesAsync();
        Assert.Null((await Service(database).SearchAsync(request)).Items.Single().EstimatedPriceXaf);
    }

    [Fact]
    public void FromCameroonToUtc_LocalTime_IsOneHourEarlierInUtc()
    {
        var utc = new DateTime(2027, 1, 4, 11, 0, 0).FromCameroonToUtc();
        Assert.Equal(Ten, utc);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
    }

    private static AvailabilityService Service(TestDbContextFactory database) => new(database, new FixedClock());

    private static string Describe(PagedResult<ParkingSearchItem> result) =>
        string.Join(",", result.Items.Select(x => $"{x.Name}:{x.FreeSpaces}"));

    private static async Task ReserveAsync(TestDbContextFactory database, string spaceNumber)
    {
        await using var context = database.CreateContext();
        context.Reservations.Add(new Reservation
        {
            Code = "TEST-1", UserId = "driver", VehicleId = 1, Status = ReservationStatus.Confirmed,
            ParkingSpaceId = context.ParkingSpaces.Single(x => x.SpaceNumber == spaceNumber).Id,
            StartUtc = Ten, EndUtc = Ten.AddHours(1), CreatedAtUtc = Now
        });
        await context.SaveChangesAsync();
    }

    private static async Task<TestDbContextFactory> CreateDatabaseAsync()
    {
        var database = await TestDbContextFactory.CreateAsync();
        await using var context = database.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        context.Vehicles.Add(new Vehicle { Id = 1, UserId = "driver", Plate = "LT123AB", Type = VehicleType.Car });
        Add("Alpha", "Yaounde", ParkingSpaceType.Standard, "A1", "A2");
        Add("Beta", "Yaounde", ParkingSpaceType.Standard, "B1", "B2", "B3").IsOpen24Hours = true;
        Add("Gamma", "Yaounde", ParkingSpaceType.Motorcycle, "G1");
        Add("Hidden", "Bafoussam", ParkingSpaceType.Standard, "H1").IsActive = false;
        var delta = Add("Delta", "Douala", ParkingSpaceType.Standard, "D1");
        (delta.OpeningTime, delta.ClosingTime) = (new(18, 0), new(6, 0));
        await context.SaveChangesAsync();
        return database;

        ParkingLot Add(string name, string city, ParkingSpaceType type, params string[] numbers)
        {
            var lot = new ParkingLot
            {
                Name = name, City = city, Address = $"{name} street", OpeningTime = new(8, 0), ClosingTime = new(22, 0)
            };
            var level = new ParkingLevel { ParkingLot = lot, Name = "Ground" };
            context.PricingRules.Add(new PricingRule { ParkingLot = lot, HourlyRate = 500, EffectiveFrom = Now.AddYears(-1) });
            context.ParkingSpaces.AddRange(numbers.Select(
                x => new ParkingSpace { ParkingLevel = level, SpaceNumber = x, Type = type }));
            return lot;
        }
    }
}
