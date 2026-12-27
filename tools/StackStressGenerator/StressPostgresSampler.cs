using System.Globalization;
using Mmorpg.GameService.Characters;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Platform.Audit;
using Npgsql;

namespace Mmorpg.Tools.StackStressGenerator;

public sealed record StressPostgresSummary(
    string Database,
    int Samples,
    int InitialConnections,
    int MaximumConnections,
    int FinalConnections,
    int MaximumActiveConnections,
    int MaximumWaitingConnections,
    int MaximumIdleInTransactionConnections,
    int MaximumActiveSimulationSessions,
    int MaximumExpiredUnreleasedSimulationSessions,
    double MinimumActiveSessionLeaseHeadroomMilliseconds,
    long SimulationSessionRowsInserted,
    long SimulationSessionRowsUpdated,
    long CommittedTransactions,
    long RolledBackTransactions,
    long RowsInserted,
    long RowsUpdated,
    long RowsDeleted,
    long TemporaryFiles,
    long TemporaryBytes,
    long Deadlocks,
    double BlockReadMilliseconds,
    double BlockWriteMilliseconds,
    StressItemInvariantSummary? ItemInvariants)
{
    // DirectoryService's own database, or null for a report from before it had one.
    public StressDirectoryPostgresSummary? Directory { get; init; }

    public long DeadlocksOfBoth => Deadlocks + (Directory?.Deadlocks ?? 0);
}

// The fixture quantities that a workload expects at the end of a run, and GameService's economy
// audit over the whole database, the same checks that the service runs.
public sealed record StressItemInvariantSummary(
    long ExpectedLootQuantity,
    long ActualLootQuantity,
    long ExpectedInventoryItemQuantity,
    long ActualInventoryItemQuantity,
    StressEconomyAuditSummary Audit)
{
    public long Violations =>
        (ExpectedLootQuantity == ActualLootQuantity ? 0 : 1)
        + (ExpectedInventoryItemQuantity == ActualInventoryItemQuantity ? 0 : 1)
        + Audit.Violations;

    // Nothing was violated, and every check of the audit ran.
    public bool Hold => Violations == 0 && Audit.Ran;
}

// One run of the economy audit: its outcome, its violations, and what every check found, with
// examples by id.
public sealed record StressEconomyAuditSummary(
    string Outcome,
    long Violations,
    double DurationMilliseconds,
    string? Error,
    IReadOnlyList<StressEconomyAuditCheck> Checks)
{
    public bool Ran => Error is null && Checks.All(check => check.Error is null);

    public IReadOnlyList<StressEconomyAuditCheck> ViolatedChecks =>
        Checks.Where(check => check.Violations > 0).ToArray();

    public static StressEconomyAuditSummary From(AuditReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new StressEconomyAuditSummary(
            AuditReportWriter.OutcomeName(report.Outcome),
            report.Violations,
            report.Duration.TotalMilliseconds,
            report.Error,
            report.Checks.Select(check => new StressEconomyAuditCheck(
                check.Id,
                check.Examined,
                check.Violations,
                check.Duration.TotalMilliseconds,
                check.Error,
                check.Examples.Select(AuditReportWriter.FormatExample).ToArray())).ToArray());
    }

    // The violated checks with their counts, and the checks that could not run.
    public string Describe()
    {
        var parts = new List<string>
        {
            Violations == 0
                ? $"economy audit {Outcome} over {Checks.Count} checks"
                : "economy audit violations: " + string.Join(", ", ViolatedChecks.Select(check => $"{check.Id} {check.Violations}"))
        };
        var failed = Checks
            .Where(check => check.Error is not null)
            .Select(check => $"{check.Id} ({check.Error})")
            .ToArray();
        if (failed.Length > 0)
        {
            parts.Add("could not run: " + string.Join(", ", failed));
        }

        if (Error is not null)
        {
            parts.Add("the audit stopped: " + Error);
        }

        return string.Join("; ", parts);
    }
}

public sealed record StressEconomyAuditCheck(
    string Id,
    long Examined,
    long Violations,
    double DurationMilliseconds,
    string? Error,
    IReadOnlyList<string> Examples);

