using Parking.Services.Models;

namespace Parking.Services.Interfaces;

public interface IUserAdministrationService
{
    Task<PagedResult<UserAdminItem>> ListAsync(
        string adminUserId, string? search, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, int>> CountByRoleAsync(
        string adminUserId, CancellationToken cancellationToken = default);

    Task CreateStaffAsync(
        string adminUserId, CreateStaffRequest request,
        CancellationToken cancellationToken = default);

    Task SetRoleAsync(
        string adminUserId, string userId, string role,
        CancellationToken cancellationToken = default);

    Task SetLockedAsync(
        string adminUserId, string userId, bool locked,
        CancellationToken cancellationToken = default);

    Task ResetPasswordAsync(
        string adminUserId, string userId, string newPassword,
        CancellationToken cancellationToken = default);
}
