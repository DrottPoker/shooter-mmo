using System.Globalization;
using Mmorpg.GameService.Platform.Audit;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Retention;
using Npgsql;
using StackExchange.Redis;

namespace Mmorpg.GameService.Platform.Configuration;

// Process-wide GameService settings shared by every module.
public sealed record PlatformOptions(
    string PostgresConnectionString,
    string RedisConnectionString,
    TimeSpan HealthCheckTimeout,
    bool RunMigrationsOnStartup)
{
    public const int MaximumPostgresPoolSizeLimit = 1_000;

    // How many statements a connection keeps prepared, so PostgreSQL parses and plans a frequent
    // statement once per connection instead of every time. 0 turns it off, which a proxy that
    // shares server connections between transactions needs.
    public const string MaximumPreparedStatementsKey = "Database:MaximumPreparedStatements";
    public const int DefaultMaximumPreparedStatements = 256;

    // PostgreSQL sees every GameService connection under this name, followed by the service contract
    // version and an id of the process, as GameServicePeers writes and reads it.
    public const string PostgresApplicationName = "Mmorpg.GameService";

    // How long PostgreSQL keeps a transaction whose GameService process says nothing more. A killed
    // process closes its connections, which ends its transactions at once, but a machine that went
    // away closes nothing, and its locks would keep the characters it was working on from every
    // other process. 0 sends PostgreSQL no limits, which a connection proxy that refuses startup
    // options needs.
    public const string AbandonedTransactionSecondsKey = "Database:AbandonedTransactionSeconds";
    public const int DefaultAbandonedTransactionSeconds = 10;

    // How PostgreSQL finds out that the machine of an idle connection is gone, instead of keeping
    // the connection for hours: it asks after 10 seconds without traffic, every 5 seconds, and gives
    // the connection up when nothing was answered for 30.
    private const string LostConnectionOptions =
        "-c tcp_keepalives_idle=10 -c tcp_keepalives_interval=5 -c tcp_user_timeout=30000";

    public const string MigrationLockTimeoutKey = "Database:MigrationLockTimeoutMilliseconds";
    public const int DefaultMigrationLockTimeoutMilliseconds = 5_000;

    public const string MigrationCommandTimeoutKey = "Database:MigrationCommandTimeoutSeconds";
    public const int DefaultMigrationCommandTimeoutSeconds = 300;

    public const string RedisCommandTimeoutKey = "Redis:CommandTimeoutMilliseconds";
    public const int DefaultRedisCommandTimeoutMilliseconds = 2_000;

    // How long the Redis client waits for a connection or a command's answer, apart from the
    // readiness probe's timeout; a caller may wait less.
    public TimeSpan RedisCommandTimeout { get; init; } =
        TimeSpan.FromMilliseconds(DefaultRedisCommandTimeoutMilliseconds);

    // How long a migration in a transaction waits for a table lock before it fails, so it never
    // queues behind live traffic and blocks everything behind itself.
    public TimeSpan MigrationLockTimeout { get; init; } =
        TimeSpan.FromMilliseconds(DefaultMigrationLockTimeoutMilliseconds);

    // How long the SQL of one migration in a transaction may run before the client cancels it. It
    // is explicit because Npgsql's own default of 30 seconds would fail any migration that runs
    // longer. The waits for the migration lock and a concurrent index build have no timeout.
    public TimeSpan MigrationCommandTimeout { get; init; } =
        TimeSpan.FromSeconds(DefaultMigrationCommandTimeoutSeconds);

    // The Retention section, which the retention host and every module's retention tasks share.
    public RetentionOptions Retention { get; init; } = RetentionOptions.Default;

    // The Audit section, which the audit host and every module's audit checks share. Its default
    // depends on the environment, so the host reads it with AuditOptions.FromConfiguration.
    public AuditOptions Audit { get; init; } = AuditOptions.Default;

    // The Http section: trusted proxies, Kestrel's limits, and the orderly stop.
    public HttpServerOptions Http { get; init; } = HttpServerOptions.Default;

    // The per-address limit of the anonymous routes without a limit of their own.
    public FixedWindowRateLimit PublicRateLimit { get; init; } = PublicRateLimitPolicy.Defaults;

    public static PlatformOptions Read(IConfiguration configuration, ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(errors);

        var previousErrorCount = errors.Count;
        var postgres = ConfigurationValidation.RequireConnectionString(configuration, "Postgres", errors);
        var redis = ConfigurationValidation.RequireConnectionString(configuration, "Redis", errors);

        ValidatePostgres(postgres, errors);
        ValidateRedis(redis, errors);
        var runMigrationsOnStartup = ConfigurationValidation.ValidateBoolean(
            configuration,
            "Database:RunMigrationsOnStartup",
            errors);
        var migrationLockTimeoutMilliseconds = configuration[MigrationLockTimeoutKey] is null
            ? DefaultMigrationLockTimeoutMilliseconds
            : ConfigurationValidation.ValidateIntRange(
                configuration,
                MigrationLockTimeoutKey,
                100,
                600_000,
                errors);
        var migrationCommandTimeoutSeconds = configuration[MigrationCommandTimeoutKey] is null
            ? DefaultMigrationCommandTimeoutSeconds
            : ConfigurationValidation.ValidateIntRange(
                configuration,
                MigrationCommandTimeoutKey,
                1,
                86_400,
                errors);
        var postgresMaximumPoolSize = ConfigurationValidation.ValidatePositiveInt(
            configuration,
            "Database:MaximumPoolSize",
            errors);
        if (postgresMaximumPoolSize > MaximumPostgresPoolSizeLimit)
        {
            errors.Add(
                $"Database:MaximumPoolSize must not exceed {MaximumPostgresPoolSizeLimit}.");
        }

        var maximumPreparedStatements = configuration[MaximumPreparedStatementsKey] is null
            ? DefaultMaximumPreparedStatements
            : ConfigurationValidation.ValidateIntRange(
                configuration,
                MaximumPreparedStatementsKey,
                0,
                5_000,
                errors);

        var abandonedTransactionSeconds = configuration[AbandonedTransactionSecondsKey] is null
            ? DefaultAbandonedTransactionSeconds
            : ConfigurationValidation.ValidateIntRange(
                configuration,
                AbandonedTransactionSecondsKey,
                0,
                3_600,
                errors);

        var healthTimeoutMilliseconds = ConfigurationValidation.ValidatePositiveInt(
            configuration,
            "HealthChecks:TimeoutMilliseconds",
            errors);
        var redisCommandTimeoutMilliseconds = configuration[RedisCommandTimeoutKey] is null
            ? DefaultRedisCommandTimeoutMilliseconds
            : ConfigurationValidation.ValidateIntRange(
                configuration,
                RedisCommandTimeoutKey,
                100,
                60_000,
                errors);
        var retention = RetentionOptions.Read(configuration, errors);
        var http = HttpServerOptions.Read(configuration, errors);
        var publicRateLimit = FixedWindowRateLimit.Read(
            configuration,
            PublicRateLimitPolicy.Section,
            PublicRateLimitPolicy.Defaults,
            PublicRateLimitPolicy.MaximumPermitLimit,
            errors);

        // Invalid settings fail startup, so only a valid connection string is rewritten.
        return new PlatformOptions(
            postgres is null || errors.Count > previousErrorCount
                ? postgres ?? string.Empty
                : ConfigurePostgresConnectionString(
                    postgres,
                    postgresMaximumPoolSize,
                    maximumPreparedStatements,
                    abandonedTransactionSeconds),
            redis ?? string.Empty,
            TimeSpan.FromMilliseconds(healthTimeoutMilliseconds),
            runMigrationsOnStartup)
        {
            MigrationLockTimeout = TimeSpan.FromMilliseconds(migrationLockTimeoutMilliseconds),
            MigrationCommandTimeout = TimeSpan.FromSeconds(migrationCommandTimeoutSeconds),
            RedisCommandTimeout = TimeSpan.FromMilliseconds(redisCommandTimeoutMilliseconds),
            Retention = retention,
            Http = http,
            PublicRateLimit = publicRateLimit
        };
    }

    // The rules that only the Development environment may break: real host names, and real
    // passwords for PostgreSQL and Redis instead of none or one that the repository publishes.
    public IReadOnlyList<string> ErrorsOutsideDevelopment()
    {
        var errors = new List<string>(Http.ErrorsOutsideDevelopment());
        if (ConfigurationValidation.IsPlaceholderPassword(PostgresPassword(PostgresConnectionString)))
        {
            errors.Add(
                "ConnectionStrings:Postgres has an empty or placeholder password; outside the Development environment it needs a real secret, never one of .env.example or the repository's Compose files.");
        }

        if (ConfigurationValidation.IsPlaceholderPassword(RedisPassword(RedisConnectionString)))
        {
            errors.Add(
                "ConnectionStrings:Redis has no password or a placeholder one; outside the Development environment Redis needs a real secret in password=.");
        }

        return errors;
    }

    private static string? PostgresPassword(string connectionString)
    {
        try
        {
            return new NpgsqlConnectionStringBuilder(connectionString).Password;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? RedisPassword(string connectionString)
    {
        try
        {
            return ConfigurationOptions.Parse(connectionString).Password;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string ConfigurePostgresConnectionString(
        string connectionString,
        int maximumPoolSize,
        int maximumPreparedStatements,
        int abandonedTransactionSeconds)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            ApplicationName = GameServicePeers.CreateApplicationName(),
            MaxPoolSize = maximumPoolSize,
            MaxAutoPrepare = maximumPreparedStatements
        };
        if (abandonedTransactionSeconds > 0)
        {
            var limits = string.Create(
                CultureInfo.InvariantCulture,
                $"-c idle_in_transaction_session_timeout={abandonedTransactionSeconds * 1_000} {LostConnectionOptions}");
            builder.Options = string.IsNullOrWhiteSpace(builder.Options) ? limits : $"{limits} {builder.Options}";
        }

        return builder.ConnectionString;
    }

    private static void ValidatePostgres(string? connectionString, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(builder.Host)
                || string.IsNullOrWhiteSpace(builder.Database)
                || string.IsNullOrWhiteSpace(builder.Username)
                || string.IsNullOrWhiteSpace(builder.Password))
            {
                errors.Add("ConnectionStrings:Postgres must include host, database, username, and password.");
            }
        }
        catch (ArgumentException exception)
        {
            errors.Add($"ConnectionStrings:Postgres is invalid: {exception.Message}");
        }
    }

    private static void ValidateRedis(string? connectionString, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        try
        {
            // Qualified because the record property has the same name.
            Mmorpg.Server.Common.Networking.RedisConnectionString.ParseRequiredEndpoint(connectionString);
        }
        catch (InvalidOperationException exception)
        {
            errors.Add($"ConnectionStrings:Redis is invalid: {exception.Message}");
        }
    }
}
