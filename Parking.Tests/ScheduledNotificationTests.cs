using Parking.Data.Entities;
using Parking.Services.Implementations;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

public class ScheduledNotificationTests
{
    private sealed class MutableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task ScheduleReservationEndAsync_DueTime_ShowsOnce()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        await context.SaveChangesAsync();
        var clock = new MutableClock();
        var service = new NotificationService(factory, clock);
        var end = clock.Now.UtcDateTime.AddHours(1);

        await service.ScheduleReservationEndAsync("driver", "booking-1", end);
        await service.ScheduleReservationEndAsync("driver", "booking-1", end);
        Assert.Equal(0, await service.UnreadCountAsync("driver"));
        Assert.Empty((await service.ListAsync("driver", 1, 20)).Items);

        clock.Now = clock.Now.AddMinutes(45);
        Assert.Equal(1, await service.UnreadCountAsync("driver"));
        Assert.Single((await service.ListAsync("driver", 1, 20)).Items);

        await service.NotifyOverstayAsync("driver", "booking-1");
        await service.NotifyOverstayAsync("driver", "booking-1");
        Assert.Equal(2, await service.UnreadCountAsync("driver"));
    }

    [Fact]
    public async Task CancelReservationReminderAsync_FutureReminder_RemovesIt()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "driver", UserName = "driver" });
        await context.SaveChangesAsync();
        var clock = new MutableClock();
        var service = new NotificationService(factory, clock);
        await service.ScheduleReservationEndAsync("driver", "booking-1", clock.Now.UtcDateTime.AddHours(1));

        await service.CancelReservationReminderAsync("driver", "booking-1");
        clock.Now = clock.Now.AddHours(1);
        Assert.Empty((await service.ListAsync("driver", 1, 20)).Items);
    }
}
