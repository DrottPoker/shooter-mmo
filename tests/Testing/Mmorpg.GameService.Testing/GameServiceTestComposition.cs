using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Mmorpg.GameService;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Content;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.Development;
using Mmorpg.GameService.Items.StackStress;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Quests;
using Mmorpg.Server.Common.Worlds;
using Mmorpg.Testing;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Text;
using Npgsql;

namespace Mmorpg.GameService.Testing;

// Builds the production service graphs for tests. The test owns the data source, and the background
// services are removed so tests control all work.
internal static class GameServiceTestComposition
{
    // A secret that no environment refuses, for calls that never leave the process.
    private const string DirectorySecret = "the-secret-of-group-1-in-the-gameplay-tests";

    // GameService with the directory in the same process and the default test configuration. Module
    // test projects use this overload, because a kit member typed with a host configuration type is
    // inaccessible to them.
    public static IServiceCollection AddGameServiceForTests(
        this IServiceCollection services,
        NpgsqlDataSource dataSource)
    {
        return services.AddGameServiceForTests(
            dataSource,
            CreateConfiguration(dataSource.ConnectionString));
    }

    public static IServiceCollection AddGameServiceForTests(
        this IServiceCollection services,
        NpgsqlDataSource dataSource,
        GameServiceConfiguration configuration,
        AccountsModuleOptions? accounts = null)
    {
        services.AddLogging();
        services.AddGameService(configuration);
        DirectoryInOneDatabase.Add(services, configuration, accounts ?? DirectoryInOneDatabase.CreateOptions());
        services.Replace(ServiceDescriptor.Singleton(dataSource));
        services.RemoveServerBackgroundServices();
        return services;
    }

    // GameService as it runs live, which reaches the directory only through its clients.
    public static IServiceCollection AddShardGroupForTests(
        this IServiceCollection services,
        NpgsqlDataSource dataSource,
        GameServiceConfiguration configuration)
    {
        services.AddLogging();
        services.AddGameService(configuration);
        services.Replace(ServiceDescriptor.Singleton(dataSource));
        services.RemoveServerBackgroundServices();
        return services;
    }

    public static void RemoveServerBackgroundServices(this IServiceCollection services)
    {
        var backgroundServices = services
            .Where(descriptor => descriptor.ServiceType == typeof(IHostedService)
                && descriptor.ImplementationType?.Assembly.GetName().Name?.StartsWith(
                    "Mmorpg.GameService",
                    StringComparison.Ordinal) == true)
            .ToArray();
        foreach (var descriptor in backgroundServices)
        {
            services.Remove(descriptor);
        }
    }

    // A standalone service provider for tests that need services without a web host.
    // Module test projects use this overload, so they never name host configuration types.
    public static ServiceProvider BuildServiceProvider(NpgsqlDataSource dataSource)
    {
        return BuildServiceProvider(dataSource, CreateConfiguration(dataSource.ConnectionString));
    }

    public static ServiceProvider BuildServiceProvider(
        NpgsqlDataSource dataSource,
        GameServiceConfiguration configuration,
        AccountsModuleOptions? accounts = null)
    {
        var services = new ServiceCollection();
        services.AddGameServiceForTests(dataSource, configuration, accounts);
        return services.BuildServiceProvider(validateScopes: true);
    }

    public static NpcItemLifecycleOptions FixtureNpcLifecycle { get; } = new(100);

    // The settings every integration test runs with. Nothing answers at the address of the directory.
    public static GameServiceConfiguration CreateConfiguration(string postgresConnectionString)
    {
        var topology = new SimulationTopologyConfig(
            [new FleetBootstrapConfig("local-fleet", "Local Development", "LOCAL")],
            [new SimulationNodeBootstrapConfig("local-node-1", "local-fleet", "Local Node 1")],
            [new ShardBootstrapConfig(
                "local-shard-1",
                "local-fleet",
                "Local Shard 1",
                "mvp-open-risk")]);
        return new GameServiceConfiguration(
            new PlatformOptions(
                GameServiceIdentity.Value,
                postgresConnectionString,
                TimeSpan.FromSeconds(1),
                RunMigrationsOnStartup: true),
            new DirectorySettings(ShardGroups.First, [new Uri("http://127.0.0.1:1")], DirectorySecret),
            AccountRateLimits.Default,
            new CharactersModuleOptions
            {
                AppearancePath = RepositoryPaths.CharacterAppearancePath,
                ProgressionRulesPath = RepositoryPaths.ProgressionRulesPath
            },
            new PlacementModuleOptions(
                30,
                60,
                TimeSpan.FromSeconds(30),
                topology,
                new SimulationWorkerCredentials([], null))
            {
                Worlds = WorldManifestCatalog.FromManifests(
                    WorldManifestFileStore.LoadAll(RepositoryPaths.Worlds))
            },
            // Tests run against the test-owned item and quest catalogs, not the game content.
            new ItemsModuleOptions(
                new ItemCatalogSource(RepositoryPaths.ItemCatalogFixtureRuntimePath),
                ItemOperationsOptions.CreateDefaults(),
                FixtureNpcLifecycle,
                new StackStressFixtureOptions(false, string.Empty))
            {
                DevelopmentItemPackages = new DevelopmentItemPackageSource(
                    ContentLayout.DevelopmentItemPackagesPath(RepositoryPaths.ItemCatalogFixtureContent))
            },
            new QuestsModuleOptions(new QuestCatalogSource(RepositoryPaths.QuestCatalogFixtureRuntimePath))
            {
                DevelopmentQuestTools = true
            },
            CreateContentOptions());
    }

    // Content serves the same fixture catalogs that the Items and Quests modules run with,
    // the generated ability catalog that SimulationWorker runs with, and the generated text
    // tables of the source locale.
    public static ContentModuleOptions CreateContentOptions(string? baseUrl = null)
    {
        return new ContentModuleOptions(
            RepositoryPaths.ItemCatalogFixtureRuntimePath,
            RepositoryPaths.QuestCatalogFixtureRuntimePath,
            ContentLayout.GeneratedAbilityCatalogPath(RepositoryPaths.Generated),
            ContentLayout.GeneratedTextDirectory(RepositoryPaths.Generated, TextTableFormat.SourceLocale),
            baseUrl,
            ContentModuleOptions.DefaultRateLimitPermitLimit,
            TimeSpan.FromSeconds(ContentModuleOptions.DefaultRateLimitWindowSeconds));
    }
}
