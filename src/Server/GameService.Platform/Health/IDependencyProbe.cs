using Mmorpg.Server.Common.Health;

namespace Mmorpg.GameService.Platform.Health;

// One dependency that readiness needs. A probe ends within its own timeout and answers a dependency
// that is down instead of throwing. Whoever uses a dependency registers its probe.
public interface IDependencyProbe
{
    Task<DependencyHealth> CheckAsync(CancellationToken cancellationToken);
}
