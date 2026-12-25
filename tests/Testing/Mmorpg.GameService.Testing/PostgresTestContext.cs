using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Plays;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Testing;

// A service graph on a database that belongs to one test: the directory's, a Shard Group's, or both
// in one. A null lease leaves the database to whoever leased it.
internal abstract class PostgresTestContext : IAsyncDisposable
{
    private readonly PostgresTestDatabaseLease? lease;
    private readonly ServiceProvider serviceProvider;
    private readonly AsyncServiceScope scope;

    protected PostgresTestContext(
        PostgresTestDatabaseLease? lease,
        string connectionString,
        Action<IServiceCollection, NpgsqlDataSource> addServices)
    {
        this.lease = lease;
        ConnectionString = connectionString;

        // Prepares frequent statements, as the pool of a service does.
        DataSource = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxAutoPrepare = PlatformOptions.DefaultMaximumPreparedStatements
        });
        try
        {
            var services = new ServiceCollection();
            addServices(services, DataSource);
            serviceProvider = services.BuildServiceProvider(validateScopes: true);
            scope = serviceProvider.CreateAsyncScope();
            Services = scope.ServiceProvider;
        }
        catch
        {
            DataSource.Dispose();
            throw;
        }
    }

    public NpgsqlDataSource DataSource { get; }

    // The full connection string of the test's database, for tests that build their own data source.
    // DataSource.ConnectionString omits the password.
    public string ConnectionString { get; }

    // The production service graph.
    public IServiceProvider Services { get; }

    public ServiceDatabaseInitializer DatabaseInitializer => Services.GetRequiredService<ServiceDatabaseInitializer>();

    // The services of the directory, which a Shard Group on its own does not have.
    public SessionService SessionService => Services.GetRequiredService<SessionService>();

    public AccountService AccountService => Services.GetRequiredService<AccountService>();

    public CharacterService CharacterService => Services.GetRequiredService<CharacterService>();

    public PlayService PlayService => Services.GetRequiredService<PlayService>();

    public async Task<int> ExecuteScalarIntAsync(string sql)
    {
        await using var command = DataSource.CreateCommand(sql);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    public async Task<string?> ExecuteScalarStringAsync(string sql)
    {
        await using var command = DataSource.CreateCommand(sql);
        return await command.ExecuteScalarAsync() as string;
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var command = DataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync();
    }

    // Keeps the database as it is now, for RestoreDatabaseAsync. Nothing may use it meanwhile.
    public Task SaveDatabaseAsync()
    {
        DataSource.Clear();
        return lease!.SaveAsync();
    }

    // Puts the database back to when it was saved, as a restored backup does.
    public Task RestoreDatabaseAsync()
    {
        DataSource.Clear();
        return lease!.RestoreAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await scope.DisposeAsync();
        await serviceProvider.DisposeAsync();
        await DataSource.DisposeAsync();
        if (lease is not null)
        {
            await lease.DisposeAsync();
        }
    }

    // A pool of one connection, which Database:MaximumPoolSize allows. A call that holds a connection
    // while it opens another fails there after three seconds.
    protected static string OneConnectionTo(string connectionString)
    {
        return new NpgsqlConnectionStringBuilder(connectionString) { MaxPoolSize = 1, Timeout = 3 }.ConnectionString;
    }
}
