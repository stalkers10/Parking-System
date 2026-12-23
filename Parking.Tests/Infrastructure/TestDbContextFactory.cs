using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Parking.Data;

namespace Parking.Tests.Infrastructure;

public sealed class TestDbContextFactory : IDbContextFactory<ApplicationDbContext>, IAsyncDisposable
{
    private readonly SqliteConnection connection;
    private readonly DbContextOptions<ApplicationDbContext> options;

    private TestDbContextFactory(SqliteConnection connection)
    {
        this.connection = connection;
        options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .Options;
    }

    public static async Task<TestDbContextFactory> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var factory = new TestDbContextFactory(connection);
        try
        {
            await using var context = factory.CreateContext();
            await context.Database.EnsureCreatedAsync();
            return factory;
        }
        catch
        {
            await factory.DisposeAsync();
            throw;
        }
    }

    public ApplicationDbContext CreateContext() => new(options);
    public ApplicationDbContext CreateDbContext() => CreateContext();

    public ValueTask DisposeAsync() => connection.DisposeAsync();
}
