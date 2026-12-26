using Parking.Services.Models;

namespace Parking.Services.Interfaces;

// Methods throw BusinessRuleException when a rule (BR-01 to BR-05) refuses the request.
public interface IReservationService
{
    // Holds a space for ReservationRules.PaymentHold. Call PayAsync next.
    Task<ReservationItem> CreateAsync(string userId, CreateReservationRequest request, CancellationToken cancellationToken = default);
    // Can be called again after a failed payment while the hold lasts.
    Task<ReservationItem> PayAsync(string userId, string code, string phone, CancellationToken cancellationToken = default);
    // Asks the payment provider for news, then confirms the reservation if it is paid.
    Task<ReservationItem> RefreshAsync(string userId, string code, CancellationToken cancellationToken = default);
    Task<ReservationItem?> GetAsync(string userId, string code, CancellationToken cancellationToken = default);
    Task<PagedResult<ReservationItem>> ListAsync(string userId, ReservationListRequest request, CancellationToken cancellationToken = default);
    // Holds that are still running, so the driver can come back and pay.
    Task<IReadOnlyList<ReservationItem>> ListAwaitingPaymentAsync(string userId, CancellationToken cancellationToken = default);
    // For the background worker: handles paid reservations and expires unpaid ones whose hold is over.
    Task SettleAllAsync(CancellationToken cancellationToken = default);
}
