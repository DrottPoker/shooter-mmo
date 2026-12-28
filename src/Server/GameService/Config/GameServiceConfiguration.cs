using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters;
using Mmorpg.GameService.Content;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.Development;
using Mmorpg.GameService.Items.StackStress;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Platform.Audit;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.GameService.Quests;
using Mmorpg.Server.Telemetry;

namespace Mmorpg.GameService.Config;

// Every validated GameService setting, loaded once before any service is registered.
// Configuration keys are unchanged; each module owns the keys it reads.
internal sealed record GameServiceConfiguration(
    PlatformOptions Platform,
    DirectorySettings Directory,
    AccountRateLimits AccountRateLimits,
    CharactersModuleOptions Characters,
    PlacementModuleOptions Placement,
    ItemsModuleOptions Items,
    QuestsModuleOptions Quests,
    ContentModuleOptions Content)
{
    // Process-level export settings; disabled unless Telemetry:OtlpEndpoint is set.
    public TelemetryOptions Telemetry { get; init; } = TelemetryOptions.Disabled;

    public static GameServiceConfiguration Load(
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var core = GameServiceCoreConfiguration.FromConfiguration(configuration);
        var environmentErrors = new List<string>(EnvironmentErrors(core, environment.IsDevelopment()));
        OperatorAuthentication.ValidateKey(configuration, environment.IsDevelopment(), environmentErrors);
        if (environmentErrors.Count > 0)
        {
            throw new InvalidOperationException(
                "GameService configuration is invalid:" + Environment.NewLine
                + string.Join(Environment.NewLine, environmentErrors.Select(error => $"- {error}")));
        }

        // Self-contained option sets report their own errors, in the original order.
        var worlds = WorldManifestCatalog.FromConfiguration(configuration);
        var developmentSimulationBots = DevelopmentSimulationBotOptions.FromConfiguration(
            configuration,
            environment.IsDevelopment());
        var stackStressFixtures = StackStressFixtureOptions.FromConfiguration(
            configuration,
            environment.IsDevelopment(),
            core.Platform.PostgresConnectionString);
        var npcItemLifecycle = NpcItemLifecycleOptions.FromConfiguration(configuration);
        var itemOperations = ItemOperationsOptions.FromConfiguration(configuration);
        var itemCatalog = ItemCatalogSource.FromConfiguration(configuration);
        var questCatalog = QuestCatalogSource.FromConfiguration(configuration);
        var telemetry = TelemetryOptions.FromConfiguration(configuration);
        var audit = AuditOptions.FromConfiguration(configuration, environment.IsDevelopment());

        // Content serves exactly the catalog files that Items and Quests load.
        var content = ContentModuleOptions.FromConfiguration(
            configuration,
            itemCatalog.RuntimeCatalogPath,
            questCatalog.RuntimeCatalogPath);

        return new GameServiceConfiguration(
            core.Platform with { Audit = audit },
            core.Directory,
            core.AccountRateLimits,
            CharactersModuleOptions.FromConfiguration(configuration),
            core.Placement with
            {
                ShardGroupId = core.Directory.ShardGroupId,
                Worlds = worlds,
                DevelopmentSimulationBots = developmentSimulationBots,
                DevelopmentLooks = environment.IsDevelopment()
            },
            new ItemsModuleOptions(
                itemCatalog,
                itemOperations,
                npcItemLifecycle,
                stackStressFixtures)
            {
                DevelopmentItemPackages = DevelopmentItemPackageSource.FromConfiguration(configuration)
            },
            new QuestsModuleOptions(questCatalog)
            {
                DevelopmentQuestTools = environment.IsDevelopment()
            },
            content)
        {
            Telemetry = telemetry
        };
    }

    // The rules that differ outside the Development environment: retention windows that only a
    // soak may shorten, real host names, a real PostgreSQL password, a real secret for
    // the calls with the directory, and one secret per worker. Development keeps today's local settings.
    internal static IReadOnlyList<string> EnvironmentErrors(
        GameServiceCoreConfiguration core,
        bool isDevelopment)
    {
        var errors = new List<string>(core.Platform.Retention.WindowErrors(isDevelopment));
        if (!isDevelopment)
        {
            errors.AddRange(core.Platform.ErrorsOutsideDevelopment());
            errors.AddRange(core.Directory.ErrorsOutsideDevelopment());
            errors.AddRange(core.Placement.SimulationWorkerCredentials.ErrorsOutsideDevelopment());
        }

        return errors;
    }
}

// The required settings of every module, validated together so one startup error
// lists every missing or invalid key.
internal sealed record GameServiceCoreConfiguration(
    PlatformOptions Platform,
    DirectorySettings Directory,
    AccountRateLimits AccountRateLimits,
    PlacementModuleOptions Placement)
{
    public static GameServiceCoreConfiguration FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var errors = new List<string>();
        var platform = PlatformOptions.Read(GameServiceIdentity.Value, configuration, errors);
        var directory = DirectorySettings.Read(configuration, errors);
        var accountRateLimits = AccountRateLimits.Read(configuration, errors);
        var placement = PlacementModuleOptions.ReadCore(configuration, errors);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "GameService configuration is invalid:" + Environment.NewLine
                + string.Join(Environment.NewLine, errors.Select(error => $"- {error}")));
        }

        return new GameServiceCoreConfiguration(platform, directory, accountRateLimits, placement);
    }
}
