using Mmorpg.DirectoryService.Config;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.GameService.Platform.Retention;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.DirectoryService;

// What DirectoryService gives ServiceTelemetry: its service name and its meters.
internal static class DirectoryServiceTelemetry
{
    public const string ServiceName = "directory-service";

    public static IReadOnlyList<string> MeterNames(DirectoryServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return
        [
            .. PlatformMeters.Names,
            .. new AccountsModule(configuration.Accounts).MeterNames,
            ServiceEndpointPool.MeterName,
            ServiceTelemetry.NpgsqlInstrumentationName
        ];
    }

    public static WebApplicationBuilder AddDirectoryServiceTelemetry(
        this WebApplicationBuilder builder,
        DirectoryServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        return builder.AddServiceTelemetry(
            ServiceName,
            configuration.Telemetry,
            typeof(DirectoryServiceTelemetry).Assembly,
            MeterNames(configuration));
    }
}
