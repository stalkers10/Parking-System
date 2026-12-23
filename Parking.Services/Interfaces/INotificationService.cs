using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface INotificationService
{
    event Action? Changed;
    Task NotifyAsync(string userId, string message, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<NotificationItem>> ListAsync(string userId, CancellationToken cancellationToken = default);
    Task<int> UnreadCountAsync(string userId, CancellationToken cancellationToken = default);
    Task ScheduleReservationEndAsync(string userId, string reservationReference, DateTime endUtc,
        int minutesBefore = 15, CancellationToken cancellationToken = default);
    Task CancelReservationReminderAsync(string userId, string reservationReference, CancellationToken cancellationToken = default);
    Task NotifyOverstayAsync(string userId, string reservationReference, CancellationToken cancellationToken = default);
    Task MarkReadAsync(string userId, int notificationId, CancellationToken cancellationToken = default);
}
