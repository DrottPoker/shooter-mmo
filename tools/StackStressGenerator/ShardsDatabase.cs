using System.Globalization;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Security;
using Npgsql;
using NpgsqlTypes;

namespace Mmorpg.Tools.StackStressGenerator;

// One seeded account of a game-service run, logged in with SessionToken.
public sealed record ShardsAccount(int Index, Guid AccountId, string SessionToken);

// What a game-service run does in PostgreSQL itself: it seeds logged-in accounts into the directory's
// database, because hashing a password for each would take longer than the run, and it checks the leases
// of the sessions in the game's without asking the client that renewed them. With two Shard Groups it
// also gives the players gold, which no fixture does, and reads what both databases hold afterwards.
public sealed class ShardsDatabase : IAsyncDisposable
{
    // The days an account session lives without activity, far longer than any run.
    private const int AccountSessionDays = 14;

    // The work factor of DirectoryService's own password hashes.
    private const int PasswordWorkFactor = 12;

    // By Shard Group, the first one first.
    private readonly (string GroupId, string Database, NpgsqlDataSource Source)[] games;
    private readonly NpgsqlDataSource directory;

    private ShardsDatabase((string GroupId, string Database, NpgsqlDataSource Source)[] games, NpgsqlDataSource directory)
    {
        this.games = games;
        this.directory = directory;
    }

    // Refuses every database but the load stack's disposable ones: the generator's own guard, and
    // then the exact name of each that this class writes to, because the guard was made for a reader.
    public static ShardsDatabase Create(
        string connectionString,
        string confirmedDisposableDatabase,
        string directoryConnectionString,
        string confirmedDisposableDirectoryDatabase,
        StressSecondGroupOptions? secondGroup = null)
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

        var builders = new List<(string GroupId, NpgsqlConnectionStringBuilder Builder)> { (StressDirectoryServicePlan.GroupId, gameBuilder) };
        if (secondGroup is not null)
        {
            var secondBuilder = StressPostgresSampler.ValidateConnectionString(
                secondGroup.PostgresConnectionString,
                secondGroup.ConfirmedDisposableDatabase,
                "--confirm-disposable-second-group-database");
            RequireGoldDatabase(gameBuilder.Database, StressLoadPlan.Database);
            RequireGoldDatabase(secondBuilder.Database, StressSecondGroupPlan.Database);
            builders.Add((StressSecondGroupPlan.Id, secondBuilder));
        }

