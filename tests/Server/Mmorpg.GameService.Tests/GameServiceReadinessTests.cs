using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Redis;
using Mmorpg.GameService.Platform.Health;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Tests;

// GameService's readiness lists Redis only while something uses it.
public sealed class GameServiceReadinessTests
{
    [PostgresIntegrationFact]
    public async Task ARedisThatIsDownDoesNotTakeAServiceOutOfRotationThatDoesNotUseIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var disabled = Compose(context, RedisAccelerationOptions.Disabled);
        await using var enabled = Compose(context, RedisAccelerationOptions.Disabled with { Enabled = true });

        var without = await disabled.GetRequiredService<ServiceHealthService>().CheckReadinessAsync(CancellationToken.None);
        var with = await enabled.GetRequiredService<ServiceHealthService>().CheckReadinessAsync(CancellationToken.None);

        Assert.Equal("ready", without.Status);
        Assert.Equal(["postgres"], without.Dependencies.Select(dependency => dependency.Name));
        Assert.Equal("not_ready", with.Status);
        Assert.Equal(["postgres", "redis"], with.Dependencies.Select(dependency => dependency.Name));
    }

    private static ServiceProvider Compose(PostgresIntegrationTestContext context, RedisAccelerationOptions acceleration)
    {
        var configuration = context.GameServiceConfiguration;
        return GameServiceTestComposition.BuildServiceProvider(
            context.DataSource,
            configuration with
            {
                Accounts = configuration.Accounts with
                {
                    // Nothing listens on this port, so a probe of it fails at once.
                    Redis = configuration.Accounts.Redis with { ConnectionString = "127.0.0.1:1" },
                    RedisAcceleration = acceleration
                }
            });
    }
}
