using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.Server.Telemetry;

namespace Mmorpg.GameService.Platform.Tests;

public sealed class ServiceTelemetryTests
{
    [Fact]
    public void InstanceIdDefaultsToTheHostNameAndCanBeOverridden()
    {
        Assert.Equal(
            Environment.MachineName.ToLowerInvariant(),
            ServiceTelemetry.ResolveServiceInstanceId(TelemetryOptions.Disabled));
        Assert.Equal(
            "game-service-b",
            ServiceTelemetry.ResolveServiceInstanceId(
                TelemetryOptions.Disabled with { ServiceInstanceId = "game-service-b" }));
    }
}
