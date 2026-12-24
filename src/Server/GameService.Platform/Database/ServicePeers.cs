using System.Globalization;
using Dapper;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Hosting;
using Npgsql;

namespace Mmorpg.GameService.Platform.Database;

// Another process of the same service that is connected to the same database, by the name that it gives
// its connections.
public sealed record ServicePeer(string ProcessId, int ContractVersion);

// Which other processes of the same service use the database right now. Several processes of one release
// share a database, and so do two releases while one replaces the other a process at a time, but
// only when the new one changes nothing that the old one or its workers cannot go on with. PostgreSQL
// knows who is connected, so nothing has to be kept up to date: a process that stopped or was killed
// is gone at once, and one whose machine went away when PostgreSQL gives up its connections.
public sealed class ServicePeers(NpgsqlDataSource dataSource, PlatformOptions options)
{
    // What a connection calls itself: the process name, the service contract version, and one id per
    // process, so pg_stat_activity also shows which process holds a connection.
    public static string CreateApplicationName(ServiceIdentity service)
    {
        ArgumentNullException.ThrowIfNull(service);
        var processId = Guid.NewGuid().ToString("N")[..8];
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{service.ProcessName}/{service.ContractVersion}/{processId}");
    }

    public async Task<IReadOnlyList<ServicePeer>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var names = await connection.QueryAsync<string>(new CommandDefinition(
            """
            select distinct application_name
            from pg_stat_activity
            where datname = current_database()
              and starts_with(application_name, @Prefix)
              and application_name <> @Own;
            """,
            new
            {
                Prefix = options.Service.ProcessName + "/",
                Own = new NpgsqlConnectionStringBuilder(options.PostgresConnectionString).ApplicationName ?? string.Empty
            },
            cancellationToken: cancellationToken));
        return [.. names.Select(name => Parse(options.Service, name)).OfType<ServicePeer>()];
    }

    // Refuses to run beside a process of another service contract version, whose workers this one
    // would refuse and the other way around, and, when this process is about to replace a catalog,
    // beside any other process: that one and every worker run with the catalog they started with.
    public async Task EnsureMayRunBesideAsync(
        Func<CancellationToken, Task<IReadOnlyList<string>>> planCatalogChanges,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(planCatalogChanges);

        var peers = await ReadAsync(cancellationToken);
        if (peers.Count == 0)
        {
            return;
        }

        var other = peers.Where(peer => peer.ContractVersion != options.Service.ContractVersion).ToArray();
        if (other.Length > 0)
        {
            throw new ServicePeerException(
                options.Service,
                other,
                $"they run service contract version {string.Join(", ", other.Select(peer => peer.ContractVersion).Distinct().Order())} and this build runs version {options.Service.ContractVersion}");
        }

        var changes = await planCatalogChanges(cancellationToken);
        if (changes.Count > 0)
        {
            throw new ServicePeerException(
                options.Service,
                peers,
                "this build replaces what they and the workers run with: " + string.Join(" ", changes));
        }
    }

    // Refuses to run beside any other process, for what lives in the memory of one.
    public async Task EnsureAloneAsync(string reason, CancellationToken cancellationToken)
    {
        var peers = await ReadAsync(cancellationToken);
        if (peers.Count > 0)
        {
            throw new ServicePeerException(options.Service, peers, reason);
        }
    }

    // Says so when PostgreSQL allows fewer connections than the processes that run now may open
    // together, each a pool as large as this one's; null when they fit.
    public async Task<string?> FindConnectionShortageAsync(CancellationToken cancellationToken)
    {
        var maximumPoolSize = new NpgsqlConnectionStringBuilder(options.PostgresConnectionString).MaxPoolSize;
        var processes = (await ReadAsync(cancellationToken)).Count + 1;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var allowed = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "select current_setting('max_connections')::int - current_setting('superuser_reserved_connections')::int;",
            cancellationToken: cancellationToken));
        var wanted = processes * maximumPoolSize;
        return wanted <= allowed
            ? null
            : string.Create(
                CultureInfo.InvariantCulture,
                $"PostgreSQL allows {allowed} connections, but {processes} {options.Service.Name} process{(processes == 1 ? string.Empty : "es")} with Database:MaximumPoolSize {maximumPoolSize} may open {wanted}, so calls can be refused with database_unavailable under load. Raise max_connections or lower the pool.");
    }

    internal static ServicePeer? Parse(ServiceIdentity service, string applicationName)
    {
        var parts = applicationName.Split('/');
        return parts.Length == 3
            && parts[0] == service.ProcessName
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            ? new ServicePeer(parts[2], version)
            : null;
    }
}

// Raised before anything is applied or seeded, so the running processes go on undisturbed.
public sealed class ServicePeerException(
    ServiceIdentity service,
    IReadOnlyList<ServicePeer> peers,
    string reason)
    : InvalidOperationException(
        $"{peers.Count} other {service.Name} process{(peers.Count == 1 ? " uses" : "es use")} the database "
        + $"({string.Join(", ", peers.Select(peer => peer.ProcessId))}), and this build cannot run beside "
        + $"{(peers.Count == 1 ? "it" : "them")}: {reason}. Nothing was changed. Stop the workers and every "
        + $"{service.Name} process first, as docs/DEPLOYMENT.md describes under Update A Deployment.")
{
    public IReadOnlyList<ServicePeer> Peers { get; } = peers;
}
