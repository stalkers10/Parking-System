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

// BR-01: simultaneous bookings, on SQL Server with one connection per driver as in the real application.
[Collection(SqlServerCollection.Name)]
public sealed class ConcurrentBookingTests
{
    // A race can go well by luck, so each one is repeated.
    private const int Rounds = 10;
    private static readonly DateTime Start = DateTime.UtcNow.Date.AddDays(1).AddHours(10);

    [SqlServerFact]
    public async Task Create_TwoDriversForTheLastSpaceAtTheSameTime_OnlyOneSucceeds()
    {
        await using var database = await CreateAsync(drivers: 2, spaces: 1);
        for (var round = 0; round < Rounds; round++)
        {
            var results = await BookTogetherAsync(database, drivers: 2);

            Assert.Single(results, x => x.Item is not null);
            Assert.Contains("No space is free", Assert.Single(results, x => x.Item is null).Refusal);
            await using var context = database.CreateDbContext();
            Assert.Equal(1, await context.Reservations.CountAsync());
            await context.Reservations.ExecuteDeleteAsync();
        }
    }

    [SqlServerFact]
    public async Task Create_TwentyDriversForFiveSpacesAtTheSameTime_EachSpaceIsBookedOnce()
    {
        await using var database = await CreateAsync(drivers: 20, spaces: 5);
        for (var round = 0; round < Rounds; round++)
        {
            var booked = (await BookTogetherAsync(database, drivers: 20)).Where(x => x.Item is not null).ToList();

            Assert.Equal(5, booked.Count);
            Assert.Equal(5, booked.Select(x => x.Item!.SpaceNumber).Distinct().Count());
            await using var context = database.CreateDbContext();
            await context.Reservations.ExecuteDeleteAsync();
        }
    }

    // Any error other than a broken business rule fails the test.
    private static async Task<(ReservationItem? Item, string Refusal)[]> BookTogetherAsync(SqlServerTestDatabase database, int drivers)
    {
        await using var context = database.CreateDbContext();
        var lotId = await context.ParkingLots.Select(x => x.Id).SingleAsync();
        var vehicles = await context.Vehicles.Select(x => new { x.Id, x.UserId }).ToListAsync();
        Assert.Equal(drivers, vehicles.Count);

        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bookings = vehicles.Select(async vehicle =>
        {
            var service = CreateService(database);
            await go.Task;
            try
            {
                return ((ReservationItem?)await service.CreateAsync(vehicle.UserId,
                    new CreateReservationRequest(vehicle.Id, lotId, Start, Start.AddHours(2))), "");
            }
            catch (BusinessRuleException ex)
            {
                return (null, ex.Message);
            }
        }).ToList();
        go.SetResult();
        return await Task.WhenAll(bookings);
    }

    private static ReservationService CreateService(SqlServerTestDatabase database)
    {
        var clock = TimeProvider.System;
        var camPay = new SimulatedCamPayClient();
        var policy = new RefundPolicy();
        return new ReservationService(database, new PaymentService(database, camPay, clock),
            new RefundService(database, camPay, clock, policy), new NotificationService(database, clock), policy,
            new ParkingOptions(), clock, NullLogger<ReservationService>.Instance);
    }

    private static async Task<SqlServerTestDatabase> CreateAsync(int drivers, int spaces)
    {
        var database = await SqlServerTestDatabase.CreateAsync();
        await using var context = database.CreateDbContext();
        var level = new ParkingLevel
        {
            Name = "Ground", ParkingLot = new ParkingLot { Name = "Alpha", City = "Yaounde", Address = "Centre", IsOpen24Hours = true }
        };
        context.PricingRules.Add(new PricingRule
        {
            ParkingLot = level.ParkingLot, HourlyRate = 500, EffectiveFrom = Start.AddYears(-1)
        });
        for (var i = 1; i <= spaces; i++)
            context.ParkingSpaces.Add(new ParkingSpace { ParkingLevel = level, SpaceNumber = $"A{i}" });
        for (var i = 1; i <= drivers; i++)
        {
            context.Users.Add(new ApplicationUser { Id = $"driver{i}", UserName = $"driver{i}" });
            context.Vehicles.Add(new Vehicle { UserId = $"driver{i}", Plate = $"LT{i:000}", Type = VehicleType.Car });
        }
        await context.SaveChangesAsync();
        return database;
    }
}
