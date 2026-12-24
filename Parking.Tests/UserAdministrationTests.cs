using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Parking.Data;
using Parking.Data.Entities;
using Parking.Data.Seed;
using Parking.Services.Implementations;
using Parking.Services.Interfaces;
using Parking.Services.Models;
using Parking.Tests.Infrastructure;

namespace Parking.Tests;

public sealed class UserAdministrationTests
{
    [Fact]
    public async Task ListFiltersAndPagesUsers_AndRejectsNonAdministrators()
    {
        await using var fixture = await Fixture.CreateAsync();
        var users = fixture.Scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var first = await CreateUserAsync(users, "alex@example.test", "Alex Driver");
        await CreateUserAsync(users, "zoe@example.test", "Zoe Manager");

        var filtered = await fixture.Service.ListAsync(fixture.AdminId, "Alex", 1, 10);
        Assert.Single(filtered.Items);
        Assert.Equal(first.Id, filtered.Items[0].Id);
        Assert.Equal(1, filtered.TotalCount);

        var firstPage = await fixture.Service.ListAsync(fixture.AdminId, null, 1, 1);
        var secondPage = await fixture.Service.ListAsync(fixture.AdminId, null, 2, 1);
        Assert.Single(firstPage.Items);
        Assert.Single(secondPage.Items);
        Assert.NotEqual(firstPage.Items[0].Id, secondPage.Items[0].Id);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => fixture.Service.ListAsync(first.Id, null, 1, 10));
    }

    [Fact]
    public async Task CreateStaffAssignsRole_AndRejectsDuplicateEmail()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Service.CreateStaffAsync(fixture.AdminId,
            new CreateStaffRequest("agent@example.test", "A Parking Agent", "Agent#12345", AppRoles.Agent));

        var users = fixture.Scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var created = await users.FindByEmailAsync("agent@example.test");
        Assert.NotNull(created);
        Assert.Equal("A Parking Agent", created.FullName);
        Assert.Contains(AppRoles.Agent, await users.GetRolesAsync(created));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.CreateStaffAsync(fixture.AdminId,
                new CreateStaffRequest("agent@example.test", "Duplicate Agent", "Agent#12345", AppRoles.Agent)));
    }

    [Fact]
    public async Task RoleAndLockChangesApply_AndProtectTheOnlyAdministrator()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Service.CreateStaffAsync(fixture.AdminId,
            new CreateStaffRequest("agent@example.test", "A Parking Agent", "Agent#12345", AppRoles.Agent));

        var users = fixture.Scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var agent = await users.FindByEmailAsync("agent@example.test");
        Assert.NotNull(agent);

        var stamp = agent.SecurityStamp;
        await fixture.Service.SetRoleAsync(fixture.AdminId, agent.Id, AppRoles.Manager);
        agent = (await users.FindByEmailAsync("agent@example.test"))!;
        Assert.NotEqual(stamp, agent.SecurityStamp);
        stamp = agent.SecurityStamp;
        Assert.Contains(AppRoles.Manager, await users.GetRolesAsync(agent));
        Assert.DoesNotContain(AppRoles.Agent, await users.GetRolesAsync(agent));

        await fixture.Service.SetLockedAsync(fixture.AdminId, agent.Id, true);
        agent = (await users.FindByEmailAsync("agent@example.test"))!;
        Assert.True(await users.IsLockedOutAsync(agent));
        Assert.NotEqual(stamp, agent.SecurityStamp);
        await fixture.Service.SetLockedAsync(fixture.AdminId, agent.Id, false);
        agent = (await users.FindByEmailAsync("agent@example.test"))!;
        Assert.False(await users.IsLockedOutAsync(agent));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Service.SetLockedAsync(fixture.AdminId, fixture.AdminId, true));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Service.SetRoleAsync(fixture.AdminId, fixture.AdminId, AppRoles.Agent));
    }

    [Fact]
    public async Task CountByRole_CountsEachRole_AndRejectsNonAdministrators()
    {
        await using var fixture = await Fixture.CreateAsync();
        foreach (var email in new[] { "one@example.test", "two@example.test" })
            await fixture.Service.CreateStaffAsync(fixture.AdminId,
                new CreateStaffRequest(email, "A Parking Agent", "Agent#12345", AppRoles.Agent));

        var counts = await fixture.Service.CountByRoleAsync(fixture.AdminId);
        Assert.Equal(1, counts[AppRoles.Administrator]);
        Assert.Equal(2, counts[AppRoles.Agent]);
        Assert.False(counts.ContainsKey(AppRoles.Driver));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => fixture.Service.CountByRoleAsync("someone-else"));
    }

    [Fact]
    public async Task LockedOrDemotedAdministrator_LosesAccessOnAnAlreadyOpenPage()
    {
        await using var fixture = await Fixture.CreateAsync();
        var users = fixture.Scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var second = await CreateUserAsync(users, "second@example.test", "Second Admin");
        await fixture.Service.SetRoleAsync(fixture.AdminId, second.Id, AppRoles.Administrator);

        await using var openPage = fixture.NewScope();
        var openService = openPage.ServiceProvider.GetRequiredService<IUserAdministrationService>();
        await openService.ListAsync(second.Id, null, 1, 10);

        await fixture.Service.SetLockedAsync(fixture.AdminId, second.Id, true);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => openService.SetLockedAsync(second.Id, second.Id, false));

        await fixture.Service.SetLockedAsync(fixture.AdminId, second.Id, false);
        await openService.ListAsync(second.Id, null, 1, 10);
        await fixture.Service.SetRoleAsync(fixture.AdminId, second.Id, AppRoles.Driver);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => openService.ListAsync(second.Id, null, 1, 10));
    }

    [Fact]
    public async Task ResetPassword_ReplacesPassword_AndKeepsTheOldOneWhenTheNewOneIsWeak()
    {
        await using var fixture = await Fixture.CreateAsync();
        var users = fixture.Scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var id = (await CreateUserAsync(users, "driver@example.test", "Driver")).Id;

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Service.ResetPasswordAsync(fixture.AdminId, id, "weak"));
        Assert.True(await CheckPasswordAsync(fixture, id, "Driver#12345"));

        await fixture.Service.ResetPasswordAsync(fixture.AdminId, id, "Changed#12345");
        Assert.True(await CheckPasswordAsync(fixture, id, "Changed#12345"));
        Assert.False(await CheckPasswordAsync(fixture, id, "Driver#12345"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => fixture.Service.ResetPasswordAsync(id, fixture.AdminId, "Changed#12345"));
    }

    [Fact]
    public async Task ResetPassword_TurnsOffTwoFactorLogin()
    {
        await using var fixture = await Fixture.CreateAsync();
        var users = fixture.Scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var driver = await CreateUserAsync(users, "driver@example.test", "Driver");
        await users.ResetAuthenticatorKeyAsync(driver);
        await users.SetTwoFactorEnabledAsync(driver, true);
        await users.GenerateNewTwoFactorRecoveryCodesAsync(driver, 10);
        var oldKey = await users.GetAuthenticatorKeyAsync(driver);

        await fixture.Service.ResetPasswordAsync(fixture.AdminId, driver.Id, "Changed#12345");

        await using var scope = fixture.NewScope();
        var fresh = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var saved = (await fresh.FindByIdAsync(driver.Id))!;
        Assert.False(saved.TwoFactorEnabled);
        Assert.NotEqual(oldKey, await fresh.GetAuthenticatorKeyAsync(saved));
        Assert.Equal(0, await fresh.CountRecoveryCodesAsync(saved));
    }

    [Fact]
    public async Task Seeder_KeepsChangedRoles_AndSkipsTestAccountsOutsideDevelopment()
    {
        await using var fixture = await Fixture.CreateAsync();
        var users = fixture.Scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await IdentitySeeder.SeedAsync(fixture.Scope.ServiceProvider, includeTestAccounts: false);
        Assert.Null(await users.FindByEmailAsync("agent@parking.test"));

        await IdentitySeeder.SeedAsync(fixture.Scope.ServiceProvider, includeTestAccounts: true);
        var agent = await users.FindByEmailAsync("agent@parking.test");
        Assert.NotNull(agent);
        await fixture.Service.SetRoleAsync(fixture.AdminId, agent.Id, AppRoles.Manager);
        await IdentitySeeder.SeedAsync(fixture.Scope.ServiceProvider, includeTestAccounts: true);
        Assert.Equal([AppRoles.Manager], await users.GetRolesAsync(agent));
    }

    private static async Task<bool> CheckPasswordAsync(Fixture fixture, string userId, string password)
    {
        await using var scope = fixture.NewScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return await users.CheckPasswordAsync((await users.FindByIdAsync(userId))!, password);
    }

    private static async Task<ApplicationUser> CreateUserAsync(
        UserManager<ApplicationUser> users, string email, string fullName)
    {
        var user = new ApplicationUser { UserName = email, Email = email, FullName = fullName };
        var result = await users.CreateAsync(user, "Driver#12345");
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(error => error.Description)));
        return user;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly TestDbContextFactory database;
        private readonly ServiceProvider provider;

        private Fixture(TestDbContextFactory database, ServiceProvider provider, AsyncServiceScope scope, string adminId)
        {
            this.database = database;
            this.provider = provider;
            Scope = scope;
            AdminId = adminId;
        }

        public AsyncServiceScope Scope { get; }
        public string AdminId { get; }
        public AsyncServiceScope NewScope() => provider.CreateAsyncScope();
        public IUserAdministrationService Service =>
            Scope.ServiceProvider.GetRequiredService<IUserAdministrationService>();

        public static async Task<Fixture> CreateAsync()
        {
            var database = await TestDbContextFactory.CreateAsync();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddScoped(_ => database.CreateContext());
            services.AddIdentityCore<ApplicationUser>()
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<ApplicationDbContext>();
            services.AddScoped<IUserAdministrationService, UserAdministrationService>();

            var provider = services.BuildServiceProvider();
            var scope = provider.CreateAsyncScope();
            try
            {
                var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
                foreach (var role in new[] { AppRoles.Administrator, AppRoles.Manager, AppRoles.Agent, AppRoles.Driver })
                {
                    var result = await roles.CreateAsync(new IdentityRole(role));
                    Assert.True(result.Succeeded);
                }

                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var admin = new ApplicationUser
                {
                    UserName = "admin@example.test",
                    Email = "admin@example.test",
                    FullName = "Parking Administrator"
                };
                var createResult = await users.CreateAsync(admin, "Admin#12345");
                Assert.True(createResult.Succeeded, string.Join("; ", createResult.Errors.Select(error => error.Description)));
                var roleResult = await users.AddToRoleAsync(admin, AppRoles.Administrator);
                Assert.True(roleResult.Succeeded);
                return new Fixture(database, provider, scope, admin.Id);
            }
            catch
            {
                await scope.DisposeAsync();
                await provider.DisposeAsync();
                await database.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Scope.DisposeAsync();
            await provider.DisposeAsync();
            await database.DisposeAsync();
        }
    }
}
