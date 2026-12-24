using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IPaymentService
{
    // Amount and reservation reference must come from the reservation service.
    Task<PaymentItem> StartAsync(string userId, string reservationReference, int amountXaf, string phone, CancellationToken cancellationToken = default);
    Task<PaymentItem> RefreshAsync(string userId, Guid paymentId, CancellationToken cancellationToken = default);
    Task<PagedResult<PaymentItem>> ListAsync(string userId, int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    Task<PaymentItem?> GetAsync(string userId, Guid paymentId, CancellationToken cancellationToken = default);
    // Sends payments whose CamPay call was cut off to manual review.
    Task FlagInterruptedAsync(CancellationToken cancellationToken = default);
    Task<PagedResult<PaymentReviewItem>> ListForReviewAsync(string adminUserId, int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    Task ResolveAsync(string adminUserId, Guid paymentId, bool paid, CancellationToken cancellationToken = default);
}
