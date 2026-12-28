using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Content;
using Mmorpg.GameService.Database;
using Mmorpg.GameService.Database.Migrations;
using Mmorpg.GameService.Economy;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Operators;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Health;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Modules;
using Mmorpg.GameService.Quests;

namespace Mmorpg.GameService;

// Composes the platform services, the seven modules of a Shard Group, the calls with the directory in
// another process, and the schema and account rate limits that the host owns in one place, so
// Program.cs and the tests build the same graph.
internal static class GameServiceComposition
{
    // Module SPIs that run inside a caller's transaction or startup. Each needs exactly one
    // implementation, because a missing one would silently skip required work.
    private static readonly Type[] SingleImplementationSpis =
    [
        typeof(IGroupNotes),
        typeof(IAccountDirectory),
        typeof(IDirectoryNotes),
        typeof(IDirectoryPlays),
        typeof(IDirectoryShards),
        typeof(IAccountLogins),
        typeof(IGroupCharacters),
        typeof(IGroupMoves),
        typeof(IGroupItems),
        typeof(IGroupPlays),
        typeof(IGroupShards),
        typeof(ICharacterLifecycleHandler),
        typeof(ICharacterPreviewEquipment),
        typeof(ICharacterPresence),
        typeof(ISimulationCharacterStateProvider),
        typeof(ISimulationCharacterOrders),
        typeof(IShardWorldLocalStateProbe),
        typeof(IItemCatalogRevisionProvider),
        typeof(IQuestCatalogRevisionProvider),
        typeof(IServedContent),
        typeof(IQuestDropDemand),
        typeof(IItemCatalogReferences)
    ];

    // Modules in dependency order. Services register and routes map in this order.
    public static IReadOnlyList<IGameServiceModule> CreateModules(
        GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return
        [
            new CharactersModule(configuration.Characters),
            new PlacementModule(configuration.Placement),
            new ItemsModule(configuration.Items),
            new QuestsModule(configuration.Quests),
            new EconomyModule(),
            new OperatorsModule(),
            new ContentModule(configuration.Content)
        ];
    }

    // The migrations of no module: those from before the modules, and those of the directory's tables.
    public static IReadOnlyList<DatabaseMigration> HostMigrations { get; } =
        [.. LegacyBaselineMigrations.All, .. DirectoryMigrations.All];

    public static ServiceSchema CreateSchema(GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return ServiceSchema.Create(
            configuration.Platform.Service,
            GameServiceSchema.FrozenHistory,
            HostMigrations,
            CreateModules(configuration));
    }

    public static IServiceCollection AddGameService(
        this IServiceCollection services,
        GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddGameServicePlatform(configuration.Platform);
        services.AddSingleton(CreateSchema(configuration));
        services.AddSingleton<ServiceDatabaseInitializer>();
        services.AddAccountRateLimits(configuration.AccountRateLimits);
        foreach (var module in CreateModules(configuration))
        {
            module.AddServices(services);
        }

        services.AddDirectoryCalls(configuration.Directory, configuration.Placement.ShardGroupId);
        ValidateSpis(services);
        return services;
    }

    // The directory in another process, in both directions. Nothing connects before the first call,
    // and neither a start nor readiness makes one, so a directory that is down stops no player who
    // is in a World.
    private static void AddDirectoryCalls(this IServiceCollection services, DirectorySettings directory, string groupId)
    {
        services.AddShardGroupAuthentication(new ShardGroupSecrets([KeyValuePair.Create(groupId, directory.Secret)]));
        services.AddSingleton(provider => new ServiceConnection(
            "DirectoryService",
            directory.ServiceAddresses,
            groupId,
            directory.Secret,
            DirectoryClient.Unavailable,
            provider.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton(provider => new DirectoryClient(
            provider.GetRequiredService<ServiceConnection>().Caller, groupId));
        services.AddSingleton<IAccountDirectory>(provider => provider.GetRequiredService<DirectoryClient>());
        services.AddSingleton<IDirectoryNotes>(provider => provider.GetRequiredService<DirectoryClient>());
        services.AddSingleton<IDirectoryPlays>(provider => provider.GetRequiredService<DirectoryClient>());
        services.AddSingleton<IDirectoryShards>(provider => provider.GetRequiredService<DirectoryClient>());
        services.AddSingleton<IAccountLogins>(provider => provider.GetRequiredService<DirectoryClient>());
    }

    public static void ValidateSpis(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var errors = SingleImplementationSpis
            .Select(spi => (
                Spi: spi,
                Count: services.Count(descriptor => descriptor.ServiceType == spi)))
            .Where(entry => entry.Count != 1)
            .Select(entry =>
                $"- {entry.Spi.FullName} has {entry.Count} implementations, but exactly one is required.")
            .ToArray();
        if (errors.Length > 0)
        {
            throw new InvalidOperationException(
                "GameService module composition is invalid:" + Environment.NewLine
                + string.Join(Environment.NewLine, errors));
        }
    }

    // UseRouting stays implicit, so WebApplication inserts it first and the endpoint is known to the
    // sensitive response middleware. The forwarded headers come first, so everything after them sees
    // the client's address. The limiter runs after authorization, so the account limits know the
    // account.
    public static WebApplication UseGameServicePipeline(this WebApplication app)
    {
        app.UseForwardedClientAddresses();
        app.UseApiPipeline();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        return app;
    }

    // The options of the item operations say how large a request body may be.
    public static WebApplicationBuilder ConfigureGameServiceHost(
        this WebApplicationBuilder builder,
        GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        return builder.ConfigureServiceLimits(
            configuration.Platform.Http,
            configuration.Items.Operations.MaximumHttpRequestBodyBytes);
    }

    public static IEndpointRouteBuilder MapGameService(
        this IEndpointRouteBuilder app,
        GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        app.MapServiceHealthEndpoints();
        foreach (var module in CreateModules(configuration))
        {
            module.MapEndpoints(app);
        }

        app.MapGroupCalls();
        return app;
    }
}
