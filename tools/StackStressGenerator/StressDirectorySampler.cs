using System.Globalization;
using Npgsql;

namespace Mmorpg.Tools.StackStressGenerator;

// What DirectoryService's database did over a run: the accounts, logins, plays and notes.
public sealed record StressDirectoryPostgresSummary(
    string Database,
    int Samples,
    int MaximumConnections,
    int MaximumActiveConnections,
    int MaximumWaitingConnections,
    int MaximumIdleInTransactionConnections,
    long CommittedTransactions,
    long RolledBackTransactions,
    long RowsInserted,
    long RowsUpdated,
    long RowsDeleted,
    long Deadlocks);

// The read-only sampler of DirectoryService's disposable database, which StressPostgresSampler
// drives beside the game's. It keeps the first and last sample and running extremes.
public sealed class StressDirectorySampler : IAsyncDisposable
{
    // The prefix of the directory's tables where a report lists the tables of both databases.
    public const string TablePrefix = "directory.";

    private readonly NpgsqlDataSource dataSource;
    private readonly string expectedDatabase;
    private DirectorySample? first;
    private DirectorySample? last;
    private int samples;
    private int maximumConnections;
    private int maximumActive;
    private int maximumWaiting;
    private int maximumIdleInTransaction;

    private StressDirectorySampler(NpgsqlDataSource dataSource, string expectedDatabase)
    {
        this.dataSource = dataSource;
        this.expectedDatabase = expectedDatabase;
    }

    public static StressDirectorySampler Create(string connectionString, string confirmedDisposableDatabase)
    {
        var builder = StressPostgresSampler.ValidateConnectionString(
            connectionString,
            confirmedDisposableDatabase,
            "--confirm-disposable-directory-database");
        builder.ApplicationName = StressPostgresSampler.ApplicationName;
        return new StressDirectorySampler(NpgsqlDataSource.Create(builder.ConnectionString), builder.Database!);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await StressPostgresSampler.RequireEmptyDatabaseAsync(
            connection,
            expectedDatabase,
            "accounts",
            "DirectoryService",
            cancellationToken);
        await SampleAsync(cancellationToken);
    }

    public async Task SampleAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            select d.numbackends::integer,
                   d.xact_commit,
                   d.xact_rollback,
                   d.tup_inserted,
                   d.tup_updated,
                   d.tup_deleted,
                   d.deadlocks,
                   activity.active,
                   activity.waiting,
                   activity.idle_in_transaction
            from pg_stat_database d
            cross join (
                select count(*) filter (where a.state = 'active')::integer as active,
                       count(*) filter (where a.state = 'active' and a.wait_event is not null)::integer as waiting,
                       count(*) filter (where a.state = 'idle in transaction')::integer as idle_in_transaction
                from pg_stat_activity a
                where a.datname = current_database()) activity
            where d.datname = current_database();
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException(
                "PostgreSQL did not return statistics for DirectoryService's disposable database.");
        }

        last = new DirectorySample(
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetInt64(4),
            reader.GetInt64(5),
            reader.GetInt64(6));
        first ??= last;
        samples++;
        maximumConnections = Math.Max(maximumConnections, reader.GetInt32(0));
        maximumActive = Math.Max(maximumActive, reader.GetInt32(7));
        maximumWaiting = Math.Max(maximumWaiting, reader.GetInt32(8));
        maximumIdleInTransaction = Math.Max(maximumIdleInTransaction, reader.GetInt32(9));
    }

    public async Task<StressTableSnapshot> CountTablesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var snapshot = await StressPostgresSampler.CountTablesAsync(connection, cancellationToken);
        return snapshot with
        {
            Tables = snapshot.Tables.Select(table => table with { Table = TablePrefix + table.Table }).ToArray()
        };
    }

    public async Task VerifyAccountCountAsync(int expectedAccountCount, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "select count(*) from accounts;";
        var actualAccountCount = Convert.ToInt32(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
        if (actualAccountCount != expectedAccountCount)
        {
            throw new InvalidOperationException(
                $"DirectoryService's observed database contains {actualAccountCount} accounts after the run, expected {expectedAccountCount}. DirectoryService may be using a different database.");
        }
    }

    public StressDirectoryPostgresSummary? CreateSummary()
    {
        return samples < 2 || first is null || last is null
            ? null
            : new StressDirectoryPostgresSummary(
                expectedDatabase,
                samples,
                maximumConnections,
                maximumActive,
                maximumWaiting,
                maximumIdleInTransaction,
                Math.Max(0, last.Committed - first.Committed),
                Math.Max(0, last.RolledBack - first.RolledBack),
                Math.Max(0, last.Inserted - first.Inserted),
                Math.Max(0, last.Updated - first.Updated),
                Math.Max(0, last.Deleted - first.Deleted),
                Math.Max(0, last.Deadlocks - first.Deadlocks));
    }

    public ValueTask DisposeAsync() => dataSource.DisposeAsync();

    private sealed record DirectorySample(
        long Committed,
        long RolledBack,
        long Inserted,
        long Updated,
        long Deleted,
        long Deadlocks);
}
