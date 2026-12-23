using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IRefundService
{
    // Called by the reservation service after it accepts a cancellation.
    Task<RefundItem> RequestAsync(string userId, Guid paymentId, DateTime reservationStartUtc, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RefundItem>> ListForAdminAsync(string adminUserId, CancellationToken cancellationToken = default);
    Task ApproveAsync(string adminUserId, Guid refundId, CancellationToken cancellationToken = default);
    Task RejectAsync(string adminUserId, Guid refundId, CancellationToken cancellationToken = default);
    Task RefreshAsync(Guid refundId, CancellationToken cancellationToken = default);
}
