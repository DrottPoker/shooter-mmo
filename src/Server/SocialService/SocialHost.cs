using System.Diagnostics;
using Dapper;
using Mmorpg.GameService.Platform;
using Mmorpg.GameService.Platform.Health;
using Mmorpg.GameService.Platform.Hosting;
using Npgsql;

namespace Mmorpg.SocialService;

// What the process shows to whoever starts, stops and asks it.
internal static class SocialHost
{
    // Closes the connections after the drain, and before the server and the loops stop.
    public static IServiceCollection AddSocialStop(this IServiceCollection services)
    {
        services.AddHostedService<SocialDeparture>();
        return services.AddOrderlyStop();
    }

    // A database that is busy or still starts is worth waiting for, and a wrong password is not.
    public static async Task WaitForDatabaseAsync(NpgsqlDataSource db, TimeSpan patience, CancellationToken ct)
    {
        for (var waited = Stopwatch.StartNew(); ; await Task.Delay(250, ct))
        {
            try
            {
                await using var connection = await db.OpenConnectionAsync(ct);
                return;
            }
            catch (NpgsqlException busy) when (busy.IsTransient && waited.Elapsed < patience)
            {
                // Again until the time is up.
            }
        }
    }

    // A build from before several instances knows nothing of the shared tables. It would serve an account
    // that another instance has too, and names its connections by the process name alone.
    public static async Task EnsureNoOlderBuildAsync(NpgsqlDataSource db, string processName, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        if (await connection.ExecuteScalarAsync<bool>(new CommandDefinition("""
            select exists (select from pg_stat_activity where datname = current_database() and application_name = @processName)
            """, new { processName }, cancellationToken: ct)))
        {
            throw new InvalidOperationException(
                "A SocialService from before several instances uses the database. Nothing was changed. Stop it first.");
        }
    }
}

// Whether a proxy should send new connections here.
internal sealed class SocialHealth(SocialHub hub, PostgresHealthProbe database, ServiceStopState stop)
{
    public async Task<string> CheckAsync(CancellationToken ct) =>
        stop.IsStopping ? ServiceHealthService.StoppingStatus
            : hub.Works(Environment.TickCount64) && (await database.CheckAsync(ct)).IsReachable ? "ready" : "not_ready";
}

internal sealed class SocialDeparture(SocialHub hub, SocialSocket socket) : IHostedLifecycleService
{
    // The clients of a full instance connect to the others over this time, and not all at once.
    private const int Steps = 50;
    private const int StepTime = 100;

    public async Task StoppingAsync(CancellationToken cancellationToken)
    {
        socket.Refuse();
        try
        {
            var peers = hub.Connected();
            foreach (var (step, some) in peers.Chunk(Math.Max(100, (peers.Length + Steps - 1) / Steps)).Index())
            {
                if (step > 0)
                {
                    await Task.Delay(StepTime, cancellationToken);
                }

                foreach (var peer in some)
                {
                    peer.Close();
                }
            }
        }
        finally
        {
            socket.CloseAll();
        }
    }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
