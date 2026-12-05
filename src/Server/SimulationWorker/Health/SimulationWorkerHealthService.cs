using Mmorpg.Server.Common.Health;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.GameServiceApi;

namespace Mmorpg.SimulationWorker.Health;

public sealed class SimulationWorkerHealthService(
    GameServiceClient gameServiceClient,
    SimulationWorkerConfig config)
{
    // The GameService call is bounded by the GameService call timeout of its HttpClient.
    public async Task<ServiceHealth> CheckReadinessAsync(CancellationToken cancellationToken)
    {
        var gameService = await gameServiceClient.CheckReadinessAsync(cancellationToken);
        DependencyHealth[] dependencies =
        [
            gameService,
            UdpPortHealthProbe.CheckAvailable(config.UdpPort)
        ];

        return new ServiceHealth(
            "SimulationWorker",
            dependencies.All(dependency => dependency.IsReachable) ? "ready" : "not_ready",
            DateTimeOffset.UtcNow,
            dependencies);
    }
}
