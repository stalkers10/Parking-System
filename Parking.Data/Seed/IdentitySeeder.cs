using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Parking.Data.Entities;

namespace Parking.Data.Seed;

public static class IdentitySeeder
{
    public static readonly string[] Roles = ["Administrator", "Manager", "Agent", "Driver"];

    private static readonly (string Email, string Password, string Name, string Role)[] Accounts =
    [
        ("admin@parking.test",   "Admin#12345",   "System Administrator", "Administrator"),
        ("manager@parking.test", "Manager#12345", "Parking Manager",      "Manager"),
        ("agent@parking.test",   "Agent#12345",   "Parking Agent",        "Agent"),
        ("driver@parking.test",  "Driver#12345",  "Demo Driver",          "Driver"),
    ];

    public static async Task SeedAsync(IServiceProvider services, bool includeTestAccounts)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

        foreach (var role in Roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));
        }

        // The test passwords are public, so these accounts must never exist outside development.
        if (!includeTestAccounts) return;

        foreach (var (email, password, name, role) in Accounts)
        {
            var user = await userManager.FindByEmailAsync(email);
            if (user is null)
            {
                user = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                    EmailConfirmed = true,
                    FullName = name
                };
                var result = await userManager.CreateAsync(user, password);
                if (!result.Succeeded)
                    throw new InvalidOperationException(
                        "Seeding " + email + " failed: " + string.Join("; ", result.Errors.Select(e => e.Description)));

                await userManager.AddToRoleAsync(user, role);
            }
        }
    }
}