// The read-only sampler of the two disposable databases. Once a second it reads their statistics
// and the simulation sessions; every report interval it runs the drift checks of the game's; at
// both ends of the steady interval it counts every table; after the run it checks the accounts, the
// fixture quantities and runs GameService's economy audit. It keeps the first and last sample and
// running extremes, not the samples, so a long run does not grow the generator's memory.
public sealed class StressPostgresSampler : IAsyncDisposable
{
    // The application name of the sampler's own connections, which the drift checks leave out
    // of the connections GameService uses.
    public const string ApplicationName = "stack-stress-sampler";

    // A worker renews the one lease of its simulation sessions with its registry heartbeat every
    // 10 seconds, so a session with less lease left missed many renewals.
    public const double LeaseExpiryThresholdSeconds = 10d;

    // When the lease of a session ends: with its worker's lease of the same epoch. Null for a
    // session whose lease was replaced or taken away.
    private const string SessionLeases = """
        with session_leases as (
            select s.id, w.session_lease_expires_at as expires_at
            from character_simulation_sessions s
            left join simulation_workers w
                on w.id = s.simulation_worker_id
               and w.session_lease_epoch = s.session_lease_epoch
            where s.released_at is null)
        """;

    // GameService's operation kind of a player death, the only kind a death event holds.
    public const string DeathOperationKind = "process_player_death";

    // Counting every table must stay cheap; a statement that takes longer fails the run instead
    // of holding it.
    private const int TableCountTimeoutSeconds = 60;

    // The economy audit after a run: no operation may still be pending, and three examples of
    // each violated check are enough to start looking.
    public static readonly AuditOptions EconomyAuditOptions = AuditOptions.Default with
    {
        PendingOperationAge = TimeSpan.Zero,
        ExampleLimit = 3
    };

    private readonly NpgsqlDataSource dataSource;

    // Null for the database of a second Shard Group, whose directory the first one's sampler reads.
    private readonly StressDirectorySampler? directory;
    private readonly string expectedDatabase;
    private readonly string workerId;
    private readonly double? retentionWindowSeconds;
    private readonly StressDriftAccumulator steadyDrift;
    private readonly object driftGate = new();
    private PostgresSample? first;
    private PostgresSample? last;
    private int samples;
    private int maximumConnections;
    private int maximumActiveConnections;
    private int maximumWaitingConnections;
    private int maximumIdleInTransactionConnections;
    private int maximumActiveSessions;
    private int maximumExpiredUnreleasedSessions;
    private double? minimumLeaseHeadroomMilliseconds;
    private bool steady;
    private StressItemInvariantSummary? itemInvariants;

    private StressPostgresSampler(
        NpgsqlDataSource dataSource,
        StressDirectorySampler? directory,
        string expectedDatabase,
        string workerId,
        double? workerHeartbeatTimeoutSeconds,
        int? databasePoolSize,
        double? retentionWindowSeconds)
    {
        this.dataSource = dataSource;
        this.directory = directory;
        this.expectedDatabase = expectedDatabase;
        this.workerId = workerId;
        this.retentionWindowSeconds = retentionWindowSeconds;
        steadyDrift = new StressDriftAccumulator(LeaseExpiryThresholdSeconds, workerHeartbeatTimeoutSeconds, databasePoolSize);
    }

    public static StressPostgresSampler Create(
        string connectionString,
        string confirmedDisposableDatabase,
        string directoryConnectionString,
        string confirmedDisposableDirectoryDatabase,
        string workerId = "local-simulation-worker-2",
        double? workerHeartbeatTimeoutSeconds = null,
        int? databasePoolSize = null,
        double? retentionWindowSeconds = null)
    {
        var builder = ValidateConnectionString(
            connectionString,
            confirmedDisposableDatabase);
        builder.ApplicationName = ApplicationName;
        var directory = StressDirectorySampler.Create(directoryConnectionString, confirmedDisposableDirectoryDatabase);
        return new StressPostgresSampler(
            NpgsqlDataSource.Create(builder.ConnectionString),
            directory,
            builder.Database!,
            workerId,
            workerHeartbeatTimeoutSeconds,
            databasePoolSize,
            retentionWindowSeconds);
    }

