using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Content;
using Mmorpg.GameService.Database;
using Mmorpg.GameService.Database.Migrations;
using Mmorpg.GameService.Economy;
using Mmorpg.GameService.Health;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Modules;
using Mmorpg.GameService.Quests;

namespace Mmorpg.GameService;

// Composes the platform services, the seven modules, and the host-owned database and
// health services in one place, so Program.cs and the tests build the same graph.
internal static class GameServiceComposition
{
    // Module SPIs that run inside a caller's transaction or startup. Each needs exactly one
    // implementation, because a missing one would silently skip required work.
    private static readonly Type[] SingleImplementationSpis =
    [
        typeof(ShardGroups),
        typeof(IGroupNotes),
        typeof(IAccountDirectory),
        typeof(IDirectoryNotes),
        typeof(IDirectoryPlays),
        typeof(IGroupCharacters),
        typeof(IGroupMoves),
        typeof(IGroupItems),
        typeof(IGroupPlays),
        typeof(IGroupShards),
        typeof(ICharacterLifecycleHandler),
        typeof(ICharacterPreviewEquipment),
        typeof(ICharacterPresence),
        typeof(ISimulationCharacterStateProvider),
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
            new AccountsModule(configuration.Accounts),
            new CharactersModule(configuration.Characters),
            new PlacementModule(configuration.Placement),
            new ItemsModule(configuration.Items),
            new QuestsModule(configuration.Quests),
            new EconomyModule(),
            new ContentModule(configuration.Content)
        ];
    }

    public static GameServiceSchema CreateSchema(GameServiceConfiguration configuration)
    {
        return GameServiceSchema.Create(
            LegacyBaselineMigrations.All,
            CreateModules(configuration));
    }

    public static IServiceCollection AddGameService(
        this IServiceCollection services,
        GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddGameServicePlatform(configuration.Platform);
        services.AddSingleton(CreateSchema(configuration));
        services.AddSingleton<GameServiceDatabaseInitializer>();
        services.AddSingleton<PostgresHealthProbe>();
        services.AddSingleton<GameServiceHealthService>();
        foreach (var module in CreateModules(configuration))
        {
            module.AddServices(services);
        }

        // The directory and the one Shard Group run in this process, so what the directory asks of
        // the group is a call of a method.
        services.AddSingleton(provider => new ShardGroups(
        [
            new ShardGroup(
                configuration.Placement.ShardGroupId,
                provider.GetRequiredService<IGroupNotes>(),
                provider.GetRequiredService<IGroupPlays>(),
                provider.GetRequiredService<IGroupCharacters>(),
                provider.GetRequiredService<IGroupMoves>(),
                provider.GetRequiredService<IGroupItems>(),
                provider.GetRequiredService<IGroupShards>())
            {
                SessionLease = TimeSpan.FromSeconds(configuration.Placement.SessionLeaseLifetimeSeconds)
            }
        ]));
        ValidateSpis(services);
        return services;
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

    // UseRouting stays implicit, so WebApplication inserts it first and the endpoint is
    // known to the distributed rate limiter and the sensitive response middleware. The
    // forwarded headers come first, so everything after them sees the client's address. The
    // in-process limiter runs after authorization, so the account limits know the account.
    public static WebApplication UseGameServicePipeline(this WebApplication app)
    {
        app.UseForwardedClientAddresses();
        app.UseApiPipeline();
        AccountsModule.UseDistributedAuthenticationRateLimiting(app);
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        return app;
    }

    // Kestrel's request limits and the host's shutdown timeout, from the Http section and the
    // item request body limit, as docs/SERVICE_FEATURES.md describes under Behind A Proxy.
    public static WebApplicationBuilder ConfigureGameServiceHost(
        this WebApplicationBuilder builder,
        GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        var http = configuration.Platform.Http;
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = configuration.Items.Operations.MaximumHttpRequestBodyBytes;
            options.Limits.MaxRequestHeadersTotalSize = http.MaxRequestHeadersTotalSizeBytes;
            options.Limits.MaxRequestHeaderCount = http.MaxRequestHeaderCount;
            options.Limits.MaxRequestLineSize = http.MaxRequestLineSizeBytes;
            options.Limits.RequestHeadersTimeout = http.RequestHeadersTimeout;
            options.Limits.KeepAliveTimeout = http.KeepAliveTimeout;
        });
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = http.ShutdownTimeout);
        return builder;
    }

    public static IEndpointRouteBuilder MapGameService(
        this IEndpointRouteBuilder app,
        GameServiceConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        app.MapGameServiceHealthEndpoints();
        foreach (var module in CreateModules(configuration))
        {
            module.MapEndpoints(app);
        }

        return app;
    }
}
