using Parking.Data.Entities;
using Parking.Services.Implementations;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

public sealed class VehicleTests
{
    [Fact]
    public async Task Add_NormalizesPlate_AndRejectsDuplicatesAcrossDrivers()
    {
        await using var database = await CreateDatabaseAsync();
        var service = new VehicleService(database);
        await service.AddAsync("one", " lt 123-ab ", VehicleType.Electric);

        var saved = Assert.Single(await service.ListAsync("one"));
        Assert.Equal("LT123AB", saved.Plate);
        Assert.Equal(VehicleType.Electric, saved.Type);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AddAsync("two", "LT123AB", VehicleType.Car));

        await service.AddAsync("one", "CE999ZZ", VehicleType.Car);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.UpdateAsync("one", saved.Id, "CE 999 ZZ", VehicleType.Car));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" - ")]
    [InlineData("LT#123")]
    [InlineData("ABCDEFGH12345678")]
    public async Task Add_InvalidPlate_IsRejected(string plate)
    {
        await using var database = await CreateDatabaseAsync();
        await Assert.ThrowsAsync<ArgumentException>(
            () => new VehicleService(database).AddAsync("one", plate, VehicleType.Car));
    }

    [Fact]
    public async Task UpdateAndDelete_OnlyWorkForTheOwner()
    {
        await using var database = await CreateDatabaseAsync();
        var service = new VehicleService(database);
        await service.AddAsync("one", "LT123AB", VehicleType.Car);
        var id = (await service.ListAsync("one"))[0].Id;

        Assert.Empty(await service.ListAsync("two"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.UpdateAsync("two", id, "XX1", VehicleType.Car));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.DeleteAsync("two", id));

        await service.UpdateAsync("one", id, "LT123AB", VehicleType.Motorbike);
        Assert.Equal(VehicleType.Motorbike, Assert.Single(await service.ListAsync("one")).Type);
        await service.DeleteAsync("one", id);
        Assert.Empty(await service.ListAsync("one"));
    }

    [Fact]
    public async Task Delete_VehicleWithReservations_ExplainsWhy()
    {
        await using var database = await CreateDatabaseAsync();
        var service = new VehicleService(database);
        await service.AddAsync("one", "LT123AB", VehicleType.Car);
        var id = (await service.ListAsync("one"))[0].Id;
        await using var context = database.CreateContext();
        context.Reservations.Add(new Reservation
        {
            Code = "TEST-1", UserId = "one", VehicleId = id, StartUtc = DateTime.UtcNow, EndUtc = DateTime.UtcNow.AddHours(1),
            ParkingSpace = new ParkingSpace
            {
                SpaceNumber = "A1", ParkingLevel = new ParkingLevel { Name = "Ground", ParkingLot = new ParkingLot { Name = "Alpha" } }
            }
        });
        await context.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.DeleteAsync("one", id));
        Assert.Contains("has reservations", error.Message);
        Assert.Single(await service.ListAsync("one"));
    }

    private static async Task<TestDbContextFactory> CreateDatabaseAsync()
    {
        var database = await TestDbContextFactory.CreateAsync();
        await using var context = database.CreateContext();
        context.Users.AddRange(new ApplicationUser { Id = "one" }, new ApplicationUser { Id = "two" });
        await context.SaveChangesAsync();
        return database;
    }
}