    // The database of the second Shard Group.
    public static StressPostgresSampler CreateSecondGroup(
        StressSecondGroupOptions group,
        string workerId,
        double? workerHeartbeatTimeoutSeconds,
        int? databasePoolSize)
    {
        ArgumentNullException.ThrowIfNull(group);
        var builder = ValidateConnectionString(
            group.PostgresConnectionString,
            group.ConfirmedDisposableDatabase,
            "--confirm-disposable-second-group-database");
        builder.ApplicationName = ApplicationName;
        return new StressPostgresSampler(
            NpgsqlDataSource.Create(builder.ConnectionString),
            null,
            builder.Database!,
            workerId,
            workerHeartbeatTimeoutSeconds,
            databasePoolSize,
            null);
    }

    public static NpgsqlConnectionStringBuilder ValidateConnectionString(
        string connectionString,
        string confirmedDisposableDatabase,
        string confirmation = "--confirm-disposable-database")
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new StressGeneratorOptionException(
                "The full-stack PostgreSQL connection string cannot be empty.");
        }

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException exception)
        {
            throw new StressGeneratorOptionException(
                $"The full-stack PostgreSQL connection string is invalid: {exception.Message}");
        }

        if (string.IsNullOrWhiteSpace(builder.Database)
            || string.IsNullOrWhiteSpace(builder.Host))
        {
            throw new StressGeneratorOptionException(
                "The full-stack PostgreSQL connection string must include host and database.");
        }

        var host = builder.Host.Trim();
        if (!string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
            && !string.Equals(host, "::1", StringComparison.Ordinal))
        {
            throw new StressGeneratorOptionException(
                "Full-stack PostgreSQL must use a loopback host.");
        }

        var database = builder.Database.Trim();
        if (!database.Contains("stress", StringComparison.OrdinalIgnoreCase)
            && !database.Contains("test", StringComparison.OrdinalIgnoreCase))
        {
            throw new StressGeneratorOptionException(
                "The disposable PostgreSQL database name must contain 'stress' or 'test'.");
        }

        if (!string.Equals(
                database,
                confirmedDisposableDatabase?.Trim(),
                StringComparison.Ordinal))
        {
            throw new StressGeneratorOptionException(
                $"{confirmation} must exactly match the PostgreSQL database name.");
        }

        return builder;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await RequireEmptyDatabaseAsync(connection, expectedDatabase, "characters", "GameService", cancellationToken);
        if (directory is not null)
        {
            await directory.InitializeAsync(cancellationToken);
        }

        await SampleAsync(cancellationToken);
    }

    // Refuses a database that is not the confirmed one, that its service has not migrated, or that
    // already holds something of a run.
    internal static async Task RequireEmptyDatabaseAsync(
        NpgsqlConnection connection,
        string expectedDatabase,
        string table,
        string service,
        CancellationToken cancellationToken)
    {
        await using var databaseCommand = connection.CreateCommand();
        databaseCommand.CommandText = "select current_database(), to_regclass('public.' || @Table)::text;";
        databaseCommand.Parameters.AddWithValue("Table", table);
        await using (var reader = await databaseCommand.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            if (!string.Equals(reader.GetString(0), expectedDatabase, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"PostgreSQL connected to '{reader.GetString(0)}', expected disposable database '{expectedDatabase}'.");
            }

            if (reader.IsDBNull(1))
            {
                throw new InvalidOperationException(
                    $"The disposable database '{expectedDatabase}' has not been initialized by {service}.");
            }
        }

        await using var countCommand = connection.CreateCommand();
        countCommand.CommandText = $"select count(*) from {table};";
        var rows = Convert.ToInt64(
            await countCommand.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
        if (rows != 0)
        {
            throw new InvalidOperationException(
                $"The disposable database '{expectedDatabase}' already contains {rows} {table}. Recreate the stress stack before running.");
        }
    }

    public async Task SampleAsync(CancellationToken cancellationToken)
    {
        if (directory is not null)
        {
            await directory.SampleAsync(cancellationToken);
        }

        const string sql = SessionLeases + """

            select d.datname,
                   d.numbackends::integer,
                   d.xact_commit,
                   d.xact_rollback,
                   d.tup_inserted,
                   d.tup_updated,
                   d.tup_deleted,
                   d.temp_files,
                   d.temp_bytes,
                   d.deadlocks,
                   d.blk_read_time,
                   d.blk_write_time,
                   (select count(*)::integer
                    from pg_stat_activity a
                    where a.datname = current_database()
                      and a.state = 'active') as active_connections,
                   (select count(*)::integer
                    from pg_stat_activity a
                    where a.datname = current_database()
                      and a.state = 'active'
                      and a.wait_event is not null) as waiting_connections,
                   (select count(*)::integer
                    from pg_stat_activity a
                    where a.datname = current_database()
                      and a.state = 'idle in transaction') as idle_in_transaction_connections,
                   (select count(*)::integer
                    from session_leases s
                    where s.expires_at > now()) as active_simulation_sessions,
                   (select count(*)::integer
                    from session_leases s
                    where s.expires_at is null
                       or s.expires_at <= now()) as expired_unreleased_simulation_sessions,
                   (select coalesce(
                               min(extract(epoch from (s.expires_at - now())) * 1000.0),
                               0.0)::double precision
                    from session_leases s
                    where s.expires_at > now()) as minimum_session_lease_headroom_ms,
                   (select coalesce(t.n_tup_ins, 0)
                    from pg_stat_user_tables t
                    where t.relname = 'character_simulation_sessions') as simulation_session_rows_inserted,
                   (select coalesce(t.n_tup_upd, 0)
                    from pg_stat_user_tables t
                    where t.relname = 'character_simulation_sessions') as simulation_session_rows_updated
            from pg_stat_database d
            where d.datname = current_database();
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException(
                "PostgreSQL did not return statistics for the disposable database.");
        }

        Add(new PostgresSample(
            reader.GetString(0),
            reader.GetInt32(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetInt64(4),
            reader.GetInt64(5),
            reader.GetInt64(6),
            reader.GetInt64(7),
            reader.GetInt64(8),
            reader.GetInt64(9),
            reader.GetDouble(10),
            reader.GetDouble(11),
            reader.GetInt32(12),
            reader.GetInt32(13),
            reader.GetInt32(14),
            reader.GetInt32(15),
            reader.GetInt32(16),
            reader.GetDouble(17),
            reader.GetInt64(18),
            reader.GetInt64(19)));
    }

    // The drift checks: the sessions against the bots that hold or may hold one, the sessions
    // close to the end of their lease, the age of the worker's registry heartbeat, the pending
    // item operations, the connections GameService holds and uses, and the oldest open
    // transaction that waits idle. Within the steady interval the worst of each is kept.
    public async Task<StressDriftSample> SampleDriftAsync(int botsHoldingSession, int botsThatMayHoldSession, CancellationToken cancellationToken)
    {
        const string sql = SessionLeases + """

            select (select count(*)::integer
                    from session_leases s
                    where s.expires_at > now()) as active_sessions,
                   (select count(*)::integer
                    from session_leases s
                    where s.expires_at > now()
                      and s.expires_at <= now() + make_interval(secs => @Threshold)) as near_expiry,
                   (select min(extract(epoch from (s.expires_at - now())))::double precision
                    from session_leases s
                    where s.expires_at > now()) as lease_headroom_seconds,
                   (select extract(epoch from (now() - w.last_heartbeat_at))::double precision
                    from simulation_workers w
                    where w.id = @WorkerId) as worker_heartbeat_age_seconds,
                   (select count(*)::integer
                    from item_operations o
                    where o.status = 'pending') as pending_item_operations,
                   (select count(*)::integer
                    from pg_stat_activity a
                    where a.datname = current_database()
                      and a.backend_type = 'client backend'
                      and a.application_name is distinct from @Sampler) as service_connections,
                   (select count(*)::integer
                    from pg_stat_activity a
                    where a.datname = current_database()
                      and a.backend_type = 'client backend'
                      and a.application_name is distinct from @Sampler
                      and a.state is distinct from 'idle') as service_connections_in_use,
                   (select coalesce(max(extract(epoch from (now() - a.state_change))), 0)::double precision
                    from pg_stat_activity a
                    where a.datname = current_database()
                      and a.state in ('idle in transaction', 'idle in transaction (aborted)')) as oldest_idle_in_transaction_seconds,
                   -- The retention lag of item operations as GameService's task measures it: the
                   -- completed operations past the window that no death event holds, without
                   -- the operations of deaths, which become due only when their death event
                   -- leaves and so tell no lag by their age.
                   (select coalesce(
                               extract(epoch from (now() - min(o.completed_at))) - @RetentionWindow,
                               0)::double precision
                    from item_operations o
                    where @RetentionWindow >= 0
                      and o.completed_at < now() - make_interval(secs => @RetentionWindow)
                      and o.operation_kind <> @DeathOperationKind
                      and not exists (
                          select 1
                          from death_events d
                          where d.operation_id = o.operation_id)) as retention_lag_seconds;
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("Threshold", LeaseExpiryThresholdSeconds);
        command.Parameters.AddWithValue("WorkerId", workerId);
        command.Parameters.AddWithValue("Sampler", ApplicationName);
        command.Parameters.AddWithValue("RetentionWindow", retentionWindowSeconds ?? -1d);
        command.Parameters.AddWithValue("DeathOperationKind", DeathOperationKind);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("PostgreSQL did not return the drift checks.");
        }

        var sample = new StressDriftSample(
            DateTime.UtcNow,
            botsHoldingSession,
            botsThatMayHoldSession,
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.IsDBNull(2) ? null : reader.GetDouble(2),
            reader.IsDBNull(3) ? null : reader.GetDouble(3),
            reader.GetInt32(4),
            reader.GetInt32(5),
            reader.GetInt32(6),
            reader.GetDouble(7))
        {
            RetentionLagSeconds = retentionWindowSeconds is null ? null : Math.Max(0d, reader.GetDouble(8))
        };
        lock (driftGate)
        {
            if (steady)
            {
                steadyDrift.Add(sample);
            }
        }

        return sample;
    }

    // The tables of both databases, those of the directory behind its prefix.
    public async Task<StressTableSnapshot> CountTablesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var game = await CountTablesAsync(connection, cancellationToken);
        if (directory is null)
        {
            return game;
        }

        var accounts = await directory.CountTablesAsync(cancellationToken);
        return new StressTableSnapshot(
            accounts.TakenAt,
            game.Milliseconds + accounts.Milliseconds,
            [.. game.Tables, .. accounts.Tables],
            game.ItemResultBytes);
    }

    // Every user table's exact row count and total size. The disposable database of a run
    // holds at most a few hundred thousand rows per table, so an exact count is cheap, unlike the
    // estimate of the statistics, which only an ANALYZE would make exact.
    internal static async Task<StressTableSnapshot> CountTablesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        const string sql = """
            select n.nspname || '.' || c.relname,
                   (xpath('/row/count/text()',
                          query_to_xml(format('select count(*) from %I.%I', n.nspname, c.relname), false, true, '')))[1]::text::bigint,
                   pg_total_relation_size(c.oid)
            from pg_class c
            join pg_namespace n on n.oid = c.relnamespace
            where c.relkind in ('r', 'p')
              and n.nspname not in ('pg_catalog', 'information_schema')
              and n.nspname not like 'pg_toast%'
            order by 1;
            """;

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = TableCountTimeoutSeconds;
        var tables = new List<StressTableSize>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var name = reader.GetString(0);
                tables.Add(new StressTableSize(
                    name.StartsWith("public.", StringComparison.Ordinal) ? name["public.".Length..] : name,
                    reader.GetInt64(1),
                    reader.GetInt64(2)));
            }
        }

        var resultBytes = 0L;
        if (tables.Any(table => table.Table == "item_operations"))
        {
            await using var results = connection.CreateCommand();
            results.CommandText = "select coalesce(sum(pg_column_size(result_payload)), 0)::bigint from item_operations;";
            results.CommandTimeout = TableCountTimeoutSeconds;
            resultBytes = (long)(await results.ExecuteScalarAsync(cancellationToken))!;
        }

        return new StressTableSnapshot(
            DateTime.UtcNow,
            System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            tables,
            resultBytes);
    }

    // The rows of the two operation tables, for the retention sample.
    public async Task<(long Operations, long Changes)> CountOperationTablesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        // The operation of a death stays until its death event leaves with its corpse, which is
        // the corpse's lifetime and a second window later, so it and its journal rows are left
        // out: they would grow past the sample without any retention backlog.
        command.CommandText = """
            select (
                       select count(*)
                       from item_operations operation
                       where not exists (
                           select 1
                           from death_events event
                           where event.operation_id = operation.operation_id)),
                   (
                       select count(*)
                       from item_operation_changes change
                       where not exists (
                           select 1
                           from death_events event
                           where event.operation_id = change.operation_id));
            """;
        command.CommandTimeout = TableCountTimeoutSeconds;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("PostgreSQL did not count the operation tables.");
        }

        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    // What the database says about a body that is gone: when its session was released, the
    // character's latest death, and the saved state. PostgreSQL's clock is read in the same
    // statement, so every time comes back on the generator's clock.
    public async Task<PlayingRejoinFacts> ReadRejoinFactsAsync(
        Guid characterId,
        Guid simulationSessionId,
        CancellationToken cancellationToken)
    {
        const string sql = """
            select now(),
                   (select s.released_at from character_simulation_sessions s where s.id = @Session),
                   (select max(d.committed_at) from death_events d where d.character_id = @Character),
                   st.position_x,
                   st.position_y,
                   st.position_z,
                   st.health,
                   st.mana,
                   st.simulation_session_id
            from (select 1) one
            left join character_simulation_states st on st.character_id = @Character;
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("Session", simulationSessionId);
        command.Parameters.AddWithValue("Character", characterId);
        var before = DateTime.UtcNow;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var after = DateTime.UtcNow;
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("PostgreSQL did not return the facts of a rejoin.");
        }

        var offset = (before + ((after - before) / 2)) - ToUtc(reader.GetDateTime(0));
        DateTime? Local(int ordinal) => reader.IsDBNull(ordinal) ? null : ToUtc(reader.GetDateTime(ordinal)) + offset;
        var saved = reader.IsDBNull(3)
            ? null
            : new PlayingSavedState(
                new Mmorpg.GameSimulation.SimulationVector3(reader.GetFloat(3), reader.GetFloat(4), reader.GetFloat(5)),
                reader.GetInt32(6),
                reader.GetInt32(7),
                reader.GetGuid(8));
        return new PlayingRejoinFacts(Local(1), Local(2), saved);
    }

    public Task VerifyAccountCountAsync(int expectedAccountCount, CancellationToken cancellationToken)
    {
        return (directory ?? throw new InvalidOperationException("The database of a second Shard Group holds no accounts."))
            .VerifyAccountCountAsync(expectedAccountCount, cancellationToken);
    }

    // The workload's fixture quantities, then GameService's economy audit over the whole database:
    // the same checks that the service runs, in one snapshot. The run is over, so no item
    // operation may be pending at all.
    public async Task VerifyGameplayInvariantsAsync(
        StressWorkloadProfile workload,
        int inventoryFixtureBots,
        long lootHotspotQuantity,
        StressFixtureDefinitions? fixtureDefinitions,
        CancellationToken cancellationToken)
    {
        const string sql = """
            select
                coalesce(sum(item.quantity) filter (
                    where item.definition_id = @LootDefinitionId), 0)::bigint,
                coalesce(sum(item.quantity) filter (
                    where item.definition_id = @InventoryDefinitionId), 0)::bigint
            from item_instances item;
            """;

        long actualLoot;
        long actualInventoryItem;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = sql;
            command.Parameters.AddWithValue(
                "LootDefinitionId",
                fixtureDefinitions?.LootDefinitionId ?? string.Empty);
            command.Parameters.AddWithValue(
                "InventoryDefinitionId",
                fixtureDefinitions?.InventoryDefinitionId ?? string.Empty);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException(
                    "PostgreSQL did not return stack stress item invariants.");
            }

            actualLoot = reader.GetInt64(0);
            actualInventoryItem = reader.GetInt64(1);
        }

        var audit = await AuditRunner.RunAsync(
            dataSource,
            [.. CharactersAudit.Checks, .. ItemsAudit.Checks],
            EconomyAuditOptions,
            cancellationToken);
        var expectedLoot = workload is StressWorkloadProfile.LootHotspot
            or StressWorkloadProfile.MixedGameplay
                ? inventoryFixtureBots + lootHotspotQuantity
                : 0L;
        var expectedInventoryItem = workload is StressWorkloadProfile.Inventory
            or StressWorkloadProfile.MixedGameplay
                ? inventoryFixtureBots
                : 0L;
        itemInvariants = new StressItemInvariantSummary(
            expectedLoot,
            actualLoot,
            expectedInventoryItem,
            actualInventoryItem,
            StressEconomyAuditSummary.From(audit));
    }

    // The drift checks keep their worst values from here until MarkSteadyEnd.
    public void MarkSteadyState()
    {
        lock (driftGate)
        {
            steady = true;
        }
    }

    public void MarkSteadyEnd()
    {
        lock (driftGate)
        {
            steady = false;
        }
    }

    public StressDriftSummary? CaptureDrift()
    {
        lock (driftGate)
        {
            return steadyDrift.Capture();
        }
    }

    public StressPostgresSummary? CreateSummary()
    {
        if (samples < 2 || first is null || last is null)
        {
            return null;
        }

        return new StressPostgresSummary(
            last.Database,
            samples,
            first.Connections,
            maximumConnections,
            last.Connections,
            maximumActiveConnections,
            maximumWaitingConnections,
            maximumIdleInTransactionConnections,
            maximumActiveSessions,
            maximumExpiredUnreleasedSessions,
            minimumLeaseHeadroomMilliseconds ?? 0d,
            NonNegativeDelta(last.SimulationSessionRowsInserted, first.SimulationSessionRowsInserted),
            NonNegativeDelta(last.SimulationSessionRowsUpdated, first.SimulationSessionRowsUpdated),
            NonNegativeDelta(last.CommittedTransactions, first.CommittedTransactions),
            NonNegativeDelta(last.RolledBackTransactions, first.RolledBackTransactions),
            NonNegativeDelta(last.RowsInserted, first.RowsInserted),
            NonNegativeDelta(last.RowsUpdated, first.RowsUpdated),
            NonNegativeDelta(last.RowsDeleted, first.RowsDeleted),
            NonNegativeDelta(last.TemporaryFiles, first.TemporaryFiles),
            NonNegativeDelta(last.TemporaryBytes, first.TemporaryBytes),
            NonNegativeDelta(last.Deadlocks, first.Deadlocks),
            NonNegativeDelta(last.BlockReadMilliseconds, first.BlockReadMilliseconds),
            NonNegativeDelta(last.BlockWriteMilliseconds, first.BlockWriteMilliseconds),
            itemInvariants)
        {
            Directory = directory?.CreateSummary()
        };
    }

    public async ValueTask DisposeAsync()
    {
        await dataSource.DisposeAsync();
        if (directory is not null)
        {
            await directory.DisposeAsync();
        }
    }

    private void Add(PostgresSample sample)
    {
        first ??= sample;
        last = sample;
        samples++;
        maximumConnections = Math.Max(maximumConnections, sample.Connections);
        maximumActiveConnections = Math.Max(maximumActiveConnections, sample.ActiveConnections);
        maximumWaitingConnections = Math.Max(maximumWaitingConnections, sample.WaitingConnections);
        maximumIdleInTransactionConnections = Math.Max(maximumIdleInTransactionConnections, sample.IdleInTransactionConnections);
        maximumActiveSessions = Math.Max(maximumActiveSessions, sample.ActiveSimulationSessions);
        maximumExpiredUnreleasedSessions = Math.Max(maximumExpiredUnreleasedSessions, sample.ExpiredUnreleasedSimulationSessions);
        if (sample.ActiveSimulationSessions > 0)
        {
            minimumLeaseHeadroomMilliseconds = Math.Min(
                minimumLeaseHeadroomMilliseconds ?? double.MaxValue,
                sample.MinimumSessionLeaseHeadroomMilliseconds);
        }
    }

    private static DateTime ToUtc(DateTime value)
    {
        return value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value.ToUniversalTime(), DateTimeKind.Utc);
    }

    private static long NonNegativeDelta(long final, long initial)
    {
        return Math.Max(0L, final - initial);
    }

    private static double NonNegativeDelta(double final, double initial)
    {
        return Math.Max(0d, final - initial);
    }

    private sealed record PostgresSample(
        string Database,
        int Connections,
        long CommittedTransactions,
        long RolledBackTransactions,
        long RowsInserted,
        long RowsUpdated,
        long RowsDeleted,
        long TemporaryFiles,
        long TemporaryBytes,
        long Deadlocks,
        double BlockReadMilliseconds,
        double BlockWriteMilliseconds,
        int ActiveConnections,
        int WaitingConnections,
        int IdleInTransactionConnections,
        int ActiveSimulationSessions,
        int ExpiredUnreleasedSimulationSessions,
        double MinimumSessionLeaseHeadroomMilliseconds,
        long SimulationSessionRowsInserted,
        long SimulationSessionRowsUpdated);
}
