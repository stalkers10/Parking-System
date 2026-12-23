namespace Parking.Services.Models;

public sealed record NotificationItem(int Id, string Message, DateTime CreatedAtUtc, DateTime? ReadAtUtc);
