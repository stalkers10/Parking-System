using Parking.Services.Models;

namespace Parking.Services.Interfaces;

// Methods throw BusinessRuleException when a rule (BR-01 to BR-06, BR-09, BR-10) refuses the request.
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
    // BR-09: what the driver gets back when cancelling now. Zero while the reservation is not paid.
    Task<int> GetCancellationRefundAsync(string userId, string code, CancellationToken cancellationToken = default);
    // Refused when the refund is no longer the expected amount, so that the driver always agrees to the real one.
    Task<ReservationItem> CancelAsync(string userId, string code, int expectedRefundXaf, CancellationToken cancellationToken = default);
    // BR-10: keeps the added time for ReservationRules.PaymentHold. Call PayExtensionAsync next, except when the time already
    // paid covers it: then the stay is longer at once and the result has no Extension.
    Task<ReservationItem> ExtendAsync(string userId, string code, DateTime newEndUtc, CancellationToken cancellationToken = default);
    Task<ReservationItem> PayExtensionAsync(string userId, string code, string phone, CancellationToken cancellationToken = default);
    // For the background worker: handles paid reservations and extensions, expires unpaid ones whose hold is over,
    // and expires reservations whose driver did not come (BR-06).
    Task SettleAllAsync(CancellationToken cancellationToken = default);
}
