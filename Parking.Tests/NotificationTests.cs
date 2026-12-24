using Parking.Data.Entities;
using Parking.Services.Implementations;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

public class NotificationTests
{
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
    }

    [Fact]
    public async Task NotifyAsync_ValidUser_CreatesUnreadNotification()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "user1", UserName = "user1" });
        await context.SaveChangesAsync();
        var service = new NotificationService(factory, new FixedClock());

        await service.NotifyAsync("user1", "Reservation confirmed.");

        Assert.Equal(1, await service.UnreadCountAsync("user1"));
        var item = Assert.Single((await service.ListAsync("user1", 1, 20)).Items);
        Assert.Equal("Reservation confirmed.", item.Message);
        Assert.Equal(new FixedClock().GetUtcNow().UtcDateTime, item.CreatedAtUtc);
        Assert.Null(item.ReadAtUtc);
    }

    [Fact]
    public async Task MarkReadAsync_OtherUser_DoesNotChangeNotification()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "user1", UserName = "user1" });
        await context.SaveChangesAsync();
        var service = new NotificationService(factory, new FixedClock());
        await service.NotifyAsync("user1", "Hello");
        var item = Assert.Single((await service.ListAsync("user1", 1, 20)).Items);

        await service.MarkReadAsync("user2", item.Id);

        Assert.Equal(1, await service.UnreadCountAsync("user1"));
        Assert.Empty((await service.ListAsync("user2", 1, 20)).Items);
    }

    [Fact]
    public async Task MarkReadAsync_Owner_UpdatesUnreadCount()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.Add(new ApplicationUser { Id = "user1", UserName = "user1" });
        await context.SaveChangesAsync();
        var service = new NotificationService(factory, new FixedClock());
        await service.NotifyAsync("user1", "Hello");
        var item = Assert.Single((await service.ListAsync("user1", 1, 20)).Items);

        await service.MarkReadAsync("user1", item.Id);

        Assert.Equal(0, await service.UnreadCountAsync("user1"));
        Assert.NotNull(Assert.Single((await service.ListAsync("user1", 1, 20)).Items).ReadAtUtc);
    }
    [Fact]
    public async Task MarkAllReadAsync_OnlyClearsVisibleItemsOfThatUser()
    {
        await using var factory = await TestDbContextFactory.CreateAsync();
        await using var context = factory.CreateContext();
        context.Users.AddRange(new ApplicationUser { Id = "user1", UserName = "user1" }, new ApplicationUser { Id = "user2", UserName = "user2" });
        await context.SaveChangesAsync();
        var clock = new FixedClock();
        var service = new NotificationService(factory, clock);
        await service.NotifyAsync("user1", "One");
        await service.NotifyAsync("user1", "Two");
        await service.NotifyAsync("user2", "Other");
        await service.ScheduleReservationEndAsync("user1", "booking-1", clock.GetUtcNow().UtcDateTime.AddHours(2));

        await service.MarkAllReadAsync("user1");

        Assert.Equal(0, await service.UnreadCountAsync("user1"));
        Assert.Equal(1, await service.UnreadCountAsync("user2"));
        Assert.Null(factory.CreateContext().Notifications.Single(x => x.DeduplicationKey != null).ReadAtUtc);
    }
}
