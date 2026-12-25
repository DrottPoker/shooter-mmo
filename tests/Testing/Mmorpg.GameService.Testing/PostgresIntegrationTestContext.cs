using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Mmorpg.GameProtocol;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Content;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameSimulation;
using Mmorpg.Server.Common.Contracts;
using Mmorpg.Server.Common.Items;
using Mmorpg.Server.Common.Quests;
using Mmorpg.Server.Common.Worlds;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Testing;

// By default GameService and the directory in one process on one database, so a gameplay test needs
// no second service. It can also be a Shard Group alone, or a game from before the directory had a
// database of its own.
internal sealed class PostgresIntegrationTestContext : PostgresTestContext
{
    // Built once per test run, then copied for every context that initializes its database.
    private static readonly PostgresTestTemplate InitializedTemplate = new(
        "initialized",
        async connectionString =>
        {
            await using var context = new PostgresIntegrationTestContext(null, connectionString);
            await context.InitializeDatabaseAsync();
        });

    private static readonly PostgresTestTemplate ShardGroupTemplate = new(
        "shardgroup",
        async connectionString =>
        {
            await using var context = new PostgresIntegrationTestContext(null, connectionString, isShardGroupAlone: true);
            await context.DatabaseInitializer.InitializeAsync(CancellationToken.None);
        });

    private static readonly PostgresTestTemplate OldGameTemplate = new(
        "oldgame",
        async connectionString =>
        {
            await using var context = new PostgresIntegrationTestContext(
                null, connectionString, changeServices: UseSchemaOfAnOldGame);
            await context.DatabaseInitializer.InitializeAsync(CancellationToken.None);
        });

    private PostgresIntegrationTestContext(
        PostgresTestDatabaseLease? lease,
        string connectionString,
        Func<GameServiceConfiguration, GameServiceConfiguration>? configure = null,
        Action<IServiceCollection>? changeServices = null,
        bool isShardGroupAlone = false)
        : this(lease, connectionString, CreateSettings(), CreateConfiguration(connectionString, configure), changeServices, isShardGroupAlone)
    {
    }

    private PostgresIntegrationTestContext(
        PostgresTestDatabaseLease? lease,
        string connectionString,
        IConfiguration configuration,
        GameServiceConfiguration gameServiceConfiguration,
        Action<IServiceCollection>? changeServices,
        bool isShardGroupAlone)
        : base(lease, connectionString, (services, dataSource) =>
        {
            services.AddSingleton(configuration);
            if (isShardGroupAlone)
            {
                services.AddShardGroupForTests(dataSource, gameServiceConfiguration);
            }
            else
            {
                services.AddGameServiceForTests(dataSource, gameServiceConfiguration);
            }

            changeServices?.Invoke(services);
        })
    {
        Configuration = configuration;
        GameServiceConfiguration = gameServiceConfiguration;
        CatalogSource = Services.GetRequiredService<ItemCatalogSource>();
        ItemCatalogSeeder = Services.GetRequiredService<ItemCatalogSeeder>();
        CharacterItemStateBootstrapper = Services.GetRequiredService<CharacterItemStateBootstrapper>();
        ItemQueryService = Services.GetRequiredService<ItemQueryService>();
        ItemTransactionService = Services.GetRequiredService<ItemTransactionService>();
        AccountItemMutationService = Services.GetRequiredService<AccountItemMutationService>();
        SimulationItemMutationService = Services.GetRequiredService<SimulationItemMutationService>();
        CorpseService = Services.GetRequiredService<CorpseService>();
        ItemPolicyService = new ItemPolicyService(ItemTransactionService);
        QuestItemService = new QuestItemService(ItemTransactionService);
        ShardService = Services.GetRequiredService<ShardService>();
        SimulationSessionService = Services.GetRequiredService<SimulationSessionService>();
        SimulationSessionComparisonService = Services.GetRequiredService<SimulationSessionComparisonService>();
        SimulationWorkerRegistryService = Services.GetRequiredService<SimulationWorkerRegistryService>();
        SimulationTopologySeeder = Services.GetRequiredService<SimulationTopologySeeder>();
    }

    public ItemCatalogSource CatalogSource { get; }

    public ItemCatalogSeeder ItemCatalogSeeder { get; }

    public CharacterItemStateBootstrapper CharacterItemStateBootstrapper { get; }

    public ItemQueryService ItemQueryService { get; }

    public ItemTransactionService ItemTransactionService { get; }

