using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Extensions;
using Parking.Services.Interfaces;
using Parking.Services.Models;

namespace Parking.Services.Implementations;

public sealed class NotificationService(IDbContextFactory<ApplicationDbContext> factory, TimeProvider clock) : INotificationService
{
    public event Action? Changed;

    public async Task NotifyAsync(string userId, string message, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        if (message.Length > 1000) throw new ArgumentException("Message must be at most 1000 characters.", nameof(message));

        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        context.Notifications.Add(new Notification
        {
            UserId = userId,
            Message = message,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        });
        await context.SaveChangesAsync(cancellationToken);
        Changed?.Invoke();
    }

    public async Task<PagedResult<NotificationItem>> ListAsync(string userId, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        return await context.Notifications.AsNoTracking().Where(x => x.UserId == userId && (x.AvailableAtUtc == null || x.AvailableAtUtc <= now))
            .OrderByDescending(x => x.AvailableAtUtc ?? x.CreatedAtUtc).ThenByDescending(x => x.Id)
            .Select(x => new NotificationItem(x.Id, x.Message, x.AvailableAtUtc ?? x.CreatedAtUtc, x.ReadAtUtc))
            .ToPagedResultAsync(pageNumber, pageSize, cancellationToken);
    }

    public async Task<int> UnreadCountAsync(string userId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        return await context.Notifications.CountAsync(x => x.UserId == userId && x.ReadAtUtc == null
            && (x.AvailableAtUtc == null || x.AvailableAtUtc <= now), cancellationToken);
    }

    public async Task ScheduleReservationEndAsync(string userId, string reservationReference, DateTime endUtc,
        int minutesBefore = 15, CancellationToken cancellationToken = default)
    {
        if (endUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("End must be UTC.", nameof(endUtc));
        ArgumentOutOfRangeException.ThrowIfNegative(minutesBefore);
        var due = endUtc.AddMinutes(-minutesBefore);
        if (endUtc <= clock.GetUtcNow().UtcDateTime) return;
        await UpsertAsync(userId, reservationReference, "end", $"Your reservation {reservationReference} is approaching its end.",
            due, cancellationToken);
    }

    public async Task CancelReservationReminderAsync(string userId, string reservationReference, CancellationToken cancellationToken = default)
    {
        var key = MakeKey(reservationReference, "end");
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        await context.Notifications.Where(x => x.UserId == userId && x.DeduplicationKey == key && x.AvailableAtUtc > now)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public Task NotifyOverstayAsync(string userId, string reservationReference, CancellationToken cancellationToken = default) =>
        UpsertAsync(userId, reservationReference, "overstay",
            $"Reservation {reservationReference} has exceeded its reserved end time.", clock.GetUtcNow().UtcDateTime, cancellationToken);

    private async Task UpsertAsync(string userId, string reference, string type, string message, DateTime due,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var key = MakeKey(reference, type);
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var existing = await context.Notifications.SingleOrDefaultAsync(
            x => x.UserId == userId && x.DeduplicationKey == key, cancellationToken);
        if (existing is null)
        {
            context.Notifications.Add(new Notification
            {
                UserId = userId, DeduplicationKey = key, Message = message,
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime, AvailableAtUtc = due
            });
        }
        else
        {
            if (type != "end" || existing.ReadAtUtc is not null || existing.AvailableAtUtc <= clock.GetUtcNow().UtcDateTime) return;
            existing.AvailableAtUtc = due;
        }
        await context.SaveChangesAsync(cancellationToken);
        Changed?.Invoke();
    }

    private static string MakeKey(string reference, string type)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        if (reference.Length > 100) throw new ArgumentException("Reservation reference is too long.", nameof(reference));
        return $"reservation:{reference}:{type}";
    }

    public async Task MarkAllReadAsync(string userId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        await context.Notifications
            .Where(x => x.UserId == userId && x.ReadAtUtc == null && (x.AvailableAtUtc == null || x.AvailableAtUtc <= now))
            .ExecuteUpdateAsync(x => x.SetProperty(n => n.ReadAtUtc, now), cancellationToken);
        Changed?.Invoke();
    }

    public async Task MarkReadAsync(string userId, int notificationId, CancellationToken cancellationToken = default)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        var notification = await context.Notifications.FirstOrDefaultAsync(
            x => x.Id == notificationId && x.UserId == userId && (x.AvailableAtUtc == null || x.AvailableAtUtc <= now), cancellationToken);
        if (notification is null || notification.ReadAtUtc is not null) return;
        notification.ReadAtUtc = clock.GetUtcNow().UtcDateTime;
        await context.SaveChangesAsync(cancellationToken);
        Changed?.Invoke();
    }
}
