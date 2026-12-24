using Mmorpg.DirectoryService.Config;
using Mmorpg.DirectoryService.Database;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Health;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.DirectoryService;

// Composes Platform, the Accounts module, and the Shard Groups in other processes in one place, so
// Program.cs and the tests build the same graph.
internal static class DirectoryServiceComposition
{
    // The largest body of a route that players and SocialService call, as in GameService. The largest
    // report of a group is far bigger, so every call of a group has a limit of its own, which is
    // ServiceCallEndpoints.MaximumRequestBytes.
    public const long MaximumRequestBodyBytes = 256 * 1024;

    public static IServiceCollection AddDirectoryService(
        this IServiceCollection services,
        DirectoryServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddGameServicePlatform(configuration.Platform);
        services.AddSingleton(DirectorySchema.Create());
        services.AddSingleton<ServiceDatabaseInitializer>();
        services.AddAccountRateLimits(configuration.AccountRateLimits);
        new AccountsModule(configuration.Accounts).AddServices(services);

        services.AddShardGroupAuthentication(new ShardGroupSecrets(
            configuration.ShardGroups.Select(group => KeyValuePair.Create(group.Id, group.Secret))));
        services.AddSingleton(provider => new ShardGroupConnections(
            configuration.ShardGroups, provider.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton(provider => provider.GetRequiredService<ShardGroupConnections>().Groups);

        services.AddSingleton(configuration.Import);
        services.AddSingleton<GameDatabaseImport>();
        return services;
    }

    // The pipeline of GameService, whose comment says why the order is this one.
    public static WebApplication UseDirectoryServicePipeline(this WebApplication app)
    {
        app.UseForwardedClientAddresses();
        app.UseApiPipeline();
        AccountsModule.UseDistributedAuthenticationRateLimiting(app);
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        return app;
    }

    public static WebApplicationBuilder ConfigureDirectoryServiceHost(
        this WebApplicationBuilder builder,
        DirectoryServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        return builder.ConfigureServiceLimits(configuration.Platform.Http, MaximumRequestBodyBytes);
    }

    public static IEndpointRouteBuilder MapDirectoryService(
        this IEndpointRouteBuilder app,
        DirectoryServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        app.MapServiceHealthEndpoints();
        new AccountsModule(configuration.Accounts).MapEndpoints(app);
        app.MapDirectoryCalls();
        return app;
    }
}
