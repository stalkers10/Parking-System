using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IPaymentService
{
    // Amount and reservation reference must come from the reservation service.
    Task<PaymentItem> StartAsync(string userId, string reservationReference, int amountXaf, string phone, CancellationToken cancellationToken = default);
    Task<PaymentItem> RefreshAsync(string userId, Guid paymentId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PaymentItem>> ListAsync(string userId, CancellationToken cancellationToken = default);
    Task<PaymentItem?> GetAsync(string userId, Guid paymentId, CancellationToken cancellationToken = default);
}
