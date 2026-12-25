using Mmorpg.GameService.Config;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.GameService.Platform.Retention;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.GameService;

// What GameService gives ServiceTelemetry: its service name, and its meters, which are Platform's,
// those that every module declares, that of the calls to the directory, and Npgsql's.
internal static class GameServiceTelemetry
{
    public const string ServiceName = "game-service";

    // On every metric, log and trace of the process, so an alert says which Shard Group it is about.
    public const string ShardGroupAttribute = "mmorpg.shard_group.id";

    public static IReadOnlyList<string> MeterNames(GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return
        [
            .. PlatformMeters.Names,
            .. GameServiceComposition.CreateModules(configuration)
                .SelectMany(module => module.MeterNames)
                .Distinct(StringComparer.Ordinal),
            ServiceEndpointPool.MeterName,
            ServiceTelemetry.NpgsqlInstrumentationName
        ];
    }

    public static WebApplicationBuilder AddGameServiceTelemetry(
        this WebApplicationBuilder builder,
        GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        return builder.AddServiceTelemetry(
            ServiceName,
            configuration.Telemetry,
            typeof(GameServiceTelemetry).Assembly,
            MeterNames(configuration),
            new KeyValuePair<string, object>(ShardGroupAttribute, configuration.Placement.ShardGroupId));
    }
}
