using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Parking.Data;

namespace Parking.Tests.Infrastructure;

/// <summary>
/// A real SQL Server database with its own name, built from the migrations and deleted after the test.
/// SQLite in memory has a single connection, so it cannot show two drivers booking at the same moment.
/// </summary>
public sealed class SqlServerTestDatabase : IDbContextFactory<ApplicationDbContext>, IAsyncDisposable
{
    public const string ServerVariable = "PARKING_TEST_SQLSERVER";
    private const string LocalDb = @"Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True";

    private readonly DbContextOptions<ApplicationDbContext> options;

    private SqlServerTestDatabase()
    {
        // The name is always replaced, so a connection string that points to ParkingDb never touches it.
        var connection = new SqlConnectionStringBuilder(ServerConnection)
        {
            InitialCatalog = $"ParkingTests_{Guid.NewGuid():N}"
        };
        options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection.ConnectionString).Options;
    }

    private static string? ServerConnection =>
        Environment.GetEnvironmentVariable(ServerVariable) is { Length: > 0 } configured ? configured
        : OperatingSystem.IsWindows() ? LocalDb : null;

    /// <summary>Why the tests cannot run here, or null when SQL Server answers.</summary>
    public static string? Unavailable { get; } = FindProblem();

    public static async Task<SqlServerTestDatabase> CreateAsync()
    {
        var database = new SqlServerTestDatabase();
        try
        {
            await using var context = database.CreateDbContext();
            await context.Database.MigrateAsync();
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public ApplicationDbContext CreateDbContext() => new(options);

    public async ValueTask DisposeAsync()
    {
        await using var context = CreateDbContext();
        await context.Database.EnsureDeletedAsync();
    }

    private static string? FindProblem()
    {
        if (ServerConnection is not { } server) return $"Set {ServerVariable} to a SQL Server connection string to run this test.";
        try
        {
            using var connection = new SqlConnection(new SqlConnectionStringBuilder(server) { InitialCatalog = "master" }.ConnectionString);
            connection.Open();
            return null;
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or PlatformNotSupportedException)
        {
            return $"SQL Server does not answer. Start it, or set {ServerVariable}. {ex.Message}";
        }
    }
}

/// <summary>A test that needs SQL Server. It is shown as skipped, with the reason, where there is none.</summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute() => Skip = SqlServerTestDatabase.Unavailable;
}

/// <summary>Runs these tests one after the other and apart from the rest, so that nothing else slows down what they measure.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqlServerCollection
{
    public const string Name = "SQL Server";
}
