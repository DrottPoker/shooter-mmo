using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.Server.Common.Health;
using Mmorpg.Server.Common.Networking;
using Npgsql;

namespace Mmorpg.GameService.Platform.Health;

public sealed class PostgresHealthProbe(
    NpgsqlDataSource dataSource,
    PlatformOptions options) : IDependencyProbe
{
    public async Task<DependencyHealth> CheckAsync(CancellationToken cancellationToken)
    {
        var endpoint = PostgresConnectionString.ParseEndpoint(options.PostgresConnectionString);
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(options.HealthCheckTimeout);

        try
        {
            await using var command = dataSource.CreateCommand("select 1;");
            var result = await command.ExecuteScalarAsync(timeoutSource.Token);
            var succeeded = Convert.ToInt32(result) == 1;

            return new DependencyHealth(
                "postgres",
                endpoint.Target,
                succeeded,
                succeeded ? null : "PostgreSQL returned an unexpected query result.");
        }
        catch (Exception exception) when (exception is NpgsqlException
                                         or IOException
                                         or OperationCanceledException)
        {
            return new DependencyHealth("postgres", endpoint.Target, false, exception.Message);
        }
    }
}
