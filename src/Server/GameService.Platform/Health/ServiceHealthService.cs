using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.Server.Common.Health;

namespace Mmorpg.GameService.Platform.Health;

public sealed class ServiceHealthService
{
    public const string StoppingStatus = "stopping";

    // How long one dependency check answers every caller that asks meanwhile; shorter than any
    // health check interval, so a probe always sees a state that is a second old at most.
    public static readonly TimeSpan CheckLifetime = TimeSpan.FromSeconds(1);

    private readonly IDependencyProbe[] probes;
    private readonly string serviceName;
    private readonly ServiceStopState stopState;
    private readonly SharedHealthCheck sharedCheck;

    // The registered probes decide what readiness depends on. A dependency that nothing uses has
    // none and is not listed, so one that is down cannot take a service out of rotation that never
    // talks to it.
    public ServiceHealthService(
        IEnumerable<IDependencyProbe> probes,
        PlatformOptions options,
        ServiceStopState stopState,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(probes);
        ArgumentNullException.ThrowIfNull(options);
        this.probes = [.. probes];
        serviceName = options.Service.Name;
        this.stopState = stopState;
        sharedCheck = new SharedHealthCheck(CheckLifetime, timeProvider ?? TimeProvider.System);
    }

    public Task<ServiceHealth> CheckReadinessAsync(CancellationToken cancellationToken)
    {
        // A stopping process is unready whatever its dependencies say, so a proxy stops sending
        // it requests during the drain, and this answer is never shared.
        if (stopState.IsStopping)
        {
            return Task.FromResult(
                new ServiceHealth(serviceName, StoppingStatus, DateTimeOffset.UtcNow, []));
        }

        return sharedCheck.GetAsync(CheckDependenciesAsync, cancellationToken);
    }

    private async Task<ServiceHealth> CheckDependenciesAsync()
    {
        // Each probe has its own timeout, so the shared check ends whatever its callers do. The
        // answers keep the order of registration.
        var dependencies = await Task.WhenAll(
            probes.Select(probe => probe.CheckAsync(CancellationToken.None)));

        return new ServiceHealth(
            serviceName,
            dependencies.All(dependency => dependency.IsReachable) ? "ready" : "not_ready",
            DateTimeOffset.UtcNow,
            dependencies);
    }
}
