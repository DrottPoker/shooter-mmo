using Mmorpg.GameService.Config;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.GameService.Platform.Retention;

namespace Mmorpg.GameService;

// What GameService gives ServiceTelemetry: its service name, and its meters, which are Platform's,
// those that every module declares, and Npgsql's.
internal static class GameServiceTelemetry
{
    public const string ServiceName = "game-service";

    public static IReadOnlyList<string> MeterNames(GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return
        [
            .. PlatformMeters.Names,
            .. GameServiceComposition.CreateModules(configuration)
                .SelectMany(module => module.MeterNames)
                .Distinct(StringComparer.Ordinal),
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
            MeterNames(configuration));
    }
}
