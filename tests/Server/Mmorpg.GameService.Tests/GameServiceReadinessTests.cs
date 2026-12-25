using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Platform.Health;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Tests;

// Nothing answers at the address of the directory here, and GameService has no other dependency than
// its database. A directory that is down must take nobody out of a World.
public sealed class GameServiceReadinessTests
{
    [PostgresIntegrationFact]
    public async Task ADirectoryThatIsDownDoesNotTakeAShardGroupOutOfRotation()
    {
        await using var context = await PostgresIntegrationTestContext.CreateShardGroupAsync();

        var health = await context.Services.GetRequiredService<ServiceHealthService>().CheckReadinessAsync(CancellationToken.None);

        Assert.Equal("ready", health.Status);
        Assert.Equal(["postgres"], health.Dependencies.Select(dependency => dependency.Name));
    }
}