    public AccountItemMutationService AccountItemMutationService { get; }

    public SimulationItemMutationService SimulationItemMutationService { get; }

    public CorpseService CorpseService { get; }

    public ItemPolicyService ItemPolicyService { get; }

    public QuestItemService QuestItemService { get; }

    public IConfiguration Configuration { get; }

    public GameServiceConfiguration GameServiceConfiguration { get; }

    public ShardService ShardService { get; }

    public SimulationSessionService SimulationSessionService { get; }

    public SimulationSessionComparisonService SimulationSessionComparisonService { get; }

    public SimulationWorkerRegistryService SimulationWorkerRegistryService { get; }

    public SimulationTopologySeeder SimulationTopologySeeder { get; }

    // Every context owns a fresh database: an empty public schema, or with initializeDatabase
    // a copy of the initialized template, which equals a database that just ran
    // InitializeDatabaseAsync.
    public static async Task<PostgresIntegrationTestContext> CreateAsync(
        bool initializeDatabase = true,
        bool heartbeatSeedShard = true)
    {
        var context = await LeaseAsync(
            initializeDatabase ? InitializedTemplate : PostgresTestTemplate.Empty,
            (lease, connectionString) => new PostgresIntegrationTestContext(lease, connectionString));
        return initializeDatabase && heartbeatSeedShard ? await WithSeedShardAsync(context) : context;
    }

    // GameService as it runs live, without its background services: a Shard Group with nothing of the
    // directory in its database. The test puts its directory in place of the clients.
    public static Task<PostgresIntegrationTestContext> CreateShardGroupAsync(
        Func<GameServiceConfiguration, GameServiceConfiguration>? configure = null,
        Action<IServiceCollection>? changeServices = null,
        bool withOneConnection = false,
        bool isInitialized = true)
    {
        return LeaseAsync(
            isInitialized ? ShardGroupTemplate : PostgresTestTemplate.Empty,
            (lease, connectionString) => new PostgresIntegrationTestContext(
                lease,
                withOneConnection ? OneConnectionTo(connectionString) : connectionString,
                configure,
                changeServices,
                isShardGroupAlone: true));
    }

    // A game that has not been imported: the last release with the directory's tables in the database
    // of GameService, and everything that this kit can do with them.
    public static async Task<PostgresIntegrationTestContext> CreateOldGameAsync()
    {
        return await WithSeedShardAsync(await LeaseAsync(
            OldGameTemplate,
            (lease, connectionString) => new PostgresIntegrationTestContext(
                lease, connectionString, changeServices: UseSchemaOfAnOldGame)));
    }

    // A second GameService on the same database whose pool holds one connection.
    public PostgresIntegrationTestContext WithOneConnection()
    {
        return new PostgresIntegrationTestContext(null, OneConnectionTo(ConnectionString));
    }

    // GameService's migrations and startup seeds, and then the directory's tables next to them. The
    // worker heartbeat stays per test, because it records the current time.
    public async Task InitializeDatabaseAsync()
    {
        await DatabaseInitializer.InitializeAsync(CancellationToken.None);
        await DirectoryInOneDatabase.AddTablesAsync(DataSource);
    }

