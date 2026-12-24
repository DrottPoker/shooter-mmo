using StackExchange.Redis;

namespace Mmorpg.GameService.Platform.Redis;

public interface IRedisConnectionProvider
{
    ValueTask<IDatabase> GetDatabaseAsync(CancellationToken cancellationToken);
}

public sealed class RedisConnectionProvider : IRedisConnectionProvider, IAsyncDisposable
{
    private readonly Lazy<Task<ConnectionMultiplexer>> connection;

    public RedisConnectionProvider(RedisOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        connection = new Lazy<Task<ConnectionMultiplexer>>(
            () => ConnectAsync(options),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public async ValueTask<IDatabase> GetDatabaseAsync(CancellationToken cancellationToken)
    {
        var multiplexer = await connection.Value.WaitAsync(cancellationToken);
        return multiplexer.GetDatabase();
    }

    public async ValueTask DisposeAsync()
    {
        if (!connection.IsValueCreated)
        {
            return;
        }

        var multiplexer = await connection.Value;
        await multiplexer.CloseAsync(allowCommandsToComplete: false);
        multiplexer.Dispose();
    }

    // The client's own timeout, not the readiness probe's: a probe answers within a second or
    // reports Redis unready, while a command may wait out a short stall of the process.
    private static Task<ConnectionMultiplexer> ConnectAsync(RedisOptions redis)
    {
        var timeout = checked((int)redis.CommandTimeout.TotalMilliseconds);
        var options = ConfigurationOptions.Parse(redis.ConnectionString);
        options.AbortOnConnectFail = false;
        options.BacklogPolicy = BacklogPolicy.FailFast;
        options.ConnectRetry = 1;
        options.ConnectTimeout = timeout;
        options.AsyncTimeout = timeout;
        options.SyncTimeout = timeout;
        options.ClientName = "shooter-mmo-game-service";
        return ConnectionMultiplexer.ConnectAsync(options);
    }
}
