using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IAccessService
{
    // Accepts a reservation code or a licence plate. Throws BusinessRuleException with the reason when the entry is refused.
    Task<EntryItem> ValidateEntryAsync(string codeOrPlate, CancellationToken cancellationToken = default);
    // Completes the exit, or returns the overstay fee that is still to be paid. Call it again to check the payment.
    Task<ExitItem> ValidateExitAsync(string codeOrPlate, CancellationToken cancellationToken = default);
    // Asks the driver's phone for the fee that ValidateExitAsync returned.
    Task<ExitItem> PayExitFeeAsync(string code, string phone, CancellationToken cancellationToken = default);
    // Confirmed reservations that can still be used today, first arrival first.
    Task<PagedResult<AccessItem>> ListArrivalsAsync(string? search, int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    // First planned departure first, so that late vehicles are on top.
    Task<PagedResult<AccessItem>> ListInsideAsync(string? search, int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    // Paid reservations that start today.
    Task<int> CountReservationsTodayAsync(CancellationToken cancellationToken = default);
}
