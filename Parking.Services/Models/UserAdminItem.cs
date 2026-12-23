namespace Parking.Services.Models;

public sealed record UserAdminItem(
    string Id, string Email, string FullName, IReadOnlyList<string> Roles, bool IsLockedOut);

public sealed record CreateStaffRequest(string Email, string FullName, string Password, string Role);
