using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Platform.Configuration;

namespace Mmorpg.GameService.Placement;

public sealed record PlacementModuleOptions(
    int JoinTicketLifetimeSeconds,
    int SessionLeaseLifetimeSeconds,
    TimeSpan WorkerHeartbeatTimeout,
    SimulationTopologyConfig Topology,
    SimulationWorkerCredentials SimulationWorkerCredentials)
{
    // Which Shard Group this service runs. The host reads it with the settings of the directory.
    public string ShardGroupId { get; init; } = ShardGroups.First;

    // Read by their own factories after the core settings are valid.
    public WorldManifestCatalog Worlds { get; init; } = WorldManifestCatalog.FromManifests([]);

    public DevelopmentSimulationBotOptions DevelopmentSimulationBots { get; init; } =
        DevelopmentSimulationBotOptions.Disabled;

    public SimulationWorkerLeasePolicy WorkerLeasePolicy => new(WorkerHeartbeatTimeout);

    // Whether a worker may give a character another body model and look for development tools,
    // such as the Admin menu; only in the Development environment, since character
    // creation chooses them otherwise.
    public bool DevelopmentLooks { get; init; }

    // How often the shard gauges re-read the shard list. Optional, 15 seconds by default.
    public TimeSpan MetricsInterval { get; init; } = TimeSpan.FromSeconds(15);

    public static PlacementModuleOptions ReadCore(
        IConfiguration configuration,
        ICollection<string> errors)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(errors);

        var joinTicketLifetimeSeconds = ConfigurationValidation.ValidateIntRange(
            configuration,
            "Simulation:JoinTicketLifetimeSeconds",
            1,
            PlayKey.UnfinishedJoinSeconds - 1,
            errors);
        var sessionLeaseLifetimeSeconds = ConfigurationValidation.ValidatePositiveInt(
            configuration,
            "Simulation:SessionLeaseLifetimeSeconds",
            errors);
        var workerHeartbeatTimeoutSeconds = ConfigurationValidation.ValidatePositiveInt(
            configuration,
            "Simulation:WorkerHeartbeatTimeoutSeconds",
            errors);
        var topology = SimulationTopologyConfig.FromConfiguration(configuration, errors);
        var credentials = SimulationWorkerCredentials.FromConfiguration(configuration);
        credentials.Validate(errors);
        var metricsIntervalSeconds = configuration["Simulation:MetricsIntervalSeconds"] is null
            ? 15
            : ConfigurationValidation.ValidateIntRange(
                configuration,
                "Simulation:MetricsIntervalSeconds",
                1,
                3600,
                errors);

        return new PlacementModuleOptions(
            joinTicketLifetimeSeconds,
            sessionLeaseLifetimeSeconds,
            TimeSpan.FromSeconds(workerHeartbeatTimeoutSeconds),
            topology,
            credentials)
        {
            MetricsInterval = TimeSpan.FromSeconds(metricsIntervalSeconds)
        };
    }
}
