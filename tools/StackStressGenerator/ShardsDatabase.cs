using Mmorpg.GameService.Platform.Security;
using Npgsql;
using NpgsqlTypes;

namespace Mmorpg.Tools.StackStressGenerator;

// One seeded account of a game-service run, logged in with SessionToken.
public sealed record ShardsAccount(int Index, Guid AccountId, string SessionToken);

// The two things that a game-service run does in PostgreSQL itself: it seeds logged-in accounts into
// the directory's database, because hashing a password for each would take longer than the run, and
// it checks the leases of the sessions in the game's without asking the client that renewed them.
public sealed class ShardsDatabase : IAsyncDisposable
{
    // The days an account session lives without activity, far longer than any run.
    private const int AccountSessionDays = 14;

    // The work factor of DirectoryService's own password hashes.
    private const int PasswordWorkFactor = 12;

    private readonly NpgsqlDataSource game;
    private readonly NpgsqlDataSource directory;

    private ShardsDatabase(NpgsqlDataSource game, NpgsqlDataSource directory)
    {
        this.game = game;
        this.directory = directory;
    }

    // Refuses every database but the load stack's disposable ones: the generator's own guard, and
    // then the directory's name, because this class writes there and the guard was made for a reader.
    public static ShardsDatabase Create(
        string connectionString,
        string confirmedDisposableDatabase,
        string directoryConnectionString,
        string confirmedDisposableDirectoryDatabase)
    {
        var gameBuilder = StressPostgresSampler.ValidateConnectionString(connectionString, confirmedDisposableDatabase);
        var directoryBuilder = StressPostgresSampler.ValidateConnectionString(
            directoryConnectionString,
            confirmedDisposableDirectoryDatabase,
            "--confirm-disposable-directory-database");
        if (!string.Equals(directoryBuilder.Database, StressLoadPlan.DirectoryDatabase, StringComparison.Ordinal))
        {
            throw new StressGeneratorOptionException(
                $"Accounts are seeded only into the disposable database '{StressLoadPlan.DirectoryDatabase}', not into '{directoryBuilder.Database}'.");
        }

        gameBuilder.ApplicationName = StressPostgresSampler.ApplicationName;
        directoryBuilder.ApplicationName = StressPostgresSampler.ApplicationName;
        return new ShardsDatabase(
            NpgsqlDataSource.Create(gameBuilder.ConnectionString),
            NpgsqlDataSource.Create(directoryBuilder.ConnectionString));
    }

    public static string Username(string runId, int index) => $"stress_{runId}_{index}";

    // Writes the rows of a registration and its login for every player. All share the hash of a
    // password that nobody keeps, so no seeded account can be logged into.
    public async Task<IReadOnlyList<ShardsAccount>> SeedAccountsAsync(string runId, int count, CancellationToken cancellationToken)
    {
        await using var connection = await directory.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await RequireEmptyDisposableDatabaseAsync(connection, cancellationToken);

        var accounts = Enumerable.Range(1, count)
            .Select(index => new ShardsAccount(index, Guid.NewGuid(), TokenGenerator.CreateToken()))
            .ToArray();
        var usernames = accounts.Select(account => Username(runId, account.Index)).ToArray();
        var emails = usernames.Select(username => $"{username}@stack-stress.local").ToArray();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                insert into accounts (id, email, normalized_email, username, normalized_username, password_hash)
                select id, email, upper(email), username, upper(username), @PasswordHash
                from unnest(@Ids, @Emails, @Usernames) as seeded(id, email, username);
                """;
            command.Parameters.AddWithValue(
                "PasswordHash",
                BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), PasswordWorkFactor));
            command.Parameters.AddWithValue("Ids", accounts.Select(account => account.AccountId).ToArray());
            command.Parameters.AddWithValue("Emails", emails);
            command.Parameters.AddWithValue("Usernames", usernames);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                insert into account_sessions (id, account_id, token_hash, expires_at)
                select id, account_id, token_hash, now() + make_interval(days => @Days)
                from unnest(@Ids, @AccountIds, @TokenHashes) as seeded(id, account_id, token_hash);
                """;
            command.Parameters.AddWithValue("Days", AccountSessionDays);
            command.Parameters.AddWithValue("Ids", accounts.Select(_ => Guid.NewGuid()).ToArray());
            command.Parameters.AddWithValue("AccountIds", accounts.Select(account => account.AccountId).ToArray());
            command.Parameters.AddWithValue("TokenHashes", accounts.Select(account => TokenGenerator.HashToken(account.SessionToken)).ToArray());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return accounts;
    }

    // The sessions among these that are gone, released, or without the lease of their Shard, or
    // whose Shard has not renewed it for longer than the given time. The lease itself outlasts a
    // short run, so only the last renewal tells that a Shard stopped renewing.
    public async Task<IReadOnlyList<Guid>> FindLostLeasesAsync(
        IReadOnlyCollection<Guid> sessionIds,
        TimeSpan longestWithoutRenewal,
        CancellationToken cancellationToken)
    {
        await using var connection = await game.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            select expected.id
            from unnest(@Ids) as expected(id)
            left join character_simulation_sessions simulation_session on simulation_session.id = expected.id
            left join simulation_workers worker
                on worker.id = simulation_session.simulation_worker_id
               and worker.session_lease_epoch = simulation_session.session_lease_epoch
               and worker.session_lease_expires_at > now()
            where worker.id is null
               or simulation_session.released_at is not null
               or worker.last_heartbeat_at < now() - make_interval(secs => @LongestSeconds);
            """;
        command.Parameters.Add(new NpgsqlParameter("Ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = sessionIds.ToArray() });
        command.Parameters.AddWithValue("LongestSeconds", longestWithoutRenewal.TotalSeconds);
        var lost = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            lost.Add(reader.GetGuid(0));
        }

        return lost;
    }

    public async ValueTask DisposeAsync()
    {
        await game.DisposeAsync();
        await directory.DisposeAsync();
    }

    // What the server says, checked in the transaction that writes.
    private static async Task RequireEmptyDisposableDatabaseAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "select current_database(), exists (select 1 from accounts);";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        if (!string.Equals(reader.GetString(0), StressLoadPlan.DirectoryDatabase, StringComparison.Ordinal) || reader.GetBoolean(1))
        {
            throw new InvalidOperationException(
                $"Accounts are seeded only into the disposable database '{StressLoadPlan.DirectoryDatabase}' while it holds none.");
        }
    }
}
