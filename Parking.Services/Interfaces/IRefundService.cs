using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IRefundService
{
    // Called by the reservation service after it accepts a cancellation.
    Task<RefundItem> RequestAsync(string userId, Guid paymentId, DateTime reservationStartUtc, CancellationToken cancellationToken = default);
    Task<PagedResult<RefundItem>> ListForAdminAsync(string adminUserId, int pageNumber, int pageSize, bool needsActionOnly = false, CancellationToken cancellationToken = default);
    Task ApproveAsync(string adminUserId, Guid refundId, CancellationToken cancellationToken = default);
    Task RejectAsync(string adminUserId, Guid refundId, CancellationToken cancellationToken = default);
    Task RefreshAsync(Guid refundId, CancellationToken cancellationToken = default);
    // Sends refunds whose CamPay call was cut off to manual review.
    Task FlagInterruptedAsync(CancellationToken cancellationToken = default);
    Task ResolveAsync(string adminUserId, Guid refundId, bool paid, CancellationToken cancellationToken = default);
}
