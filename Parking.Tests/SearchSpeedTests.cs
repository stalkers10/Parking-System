using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Parking.Data.Entities;
using Parking.Services.Implementations;
using Parking.Services.Models;
using Parking.Tests.Infrastructure;
using Xunit.Abstractions;

namespace Parking.Tests;

// SRS, Performance: search and availability respond in under 2 seconds.
// The data here is much larger than the demo data: 40 car parks, 2,400 spaces and 21,600 reservations.
[Collection(SqlServerCollection.Name)]
public sealed class SearchSpeedTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);
    private static readonly DateTime Start = DateTime.UtcNow.Date.AddDays(1).AddHours(9);

    [SqlServerFact]
    public async Task Search_WithManyReservations_AnswersInUnderTwoSeconds()
    {
        await using var database = await SqlServerTestDatabase.CreateAsync();
        await FillAsync(database);
        var service = new AvailabilityService(database, TimeProvider.System);

        // The first search is the slowest: nothing is prepared or cached yet. It counts too.
        for (var i = 0; i < 10; i++)
        {
            var start = Start.AddHours(i);
            var request = new ParkingSearchRequest(i % 2 == 0 ? "Yaounde" : "Douala", start, start.AddHours(3), VehicleType.Car);
            var watch = Stopwatch.StartNew();
            var found = await service.SearchAsync(request);
            Check("search", watch.Elapsed);
            Assert.Equal(20, found.TotalCount);

            watch.Restart();
            await service.CountFreeSpacesAsync(found.Items[0].Id, start, start.AddHours(3), VehicleType.Car);
            Check("availability", watch.Elapsed);
        }
    }

    private void Check(string name, TimeSpan elapsed)
    {
        output.WriteLine($"{name}: {elapsed.TotalMilliseconds:N0} ms");
        Assert.True(elapsed < Limit, $"The {name} took {elapsed.TotalMilliseconds:N0} ms.");
    }

    private static async Task FillAsync(SqlServerTestDatabase database)
    {
        await using var context = database.CreateDbContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        var vehicle = new Vehicle { UserId = "driver", Plate = "LT001", Type = VehicleType.Car };
        context.Vehicles.Add(vehicle);
        var spaces = new List<ParkingSpace>();
        for (var lot = 0; lot < 40; lot++)
        {
            var parkingLot = new ParkingLot
            {
                Name = $"Car park {lot:00}", City = lot % 2 == 0 ? "Yaounde" : "Douala", Address = "Centre", IsOpen24Hours = true
            };
            context.PricingRules.Add(new PricingRule { ParkingLot = parkingLot, HourlyRate = 500, EffectiveFrom = Start.AddYears(-1) });
            for (var number = 0; number < 3; number++)
            {
                var level = new ParkingLevel { ParkingLot = parkingLot, Name = $"Level {number}", LevelNumber = number };
                for (var space = 1; space <= 20; space++)
                    spaces.Add(new ParkingSpace { ParkingLevel = level, SpaceNumber = $"{number}-{space:00}" });
            }
        }
        context.ParkingSpaces.AddRange(spaces);
        await context.SaveChangesAsync();

        // Eight past days on every space, then tomorrow on every space.
        context.ChangeTracker.AutoDetectChangesEnabled = false;
        var code = 0;
        foreach (var space in spaces)
        {
            for (var day = -8; day <= 0; day++)
            {
                var start = Start.AddDays(day);
                context.Reservations.Add(new Reservation
                {
                    Code = $"T{++code}", UserId = "driver", VehicleId = vehicle.Id, ParkingSpaceId = space.Id,
                    StartUtc = start, EndUtc = start.AddHours(3), CreatedAtUtc = start.AddDays(-1),
                    Status = day < 0 ? ReservationStatus.Completed : ReservationStatus.Confirmed
                });
            }
        }
        await context.SaveChangesAsync();
    }
}