        directoryBuilder.ApplicationName = StressPostgresSampler.ApplicationName;
        return new ShardsDatabase(
            builders.Select(entry =>
            {
                entry.Builder.ApplicationName = StressPostgresSampler.ApplicationName;
                return (entry.GroupId, entry.Builder.Database!, NpgsqlDataSource.Create(entry.Builder.ConnectionString));
            }).ToArray(),
            NpgsqlDataSource.Create(directoryBuilder.ConnectionString));
    }

    private static void RequireGoldDatabase(string? database, string expected)
    {
        if (!string.Equals(database, expected, StringComparison.Ordinal))
        {
            throw new StressGeneratorOptionException(
                $"Gold is given only in the disposable database '{expected}', not in '{database}'.");
        }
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
        CancellationToken cancellationToken,
        int group = 1)
    {
        await using var connection = await games[group - 1].Source.OpenConnectionAsync(cancellationToken);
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

    // Gives each character of the group its amount as GameService's wallet does, the balance and its
    // ledger row in one transaction, and returns the new balances. It is over before anybody plays, so
    // it needs no lock against the service.
    public async Task<IReadOnlyDictionary<Guid, long>> GiveGoldAsync(
        int group,
        string runId,
        IReadOnlyDictionary<Guid, long> amounts,
        CancellationToken cancellationToken)
    {
        var (_, database, source) = games[group - 1];
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var name = connection.CreateCommand())
        {
            name.CommandText = "select current_database();";
            if (await name.ExecuteScalarAsync(cancellationToken) as string is var connected && connected != database)
            {
                throw new InvalidOperationException($"Gold is given only in the disposable database '{database}', not in '{connected}'.");
            }
        }

        var balances = new Dictionary<Guid, long>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                with credited as (
                    update characters
                    set currency = characters.currency + given.amount
                    from unnest(@Ids, @Amounts) as given(id, amount)
                    where characters.id = given.id
                      and characters.moved_away_at is null
                    returning characters.id, given.amount, characters.currency),
                noted as (
                    insert into character_currency_ledger (character_id, source_kind, source_id, delta, balance_after)
                    select id, @SourceKind, @SourceId, amount, currency
                    from credited)
                select id, currency from credited;
                """;
            command.Parameters.AddWithValue("Ids", amounts.Keys.ToArray());
            command.Parameters.AddWithValue("Amounts", amounts.Values.ToArray());
            command.Parameters.AddWithValue("SourceKind", CurrencySourceKinds.Development);
            command.Parameters.AddWithValue("SourceId", $"stack-stress-{runId}");
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                balances[reader.GetGuid(0)] = reader.GetInt64(1);
            }
        }

        if (balances.Count != amounts.Count)
        {
            throw new InvalidOperationException(
                $"Only {balances.Count} of {amounts.Count} characters live in {games[group - 1].GroupId}, so the players cannot get their gold.");
        }

        await transaction.CommitAsync(cancellationToken);
        return balances;
    }

    // The running totals of a group's PostgreSQL server. The processor time is its container's.
    internal async Task<ShardsServerReading> ReadServerAsync(int group, CancellationToken cancellationToken)
    {
        await using var connection = await games[group - 1].Source.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            select clock_timestamp(),
                   (select xact_commit + xact_rollback from pg_stat_database where datname = current_database()),
                   (pg_current_wal_lsn() - '0/0'::pg_lsn)::bigint,
                   (select rolsuper from pg_roles where rolname = current_user);
            """;
        DateTime takenAt;
        long transactions;
        long walBytes;
        bool mayReadFiles;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            takenAt = reader.GetDateTime(0);
            transactions = reader.GetInt64(1);
            walBytes = reader.GetInt64(2);
            mayReadFiles = reader.GetBoolean(3);
        }

        double? cpuSeconds = null;
        if (mayReadFiles)
        {
            // Null on a server that is not in a container of its own.
            await using var file = connection.CreateCommand();
            file.CommandText = "select pg_read_file('/sys/fs/cgroup/cpu.stat', true);";
            cpuSeconds = ParseCpuSeconds(await file.ExecuteScalarAsync(cancellationToken) as string);
        }

        return new ShardsServerReading(takenAt, transactions, walBytes, cpuSeconds);
    }

    public static double? ParseCpuSeconds(string? cpuStatistics)
    {
        const string usage = "usage_usec ";
        var line = cpuStatistics?.Split('\n').FirstOrDefault(line => line.StartsWith(usage, StringComparison.Ordinal));
        return line is not null && long.TryParse(line[usage.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var microseconds)
            ? microseconds / 1_000_000d
            : null;
    }

    // The moves that have not ended or whose source has not confirmed that it knows, and the finished
    // ones between two groups. A first home is no move between groups.
    internal async Task<(int Unfinished, long Finished)> CountMovesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await directory.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            select count(*) filter (
                       where ended_at is null
                          or (has_arrived and from_group is not null and confirmed_at is null))::integer,
                   count(*) filter (where has_arrived and from_group is not null)
            from character_moves;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (reader.GetInt32(0), reader.GetInt64(1));
    }

    // The group that the directory names for every character, null for one that never joined.
    internal async Task<IReadOnlyDictionary<Guid, string?>> ReadHomesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await directory.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "select id, home_group from account_characters where deleted_at is null;";
        var homes = new Dictionary<Guid, string?>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            homes[reader.GetGuid(0)] = reader.IsDBNull(1) ? null : reader.GetString(1);
        }

        return homes;
    }

    internal async Task<IReadOnlyDictionary<string, ShardsGroupHoldings>> ReadHoldingsAsync(CancellationToken cancellationToken)
    {
        var holdings = new Dictionary<string, ShardsGroupHoldings>(StringComparer.Ordinal);
        foreach (var (groupId, _, source) in games)
        {
            await using var connection = await source.OpenConnectionAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            // The row of a character that moved away stays without gold, so its sum counts as well: gold
            // left there would be doubled.
            command.CommandText = """
                select id from characters where moved_away_at is null;
                select id, definition_id, quantity::bigint from item_instances;
                select coalesce(sum(currency), 0)::bigint from characters;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var characters = new List<Guid>();
            while (await reader.ReadAsync(cancellationToken))
            {
                characters.Add(reader.GetGuid(0));
            }

            await reader.NextResultAsync(cancellationToken);
            var items = new List<ShardsHeldItem>();
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(new ShardsHeldItem(reader.GetGuid(0), reader.GetString(1), reader.GetInt64(2)));
            }

            await reader.NextResultAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            holdings[groupId] = new ShardsGroupHoldings(characters, items, reader.GetInt64(0));
        }

        return holdings;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var (_, _, source) in games)
        {
            await source.DisposeAsync();
        }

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
