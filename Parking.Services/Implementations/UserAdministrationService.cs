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
        await EnsureAdministratorAsync(adminUserId);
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

    public async Task CreateStaffAsync(
        string adminUserId, CreateStaffRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureAdministratorAsync(adminUserId);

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
        await EnsureAdministratorAsync(adminUserId);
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
        if (currentRoles.Contains(AppRoles.Administrator, StringComparer.Ordinal) &&
            role != AppRoles.Administrator &&
            !await HasOtherActiveAdministratorAsync(user))
            throw new InvalidOperationException("The last active administrator cannot be demoted.");

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        EnsureSucceeded(await userManager.RemoveFromRolesAsync(user, currentRoles), "The existing roles could not be removed");
        EnsureSucceeded(await userManager.AddToRoleAsync(user, role), "The new role could not be assigned");
        EnsureSucceeded(await userManager.UpdateSecurityStampAsync(user), "Existing sessions could not be ended");
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SetLockedAsync(
        string adminUserId, string userId, bool locked,
        CancellationToken cancellationToken = default)
    {
        await EnsureAdministratorAsync(adminUserId);
        if (adminUserId == userId && locked)
            throw new InvalidOperationException("You cannot lock your own account.");

        var user = await userManager.FindByIdAsync(userId)
            ?? throw new KeyNotFoundException("User not found.");
        if (locked && await userManager.IsInRoleAsync(user, AppRoles.Administrator) &&
            !await HasOtherActiveAdministratorAsync(user))
            throw new InvalidOperationException("The last active administrator cannot be locked.");

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        EnsureSucceeded(await userManager.SetLockoutEnabledAsync(user, true), "Account lockout could not be enabled");
        EnsureSucceeded(
            await userManager.SetLockoutEndDateAsync(user, locked ? DateTimeOffset.MaxValue : null),
            locked ? "The account could not be locked" : "The account could not be unlocked");
        EnsureSucceeded(await userManager.UpdateSecurityStampAsync(user), "Existing sessions could not be ended");
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task EnsureAdministratorAsync(string adminUserId)
    {
        var user = await userManager.FindByIdAsync(adminUserId);
        if (user is null || !await userManager.IsInRoleAsync(user, AppRoles.Administrator))
            throw new UnauthorizedAccessException("Administrator access is required.");
    }

    private async Task<bool> HasOtherActiveAdministratorAsync(ApplicationUser user)
    {
        var administrators = await userManager.GetUsersInRoleAsync(AppRoles.Administrator);
        foreach (var administrator in administrators)
        {
            if (administrator.Id != user.Id && !await userManager.IsLockedOutAsync(administrator))
                return true;
        }

        return false;
    }

    private static void EnsureSucceeded(IdentityResult result, string message)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException($"{message}: {string.Join("; ", result.Errors.Select(error => error.Description))}");
    }
}