    private static async Task<PostgresIntegrationTestContext> LeaseAsync(
        PostgresTestTemplate template,
        Func<PostgresTestDatabaseLease, string, PostgresIntegrationTestContext> create)
    {
        var lease = await PostgresTestDatabase.LeaseAsync(template);
        try
        {
            return create(lease, lease.ConnectionString);
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }

    private static async Task<PostgresIntegrationTestContext> WithSeedShardAsync(PostgresIntegrationTestContext context)
    {
        try
        {
            await context.HeartbeatWorkerAsync();
            return context;
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    private static void UseSchemaOfAnOldGame(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton(DirectoryInOneDatabase.SchemaOfAnOldGame()));
    }

    private static GameServiceConfiguration CreateConfiguration(
        string connectionString,
        Func<GameServiceConfiguration, GameServiceConfiguration>? configure)
    {
        var configuration = GameServiceTestComposition.CreateConfiguration(connectionString);
        return configure?.Invoke(configuration) ?? configuration;
    }

    private static IConfiguration CreateSettings()
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Simulation:JoinTicketLifetimeSeconds"] = "30",
                ["Simulation:SessionLeaseLifetimeSeconds"] = "60",
                ["Simulation:WorkerHeartbeatTimeoutSeconds"] = "30",
                ["Items:CatalogPath"] = RepositoryPaths.ItemCatalogFixtureRuntimePath
            })
            .Build();
    }

    // The fixture catalog GameService mirrors in tests, which a worker heartbeat reports.
    public static string FixtureItemCatalogRevision => FixtureCatalogRevision.Value;

    private static readonly Lazy<string> FixtureCatalogRevision = new(() =>
        ItemCatalogFileLoader.Load(RepositoryPaths.ItemCatalogFixtureRuntimePath).Revision);

    // The fixture quest catalog GameService mirrors in tests, which a worker heartbeat reports.
    public static string FixtureQuestCatalogRevision => FixtureQuestRevision.Value;

    private static readonly Lazy<string> FixtureQuestRevision = new(() =>
        QuestCatalogFileLoader.Load(RepositoryPaths.QuestCatalogFixtureRuntimePath).Revision);

    private static readonly Lazy<ContentFileStore> ServedFiles = new(() =>
        ContentFileLoader.Load(GameServiceTestComposition.CreateContentOptions()));

    public static string FixtureContentRevision => ServedFiles.Value.Revision;

    public static string FixtureAbilityCatalogRevision =>
        ServedFiles.Value.FindCatalog(ContentFileKinds.AbilityCatalog)!.Revision;

    public static SimulationWorkerHeartbeatRequest CreateHeartbeatRequest(
        string runtimeId = "integration-worker-runtime",
        string host = "127.0.0.1",
        int udpPort = 27015,
        string workerShardId = "local-shard-1")
    {
        return new SimulationWorkerHeartbeatRequest(
            "local-fleet",
            "local-node-1",
            workerShardId,
            "development-world-1",
            runtimeId,
            DateTime.UtcNow.AddMinutes(-1),
            host,
            udpPort,
            100,
            0,
            RealtimeProtocol.Version,
            GameSimulationCompatibility.Revision,
            "integration-collision-revision",
            FixtureItemCatalogRevision,
            FixtureQuestCatalogRevision,
            FixtureAbilityCatalogRevision,
            ServiceContract.Version);
    }

    // Tells the directory how the group's plays stand, as GameService does right after each change.
    public Task ReportPlaysAsync()
    {
        return Services.GetRequiredService<SimulationPlayReporter>().ReportAsync(CancellationToken.None);
    }

    // Tells the directory about the group's Shards, as GameService does every few seconds.
    public Task ReportShardsAsync()
    {
        return Services.GetRequiredService<ShardReporter>().ReportAsync(CancellationToken.None);
    }

    // The join of a character by a client of this build: the protocol version and simulation
    // revision that the heartbeat request above reports, so the join fits the test worker.
    public static JoinShardRequest CreateJoinRequest(Guid characterId)
    {
        return new JoinShardRequest(
            characterId,
            RealtimeProtocol.Version,
            GameSimulationCompatibility.Revision,
            "development-world-1",
            "integration-collision-revision",
            ContentRevision: FixtureContentRevision);
    }

    public async Task<IntegrationPlayer> RegisterPlayerAsync(
        string email = "integration@example.com",
        string username = "integration_player",
        string characterName = "Integration Hero")
    {
        var registration = await AccountService.RegisterAsync(
            new RegisterAccountRequest(email, username, "TestPass123!"),
            CancellationToken.None);

        Assert.True(registration.Succeeded, registration.Error?.Message);

        var authenticatedAccount = await SessionService.AuthenticateTokenAsync(
            registration.Value!.SessionToken,
            CancellationToken.None);

        Assert.NotNull(authenticatedAccount);

        var character = await CharacterService.CreateAsync(
            registration.Value.AccountId,
            new CreateCharacterRequest(characterName),
            CancellationToken.None);

        Assert.True(character.Succeeded, character.Error?.Message);

        return new IntegrationPlayer(
            registration.Value,
            authenticatedAccount!,
            character.Value!);
    }

    public async Task AddShardAsync(string shardId)
    {
        await using var command = DataSource.CreateCommand(
            """
            insert into shards (id, display_name, world_id, fleet_id, rule_set)
            values (@ShardId, @DisplayName, 'development-world-1', 'local-fleet', 'mvp-open-risk');
            """);

        command.Parameters.AddWithValue("ShardId", shardId);
        command.Parameters.AddWithValue("DisplayName", shardId);
        await command.ExecuteNonQueryAsync();
        await HeartbeatShardAsync(shardId);
    }

    // Sends the registry heartbeat of the worker of a Shard that AddShardAsync added.
    public async Task HeartbeatShardAsync(string shardId)
    {
        var workerId = $"worker-{shardId}";
        var heartbeat = await SimulationWorkerRegistryService.HeartbeatAsync(
            workerId,
            CreateHeartbeatRequest(
                runtimeId: $"runtime-{shardId}",
                udpPort: 27016,
                workerShardId: shardId),
            CancellationToken.None);
        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);
    }

    // Sends the registry heartbeat of the local worker, which renews the lease that all its sessions
    // live on, confirms the given changes, and brings the ones that remain.
    public async Task<SimulationWorkerHeartbeatResponse> HeartbeatWorkerAsync(
        IEnumerable<SimulationSessionChange>? confirmed = null,
        string runtimeId = "integration-worker-runtime")
    {
        var heartbeat = await SimulationWorkerRegistryService.HeartbeatAsync(
            "local-simulation-worker-1",
            CreateHeartbeatRequest(runtimeId) with
            {
                ConfirmedSessionChanges = confirmed?
                    .Select(change => new SimulationSessionChangeConfirmation(change.SimulationSessionId, change.Revision))
                    .ToArray()
            },
            CancellationToken.None);
        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);
        return heartbeat.Value!;
    }

    // Ends the session lease of every worker, as if none had renewed it for its whole length.
    public Task ExpireSessionLeasesAsync()
    {
        return ExecuteAsync(
            "update simulation_workers set session_lease_expires_at = now() - interval '1 second' where session_lease_expires_at is not null;");
    }

    // A session as its worker holds it with what its join gave it.
    public static SimulationSessionComparisonEntry CreateComparisonEntry(ConsumedSimulationJoinTicketResponse session)
    {
        return new SimulationSessionComparisonEntry(session.SimulationSessionId, session.SimulationSessionToken)
        {
            ItemStateRevision = session.ItemStateRevision,
            BlockRevision = session.BlockRevision,
            ChatMutedUntil = session.ChatMutedUntil
        };
    }

    // Compares the complete list of a worker runtime's sessions and returns the differences.
    public async Task<SimulationSessionDifference[]> CompareSessionsAsync(
        IEnumerable<SimulationSessionComparisonEntry> sessions,
        string workerId = "local-simulation-worker-1",
        string runtimeId = "integration-worker-runtime")
    {
        var comparison = await SimulationSessionComparisonService.CompareAsync(
            workerId,
            new SimulationSessionComparisonRequest(runtimeId, sessions.ToArray()),
            CancellationToken.None);
        Assert.True(comparison.Succeeded, comparison.Error?.Message);
        return comparison.Value!.Differences;
    }

    // Compares a list of one session, and returns what the worker must change on it: null when the
    // session lives and what its join gave the worker is still true.
    public async Task<SimulationSessionDifference?> CompareSessionAsync(
        ConsumedSimulationJoinTicketResponse session,
        string runtimeId = "integration-worker-runtime")
    {
        var difference = (await CompareSessionsAsync([CreateComparisonEntry(session)], runtimeId: runtimeId))
            .SingleOrDefault();
        Assert.True(difference is null || difference.SimulationSessionId == session.SimulationSessionId);
        return difference;
    }

    // Sets a character's gold through the wallet, with a Development ledger row for the
    // difference, as the Development item tool does, so the economy audit finds the ledger whole.
    public async Task SetCurrencyAsync(Guid characterId, long balance)
    {
        var wallet = Services.GetRequiredService<ICharacterWallet>();
        await using var connection = await DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand(
            "select currency from characters where id = @CharacterId for no key update;",
            connection,
            transaction);
        command.Parameters.AddWithValue("CharacterId", characterId);
        var current = (long)(await command.ExecuteScalarAsync())!;
        var scope = new PostgresTransactionScope(connection, transaction);
        var source = new CurrencyChangeSource(CurrencySourceKinds.Development, "integration_test", null);
        var change = balance > current
            ? await wallet.CreditAsync(scope, characterId, balance - current, source, CancellationToken.None)
            : balance < current
                ? await wallet.DebitAsync(scope, characterId, current - balance, source, CancellationToken.None)
                : new CurrencyChange(true, current, current);
        Assert.True(change.Succeeded);
        await transaction.CommitAsync();
    }
}

internal sealed record IntegrationPlayer(
    AuthResponse Registration,
    AuthenticatedAccount Account,
    CharacterResponse Character);
