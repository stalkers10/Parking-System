using System.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Services.Extensions;
using Parking.Services.Interfaces;
using Parking.Services.Models;

namespace Parking.Services.Implementations;

public sealed class UserAdministrationService(
    ApplicationDbContext context,
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole> roleManager) : IUserAdministrationService
{
    private static readonly string[] AssignableRoles =
        [AppRoles.Administrator, AppRoles.Manager, AppRoles.Agent, AppRoles.Driver];

    private static readonly string[] StaffRoles =
        [AppRoles.Administrator, AppRoles.Manager, AppRoles.Agent];

    public async Task<PagedResult<UserAdminItem>> ListAsync(
        string adminUserId, string? search, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default)
    {
        await EnsureAdministratorAsync(adminUserId, cancellationToken);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        if (pageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 100.");

        var term = search?.Trim();
        if (term?.Length > 100)
            throw new ArgumentException("Search text cannot exceed 100 characters.", nameof(search));

        var query = context.Users.AsNoTracking();
        if (!string.IsNullOrEmpty(term))
        {
            query = query.Where(user =>
                (user.Email != null && user.Email.Contains(term)) ||
                user.FullName.Contains(term));
        }

        var page = await query.OrderBy(user => user.NormalizedEmail).ThenBy(user => user.Id)
            .ToPagedResultAsync(pageNumber, pageSize, cancellationToken);
        var items = new List<UserAdminItem>(page.Items.Count);
        foreach (var user in page.Items)
        {
            items.Add(new UserAdminItem(
                user.Id,
                user.Email ?? user.UserName ?? "",
                user.FullName,
                (await userManager.GetRolesAsync(user)).ToArray(),
                await userManager.IsLockedOutAsync(user)));
        }

        return new PagedResult<UserAdminItem>(items, page.TotalCount, page.PageNumber, page.PageSize);
    }

    public async Task<IReadOnlyDictionary<string, int>> CountByRoleAsync(
        string adminUserId, CancellationToken cancellationToken = default)
    {
        await EnsureAdministratorAsync(adminUserId, cancellationToken);
        return await (from userRole in context.UserRoles
                      join role in context.Roles on userRole.RoleId equals role.Id
                      group userRole by role.Name! into roleGroup
                      select new { Role = roleGroup.Key, Count = roleGroup.Count() })
            .ToDictionaryAsync(x => x.Role, x => x.Count, cancellationToken);
    }

    public async Task CreateStaffAsync(
        string adminUserId, CreateStaffRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureAdministratorAsync(adminUserId, cancellationToken);

        var email = request.Email.Trim();
        var fullName = request.FullName.Trim();
        var role = request.Role.Trim();
        if (email.Length == 0) throw new ArgumentException("Email is required.", nameof(request));
        if (fullName.Length == 0) throw new ArgumentException("Full name is required.", nameof(request));
        if (!StaffRoles.Contains(role, StringComparer.Ordinal))
            throw new ArgumentException("Choose an administrator, manager, or agent role.", nameof(request));
        if (!await roleManager.RoleExistsAsync(role))
            throw new InvalidOperationException($"The {role} role has not been configured.");

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = fullName
        };
        EnsureSucceeded(await userManager.CreateAsync(user, request.Password), "The staff account could not be created");
        EnsureSucceeded(await userManager.AddToRoleAsync(user, role), "The staff role could not be assigned");
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SetRoleAsync(
        string adminUserId, string userId, string role,
        CancellationToken cancellationToken = default)
    {
        await EnsureAdministratorAsync(adminUserId, cancellationToken);
        if (!AssignableRoles.Contains(role, StringComparer.Ordinal))
            throw new ArgumentException("Choose a valid account role.", nameof(role));
        if (!await roleManager.RoleExistsAsync(role))
            throw new InvalidOperationException($"The {role} role has not been configured.");
        if (adminUserId == userId)
            throw new InvalidOperationException("You cannot change your own role.");

        var user = await userManager.FindByIdAsync(userId)
            ?? throw new KeyNotFoundException("User not found.");
        var currentRoles = await userManager.GetRolesAsync(user);
        if (currentRoles.Count == 1 && currentRoles[0] == role) return;

        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        EnsureSucceeded(await userManager.RemoveFromRolesAsync(user, currentRoles), "The existing roles could not be removed");
        EnsureSucceeded(await userManager.AddToRoleAsync(user, role), "The new role could not be assigned");
        EnsureSucceeded(await userManager.UpdateSecurityStampAsync(user), "Existing sessions could not be ended");
        await EnsureStillAdministratorAsync(adminUserId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SetLockedAsync(
        string adminUserId, string userId, bool locked,
        CancellationToken cancellationToken = default)
    {
        await EnsureAdministratorAsync(adminUserId, cancellationToken);
        if (adminUserId == userId && locked)
            throw new InvalidOperationException("You cannot lock your own account.");

        var user = await userManager.FindByIdAsync(userId)
            ?? throw new KeyNotFoundException("User not found.");

        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        EnsureSucceeded(await userManager.SetLockoutEnabledAsync(user, true), "Account lockout could not be enabled");
        EnsureSucceeded(
            await userManager.SetLockoutEndDateAsync(user, locked ? DateTimeOffset.MaxValue : null),
            locked ? "The account could not be locked" : "The account could not be unlocked");
        EnsureSucceeded(await userManager.UpdateSecurityStampAsync(user), "Existing sessions could not be ended");
        await EnsureStillAdministratorAsync(adminUserId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ResetPasswordAsync(
        string adminUserId, string userId, string newPassword,
        CancellationToken cancellationToken = default)
    {
        await EnsureAdministratorAsync(adminUserId, cancellationToken);
        if (adminUserId == userId)
            throw new InvalidOperationException("Change your own password from your profile.");

        var user = await userManager.FindByIdAsync(userId)
            ?? throw new KeyNotFoundException("User not found.");

        // Both calls also replace the security stamp, which ends the user's open sessions.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        EnsureSucceeded(await userManager.RemovePasswordAsync(user), "The old password could not be removed");
        EnsureSucceeded(await userManager.AddPasswordAsync(user, newPassword), "The password could not be reset");
        if (user.TwoFactorEnabled)
        {
            // The user may have lost the phone: a new password alone would not let them in.
            EnsureSucceeded(await userManager.SetTwoFactorEnabledAsync(user, false), "Two-factor login could not be turned off");
            EnsureSucceeded(await userManager.ResetAuthenticatorKeyAsync(user), "The authenticator key could not be replaced");
            await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 0);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task EnsureAdministratorAsync(string adminUserId, CancellationToken cancellationToken)
    {
        // The context lives as long as the open page; drop what it remembers so each action sees current data.
        context.ChangeTracker.Clear();
        await AdministratorGuard.EnsureAsync(context, adminUserId, cancellationToken);
    }

    // Two administrators can demote or lock each other at the same moment. Checking again before the commit
    // makes one of the two changes fail, so an administrator always remains. This needs a serializable
    // transaction: by default SQL Server would answer this check with data from before the other change.
    private Task EnsureStillAdministratorAsync(string adminUserId, CancellationToken cancellationToken) =>
        AdministratorGuard.EnsureAsync(context, adminUserId, cancellationToken);

    private static void EnsureSucceeded(IdentityResult result, string message)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException($"{message}: {string.Join("; ", result.Errors.Select(error => error.Description))}");
    }
}
