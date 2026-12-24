using System.Text.Json;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.DirectoryService.Database;

internal enum ImportMode
{
    Import,

    // Says what an import would do, and changes nothing.
    Plan,

    // Moves the old tables of a game that this directory took in aside without comparing them, for
    // a game database that was put back to a moment from before the import.
    KeepDirectory
}

// What the import did or would do, one line each. Refusal says why it did nothing.
internal sealed record ImportReport(IReadOnlyList<string> Lines, string? Refusal = null);

// Takes the directory's tables of a game from before the directory had a database of its own, once,
// while the game is stopped, as docs/GAME_SERVICE_MODULES.md describes under The Import Of A Game. It
// copies every row in a transaction of the directory, compares both sides, and moves the old tables
// out of GameService's way in a transaction of the game. Only then does it commit, first the directory
// and then the game, so whatever fails before leaves both as they were. It may stop anywhere and run
// again: a copy that was committed is known by its row in directory_imports, with a sum of what came.
// Then it compares the game with that and moves the old tables, whatever the directory did since.
//
// It holds the operation lock of the directory's database, so no DirectoryService starts and no
// second import runs meanwhile.
internal sealed class GameDatabaseImport(
    PlatformOptions options,
    ServicePeers peers,
    DatabaseMigrationRunner migrationRunner)
{
    // The schema that keeps the old tables until GameService's next migration drops them.
    public const string MovedSchema = "moved_to_directory";

    // The last migration of GameService that still kept the directory's tables.
    public const string LastSharedMigration = "202612251511_play_login_index";

    // A table comes after those that it refers to.
    public static readonly IReadOnlyList<string> Tables =
    [
        "accounts",
        "account_sessions",
        "account_characters",
        "account_character_previews",
        "account_notes",
        "account_plays",
        "character_moves",
        "character_holds",
        "closed_databases",
        "shard_group_contacts",
        "shard_group_reports",
        "social_tickets",
        "social_block_filters",
        "social_account_changes"
    ];

    // Readers remember numbers of these, so they go on where they were.
    public static readonly IReadOnlyList<string> Sequences =
    [
        "account_facts_revisions",
        "social_tickets_generation_seq",
        "social_account_changes_revision_seq"
    ];

    private const string MovedAside =
        $"The old tables of the game database are in the schema {MovedSchema} until GameService's next migration drops them.";

    // Both sides have these inside their transactions. A row reads the same whatever each database
    // is set to, and a side that waits for the other is not given up.
    private const string TransactionSettings = """
        set local time zone 'UTC';
        set local datestyle = 'ISO, YMD';
        set local intervalstyle = 'postgres';
        set local bytea_output = 'hex';
        set local idle_in_transaction_session_timeout = 0;
        """;

    // The caller has checked that the directory's schema is current.
    public async Task<ImportReport> RunAsync(
        string gameConnectionString,
        ImportMode mode,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameConnectionString);
        if (mode == ImportMode.Plan)
        {
            return await RunOnceAsync(gameConnectionString, mode, cancellationToken);
        }

        await using var operation = await migrationRunner.HoldOperationLockAsync(cancellationToken);
        try
        {
            await peers.EnsureAloneAsync("the import fills the directory's database", cancellationToken);
            return await RunOnceAsync(gameConnectionString, mode, cancellationToken);
        }
        catch (ServicePeerException exception)
        {
            return Refuse(exception.Message);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return Refuse("somebody still uses the directory's tables or their sequences in the game database. Stop the game first");
        }
    }

    private async Task<ImportReport> RunOnceAsync(
        string gameConnectionString,
        ImportMode mode,
        CancellationToken cancellationToken)
    {
        var planOnly = mode == ImportMode.Plan;

        // Neither side is a pooled connection, and neither gives up a statement that takes long.
        await using var game = await OpenAsync(
            gameConnectionString, "Mmorpg.DirectoryService.Import", cancellationToken);
        await using var target = await OpenAsync(
            options.PostgresConnectionString, applicationName: null, cancellationToken);
        if (await IsSameDatabaseAsync(game, target, cancellationToken))
        {
            return Refuse("the game database and the directory's database are the same one");
        }

        await using var gameTransaction = await game.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(game, gameTransaction, TransactionSettings, cancellationToken);
        await using var transaction = await target.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(target, transaction, TransactionSettings, cancellationToken);

        if (!await HasTableAsync(game, gameTransaction, "public.schema_migrations", cancellationToken))
        {
            return Refuse("the game database has no migration history, so it is no database of GameService");
        }

        var origin = await ReadOriginAsync(game, gameTransaction, cancellationToken);
        var earlier = await ReadImportAsync(target, transaction, cancellationToken);
        if (!await HasTableAsync(game, gameTransaction, "public.accounts", cancellationToken))
        {
            // Only the directory that took this game in may say that it is done.
            if (earlier?.Game == origin)
            {
                return new ImportReport(["This directory took in this game before, so there is nothing to import."]);
            }

            return Refuse(await HasTableAsync(game, gameTransaction, $"{MovedSchema}.accounts", cancellationToken)
                ? "the tables of this game were already taken in by a directory with another database"
                : "the game database has no tables of the directory, and this directory has taken nothing in from it");
        }

        if (await FindRefusalAsync(game, gameTransaction, cancellationToken) is { } refusal)
        {
            return Refuse(refusal);
        }

        if (!planOnly)
        {
            // Nobody is connected, so a lock that is not free belongs to someone who should not be here.
            // A service that connected in between has to wait, and is found.
            await ExecuteAsync(game, gameTransaction, "set local lock_timeout = '5s';", cancellationToken);
            await ExecuteAsync(
                game,
                gameTransaction,
                $"lock table {string.Join(", ", Tables)}, characters in access exclusive mode;",
                cancellationToken);
            if (await FindServicesAsync(game, gameTransaction, cancellationToken) is { } late)
            {
                return Refuse(late);
            }
        }

        if (earlier is not null && earlier.Game != origin)
        {
            return Refuse($"this directory already took in the game database {earlier.Game.Name}, and it takes in one");
        }

        if (mode == ImportMode.KeepDirectory)
        {
            if (earlier is null)
            {
                return Refuse("this directory has not taken this game in, so it has nothing to keep");
            }

            await MoveAsideAsync(game, gameTransaction, cancellationToken);
            await gameTransaction.CommitAsync(cancellationToken);
            return new ImportReport(
                ["The directory keeps what it has. The old tables of the game database were not compared.", MovedAside]);
        }

        if (earlier is not null && planOnly)
        {
            return new ImportReport(
                ["An earlier import copied every row. Only the old tables are left to compare and move aside."]);
        }

        if (earlier is null && await FindRowsAsync(target, transaction, cancellationToken) is { } table)
        {
            return Refuse($"the directory already has rows in {table}, and the import never mixes two games");
        }

        foreach (var name in Tables)
        {
            if (await FindDifferenceAsync(game, gameTransaction, target, transaction, name, cancellationToken) is { } difference)
            {
                return Refuse(difference);
            }
        }

        // An import that stopped before its last step did not keep the entries that it made in the
        // old table, so it makes the same ones again.
        var lines = new List<string>();
        var contents = new Dictionary<string, TableContent>(StringComparer.Ordinal);
        var unregistered = await RegisterCharactersAsync(game, gameTransaction, planOnly, cancellationToken);
        if (unregistered > 0)
        {
            lines.Add($"characters from before the directory that get an entry: {unregistered}");
        }

        foreach (var name in Tables)
        {
            var columns = await ReadColumnListAsync(target, transaction, name, cancellationToken);
            var before = await ReadContentAsync(game, gameTransaction, name, columns, cancellationToken);
            contents[name] = before;
            lines.Add($"{name}: {before.Rows}");
            if (planOnly)
            {
                continue;
            }

            if (earlier is not null)
            {
                if (earlier.Contents.GetValueOrDefault(name) != before)
                {
                    return Refuse(
                        $"an earlier import copied every row, and {name} of the game database is not what came then. "
                            + "Either an older GameService ran since, or the database was put back to an earlier moment. "
                            + "If nothing in it is newer than the import, import --keep-directory moves the old tables aside");
                }

                continue;
            }

            await CopyAsync(game, target, name, columns, cancellationToken);
            var after = await ReadContentAsync(target, transaction, name, columns, cancellationToken);
            if (before != after)
            {
                return Refuse(
                    $"{name} is not the same on both sides after the copy: {before.Rows} rows in the game database "
                        + $"and {after.Rows} in the directory");
            }
        }

        if (planOnly)
        {
            return new ImportReport(lines);
        }

        await MoveAsideAsync(game, gameTransaction, cancellationToken);
        if (earlier is null)
        {
            // No rollback takes a sequence back, so nothing that can wait or fail comes after them.
            foreach (var sequence in Sequences)
            {
                await CopySequenceAsync(game, gameTransaction, target, transaction, sequence, cancellationToken);
            }

            await target.ExecuteAsync(new CommandDefinition(
                """
                insert into directory_imports (game_database, game_database_began_at, contents)
                values (@Name, @BeganAt, @Contents::jsonb);
                """,
                new { origin.Name, origin.BeganAt, Contents = JsonSerializer.Serialize(contents) },
                transaction,
                cancellationToken: cancellationToken));
        }
        else
        {
            lines.Insert(0, "An earlier import copied every row, and the game has not changed since.");
        }

        // Only a stop between the two commits leaves work for another run.
        await transaction.CommitAsync(cancellationToken);
        await gameTransaction.CommitAsync(cancellationToken);
        lines.Add(MovedAside);
        return new ImportReport(lines);
    }

    private static ImportReport Refuse(string reason) => new([], reason);

    private static async Task<NpgsqlConnection> OpenAsync(
        string connectionString,
        string? applicationName,
        CancellationToken cancellationToken)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false, CommandTimeout = 0 };
        if (applicationName is not null)
        {
            builder.ApplicationName = applicationName;
        }

        var connection = new NpgsqlConnection(builder.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    // A copy of either database on the same server is another database.
    private static async Task<bool> IsSameDatabaseAsync(
        NpgsqlConnection game,
        NpgsqlConnection target,
        CancellationToken cancellationToken)
    {
        // An advisory lock is per database, so the second connection gets it unless both are in one.
        const string sql = "select pg_try_advisory_lock(7104202612260900);";
        await game.ExecuteScalarAsync<bool>(new CommandDefinition(sql, cancellationToken: cancellationToken));
        var isOther = await target.ExecuteScalarAsync<bool>(new CommandDefinition(sql, cancellationToken: cancellationToken));
        if (isOther)
        {
            await target.ExecuteAsync(new CommandDefinition(
                "select pg_advisory_unlock(7104202612260900);", cancellationToken: cancellationToken));
        }

        return !isOther;
    }

    private static async Task<string?> FindRefusalAsync(
        NpgsqlConnection game,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        if (!await game.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select exists (select 1 from schema_migrations where id = @LastSharedMigration);",
            new { LastSharedMigration },
            transaction,
            cancellationToken: cancellationToken)))
        {
            return $"the game database is older than {LastSharedMigration}. Run GameService's migrate command first";
        }

        if (!await game.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select has_database_privilege(current_database(), 'create');",
            transaction: transaction,
            cancellationToken: cancellationToken)))
        {
            return "its role may not create a schema in the game database, and the old tables have to move to one";
        }

        return await FindServicesAsync(game, transaction, cancellationToken);
    }

    private static Task<bool> HasTableAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string table,
        CancellationToken cancellationToken)
    {
        return connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select to_regclass(@Table) is not null;",
            new { Table = table },
            transaction,
            cancellationToken: cancellationToken));
    }

    // Every service names its connections, as ServicePeers describes.
    private static async Task<string?> FindServicesAsync(
        NpgsqlConnection game,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        // Without this a transaction sees who was connected when it first asked.
        await ExecuteAsync(game, transaction, "select pg_stat_clear_snapshot();", cancellationToken);
        var services = (await game.QueryAsync<string>(new CommandDefinition(
            """
            select distinct application_name
            from pg_stat_activity
            where datname = current_database()
              and pid <> pg_backend_pid()
              and starts_with(application_name, 'Mmorpg.')
            order by application_name;
            """,
            transaction: transaction,
            cancellationToken: cancellationToken))).ToArray();
        return services.Length == 0
            ? null
            : $"these services still use the game database: {string.Join(", ", services)}. Stop the game first";
    }

    // The first table of the directory that is not empty.
    private static async Task<string?> FindRowsAsync(
        NpgsqlConnection target,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        foreach (var table in Tables)
        {
            if (await target.ExecuteScalarAsync<bool>(new CommandDefinition(
                $"select exists (select 1 from {table});",
                transaction: transaction,
                cancellationToken: cancellationToken)))
            {
                return table;
            }
        }

        return null;
    }

    // Which game a database holds: its name, and the moment of its first migration, which nothing
    // changes afterwards.
    private static Task<GameOrigin> ReadOriginAsync(
        NpgsqlConnection game,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        return game.QuerySingleAsync<GameOrigin>(new CommandDefinition(
            """
            select current_database()::text as "Name", min(applied_at) as "BeganAt"
            from schema_migrations;
            """,
            transaction: transaction,
            cancellationToken: cancellationToken));
    }

    private static async Task<EarlierImport?> ReadImportAsync(
        NpgsqlConnection target,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        var row = await target.QuerySingleOrDefaultAsync<(string Name, DateTime BeganAt, string Contents)?>(
            new CommandDefinition(
                "select game_database, game_database_began_at, contents::text from directory_imports;",
                transaction: transaction,
                cancellationToken: cancellationToken));
        return row is var (name, beganAt, contents)
            ? new EarlierImport(
                new GameOrigin(name, beganAt),
                JsonSerializer.Deserialize<Dictionary<string, TableContent>>(contents)!)
            : null;
    }

    // Both databases must describe the table alike, or the copy could leave something out.
    private static async Task<string?> FindDifferenceAsync(
        NpgsqlConnection game,
        NpgsqlTransaction gameTransaction,
        NpgsqlConnection target,
        NpgsqlTransaction transaction,
        string table,
        CancellationToken cancellationToken)
    {
        var before = await ReadColumnsAsync(game, gameTransaction, table, cancellationToken);
        var after = await ReadColumnsAsync(target, transaction, table, cancellationToken);
        var difference = before.Except(after).Concat(after.Except(before)).FirstOrDefault();
        return difference is null ? null : $"{table} has another column {difference} in one of the databases";
    }

    private static async Task<IReadOnlyList<string>> ReadColumnsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string table,
        CancellationToken cancellationToken)
    {
        return (await connection.QueryAsync<string>(new CommandDefinition(
            """
            select attname || ' ' || format_type(atttypid, atttypmod) || case when attnotnull then ' not null' else '' end
            from pg_attribute
            where attrelid = to_regclass('public.' || @Table) and attnum > 0 and not attisdropped
            order by attname;
            """,
            new { Table = table },
            transaction,
            cancellationToken: cancellationToken))).ToArray();
    }

    private static Task<string> ReadColumnListAsync(
        NpgsqlConnection target,
        NpgsqlTransaction transaction,
        string table,
        CancellationToken cancellationToken)
    {
        return target.ExecuteScalarAsync<string>(new CommandDefinition(
            """
            select string_agg(quote_ident(attname), ', ' order by attnum)
            from pg_attribute
            where attrelid = to_regclass('public.' || @Table) and attnum > 0 and not attisdropped;
            """,
            new { Table = table },
            transaction,
            cancellationToken: cancellationToken))!;
    }

    // A game that skipped the release that gave every character its entry gets the missing ones
    // here, in the old table, so they are copied and compared like every other row. A plan counts them.
    private static Task<int> RegisterCharactersAsync(
        NpgsqlConnection game,
        NpgsqlTransaction transaction,
        bool planOnly,
        CancellationToken cancellationToken)
    {
        const string missing = "from characters where not exists (select 1 from account_characters entry where entry.id = characters.id)";
        return planOnly
            ? game.ExecuteScalarAsync<int>(new CommandDefinition(
                $"select count(*)::int {missing};", transaction: transaction, cancellationToken: cancellationToken))
            : game.ExecuteAsync(new CommandDefinition(
                $"""
                insert into account_characters (
                    id, account_id, name, normalized_name, home_group, home_number, created_at, deleted_at)
                select id, account_id, name, normalized_name, @HomeGroup, 1, created_at, deleted_at
                {missing};
                """,
                new { HomeGroup = ShardGroups.First },
                transaction,
                cancellationToken: cancellationToken));
    }

    // How many rows the table has, and a sum over the hash of each, which no order of the rows
    // changes.
    private static async Task<TableContent> ReadContentAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string table,
        string columns,
        CancellationToken cancellationToken)
    {
        return await connection.QuerySingleAsync<TableContent>(new CommandDefinition(
            $"""
            select count(*) as "Rows",
                   coalesce(sum(('x' || left(md5(row({columns})::text), 15))::bit(60)::bigint), 0)::text as "Hash"
            from {table};
            """,
            transaction: transaction,
            cancellationToken: cancellationToken));
    }

    private static async Task CopyAsync(
        NpgsqlConnection game,
        NpgsqlConnection target,
        string table,
        string columns,
        CancellationToken cancellationToken)
    {
        await using var from = await game.BeginRawBinaryCopyAsync(
            $"copy {table} ({columns}) to stdout (format binary)", cancellationToken);
        await using var to = await target.BeginRawBinaryCopyAsync(
            $"copy {table} ({columns}) from stdin (format binary)", cancellationToken);
        try
        {
            await from.CopyToAsync(to, cancellationToken);
        }
        catch
        {
            // Without this the copy would end as if everything had come.
            await to.CancelAsync();
            throw;
        }
    }

    // The game's sequences have moved aside with their tables by now.
    private static async Task CopySequenceAsync(
        NpgsqlConnection game,
        NpgsqlTransaction gameTransaction,
        NpgsqlConnection target,
        NpgsqlTransaction transaction,
        string sequence,
        CancellationToken cancellationToken)
    {
        var (lastValue, isCalled) = await game.QuerySingleAsync<(long LastValue, bool IsCalled)>(new CommandDefinition(
            $"select last_value, is_called from {MovedSchema}.{sequence};",
            transaction: gameTransaction,
            cancellationToken: cancellationToken));
        await target.ExecuteAsync(new CommandDefinition(
            "select setval(@Sequence::regclass, @LastValue, @IsCalled);",
            new { Sequence = sequence, LastValue = lastValue, IsCalled = isCalled },
            transaction,
            cancellationToken: cancellationToken));
    }

    // GameService's next migration refuses while these tables are where they were, so it can never
    // drop what nobody copied.
    private static async Task MoveAsideAsync(
        NpgsqlConnection game,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(game, transaction, $"create schema if not exists {MovedSchema};", cancellationToken);
        foreach (var table in Tables)
        {
            await ExecuteAsync(game, transaction, $"alter table public.{table} set schema {MovedSchema};", cancellationToken);
        }

        await ExecuteAsync(
            game,
            transaction,
            $"alter sequence public.account_facts_revisions set schema {MovedSchema};",
            cancellationToken);
    }

    private static Task<int> ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        return connection.ExecuteAsync(new CommandDefinition(
            sql, transaction: transaction, cancellationToken: cancellationToken));
    }

    private sealed record GameOrigin(string Name, DateTime BeganAt);

    private sealed record EarlierImport(GameOrigin Game, IReadOnlyDictionary<string, TableContent> Contents);

    private sealed record TableContent(long Rows, string Hash);
}
