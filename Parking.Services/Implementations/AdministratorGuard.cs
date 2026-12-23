using Microsoft.EntityFrameworkCore;
using Parking.Data;

namespace Parking.Services.Implementations;

internal static class AdministratorGuard
{
    // Queries the database, never tracked entities, so a lock or role change applies to pages already open.
    // Only an administrator's lock (no end date) counts: failed logins must not cut off an active session.
    public static async Task EnsureAsync(ApplicationDbContext context, string userId, CancellationToken cancellationToken)
    {
        var allowed = await (from user in context.Users
                             join userRole in context.UserRoles on user.Id equals userRole.UserId
                             join role in context.Roles on userRole.RoleId equals role.Id
                             where user.Id == userId && role.NormalizedName == "ADMINISTRATOR"
                                 && (user.LockoutEnd == null || user.LockoutEnd != DateTimeOffset.MaxValue)
                             select user.Id).AnyAsync(cancellationToken);
        if (!allowed) throw new UnauthorizedAccessException("Administrator access is required.");
    }
}
