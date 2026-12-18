using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Mmorpg.GameSimulation;
using Mmorpg.Server.Common.Characters;
using Mmorpg.SimulationWorker.Appearance;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Corpses;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Quests;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.SimulationWorker.Registry;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.SimulationWorker.WorldActors;
using Mmorpg.SimulationWorker.WorldCollision;
using Mmorpg.Testing;
using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Characters;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Quests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

internal sealed class RealtimeServerHarnessOptions
{
    public bool EnableWorldActors { get; init; }

    public bool EnableLiveMobCorpses { get; init; }

    public TimeSpan JoinHandshakeTimeout { get; init; } = TimeSpan.FromSeconds(2);

    public UdpQuotaConfig? UdpQuotas { get; init; }

    public InterestManagementConfig? InterestManagement { get; init; }

    public IReadOnlyList<IWorldActorCapabilityHandler> CapabilityHandlers { get; init; } = [];

    public SimulationWorkerRegistrationLease? RegistrationLease { get; init; }

    public IReadOnlyList<TimeSpan>? DetachedReleaseRetryDelays { get; init; }

    public bool ProvideMetrics { get; init; } = true;

    // Combat runs with these rules, items, and Shard rule; without them it uses the defaults.
    public CombatRules? CombatRules { get; init; }

    public ItemCatalogRuntimeDocument? ItemCatalog { get; init; }

    public bool PlayerVersusPlayer { get; init; }

    // Lets players use the development admin tools, as a Development worker does.
    public bool EnableAdminTools { get; init; }

    public ICombatRandom? CombatRandom { get; init; }

    // The ability catalog of combat and of the ability bars; without it no ability exists and
    // every default bar is empty.
    public AbilityCatalogRuntimeDocument? Abilities { get; init; }

    // Replaces the compiled actor runtime of the development World.
    public WorldActorRuntime? WorldActorDocument { get; init; }

    // Mobs that die leave corpses through the real lifecycle service.
    public bool EnableMobCorpses { get; init; }

    // Players get their quest log at join, and quest actions run through the quests capability
    // and quest intents against the fixture quest catalog.
    public bool EnableQuests { get; init; }

    // Replaces the fixture quest catalog when quests run.
    public QuestCatalogRuntimeDocument? QuestCatalog { get; init; }

    // Replaces the default checkpoint interval of 30 seconds.
    public TimeSpan? CharacterCheckpointInterval { get; init; }

    // Replaces the default 20 seconds that a body stays after its connection ended.
    public int? LingeringBodySeconds { get; init; }

    // Streams collision chunks around the players, the spawn, and moving Mobs, as a worker with
    // World collision does; without it the collision streaming phase does nothing.
    public WorldCollisionStreamingStore? CollisionStreamingStore { get; init; }

    // Plays on streamed 4 m chunks of the test ground instead of the whole test World, so a far
    // place waits for its chunks; replaces CollisionStreamingStore. The test disposes it.
    public StreamedTestCollision? StreamedCollision { get; init; }

    // Replaces the default 30 failed runs in a row that stop the loop.
    public int? TickPhaseFailureLimit { get; init; }

    // The test expects a tick phase, loop step, player, or peer to fail. Without it the harness
    // fails the test at dispose when the loop guard counted any failure, since the loop only
    // logs them and goes on.
    public bool ExpectLoopFailures { get; init; }

    // The clock of GameService's availability, whose available time the retry horizon counts;
    // without it the system clock.
    public TimeProvider? AvailabilityTimeProvider { get; init; }

    // Replaces the default retry horizon of 600 seconds.
    public TimeSpan? UncertainOperationRetryHorizon { get; init; }

    // Replaces the default two seconds that a disconnect waits for its acknowledged reason.
    public TimeSpan? GracefulDisconnectMaximum { get; init; }

    // The places of the World and the transitions between them; without it every position is in a
    // place and there is no transition.
    public WorldPlaceLayout? Places { get; init; }
}

// A character with the label of its join ticket, from which RealtimeTestTickets derives the
// ticket's id and keys.
internal sealed record RealtimeTestCharacter(string Ticket, string Name)
{
    public Guid AccountId { get; init; } = Guid.NewGuid();

    public Guid CharacterId { get; init; } = Guid.NewGuid();

    public Guid SimulationSessionId { get; init; } = Guid.NewGuid();

    public string SimulationSessionToken { get; init; } = Guid.NewGuid().ToString("N");

    public bool IsSyntheticBot { get; init; }

    public long ItemStateRevision { get; init; }

    public long CarriedWeight { get; init; }

    public long CarryCapacity { get; init; } = 200;

    public long SessionLeaseDurationMilliseconds { get; init; } = 150_000;

    public IReadOnlyList<SimulationEquippedItem> Equipment { get; init; } = [];

    // Ignored for a development bot, which the worker dresses itself.
    public SimulationAppearance Appearance { get; init; } = CharacterStateTestData.Appearance;

    // The place and vitals that GameService saved for the character, or none.
    public SimulationSavedCharacterState? SavedState { get; init; }

    // The ability bar that GameService stored for the character, or none, so the worker gives it
    // the default bar.
    public SimulationAbilityBar? AbilityBar { get; init; }

    // The action bar that GameService stored for the character, or none, so the worker gives it an
    // empty bar.
    public SimulationActionBar? ActionBar { get; init; }

    // The level and experience that the join ticket reads, or none, so a join sends no progression.
    public SimulationProgression? Progression { get; init; }
}

// Owns one realtime service with every collaborator exposed, a scripted GameService and
// recording UDP clients. Each wait polls the clients and fails after ten seconds.
internal sealed class RealtimeServerHarness : IAsyncDisposable
{
    public const string WorkerId = "local-simulation-worker-1";
    public const string ShardId = "local-shard-1";
    public const string WorldId = "development-world-1";
    public const string RuntimeId = "test-runtime";
    public static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient httpClient;
    private readonly List<RealtimeRecordingClient> clients = [];
    private readonly List<IDisposable> disposables = [];
    private bool started;
    private bool stopped;

    private RealtimeServerHarness(RealtimeServerHarnessOptions options)
    {
        Options = options;
        AbilityBars = new CharacterAbilityBarStore(options.Abilities);
        ActionBars = new CharacterActionBarStore(options.Abilities);
        Port = Track(new HarnessPort()).Port;
        Config = CreateConfig(Port, options);
        GameService = new ScriptedGameServiceHandler();
        httpClient = new HttpClient(GameService)
        {
            BaseAddress = new Uri("http://game-service.test")
        };
        Availability = new GameServiceAvailability(
            options.AvailabilityTimeProvider ?? TimeProvider.System,
            AvailabilityLogger);
        GameServiceClient = new GameServiceClient(httpClient, Availability);
        Identity = new SimulationWorkerIdentity(RuntimeId, DateTime.UtcNow.AddMinutes(-1));
        StaticCollisionWorld = options.StreamedCollision?.Store.CollisionWorld ?? CollisionTestWorldFactory.Create();
        CollisionWorld = new CompositeCollisionWorld(
            StaticCollisionWorld,
            new DynamicCollisionWorld(StaticCollisionWorld.ChunkSize));
        if (options.ProvideMetrics)
        {
            NetworkMetrics = Track(new RealtimeNetworkMetrics());
            PerformanceMetrics = Track(new RealtimePerformanceMetrics());
        }

        WorldActorDocument = options.WorldActorDocument ?? (options.EnableWorldActors ? WorldActorTestData.Compile() : null);
        var capabilityHandlers = options.CapabilityHandlers;
        if (options.EnableQuests)
        {
            QuestLogs = new CharacterQuestLogStore();
            QuestOperations = new QuestOperationExecutor(
                GameServiceClient,
                CharacterItemStateStore,
                SessionStore,
                QuestLogs,
                options.QuestCatalog ?? QuestCatalog);
            capabilityHandlers = [.. capabilityHandlers, new QuestsWorldActorCapabilityHandler(QuestOperations)];
        }

        if (options.EnableWorldActors)
        {
            WorldActors = new WorldActorStore(WorldActorDocument!, EntityRegistry);
            WorldActorScheduler = new WorldActorActivityScheduler(WorldActors);
            WorldInteractionLeases = new WorldInteractionLeaseRegistry();
            WorldActorMetrics = Track(new WorldActorMetrics());
            WorldInteractionAuthority = new WorldInteractionAuthorityService(
                Config,
                SessionStore,
                WorldActors,
                WorldInteractionLeases,
                new WorldActorCapabilityRegistry(
                    new DefaultWorldActorCapabilityAvailabilityPolicy(),
                    capabilityHandlers),
                new WorldActorLineOfSightService(CollisionWorld),
                WorldActorMetrics);
        }

        if (options.EnableLiveMobCorpses || options.EnableMobCorpses)
        {
            LiveMobCorpseStore = new LiveMobCorpseStore(TimeProvider.System);
            LiveMobCorpseInteraction = new LiveMobCorpseInteractionService(
                LiveMobCorpseStore,
                GameServiceClient,
                CharacterItemStateStore);
            CorpseRuntimeMetrics = Track(new CorpseRuntimeMetrics());
        }

        ShardRules.Set(new ShardRuleSet("test", options.PlayerVersusPlayer));
        CombatMetrics = Track(new CombatMetrics());
        var mobCorpses = options.EnableMobCorpses && WorldActors is not null
            ? new MobCorpseLifecycleService(
                WorldActors,
                LiveMobCorpseStore!,
                CorpseStore,
                GameServiceClient,
                SessionStore,
                Config,
                Identity,
                TimeProvider.System,
                options.QuestCatalog ?? QuestCatalog)
            : null;

        // Without quests the worker still keeps an empty quest log store, as in production.
        var questLogStore = QuestLogs ?? new CharacterQuestLogStore();
        ReleaseService = new SimulationSessionReleaseService(
            GameServiceClient,
            SessionStore,
            CharacterSessionStores.Create(CharacterItemStateStore, Looks, AbilityBars, ActionBars, questLogStore),
            options.DetachedReleaseRetryDelays,
            Availability);
        Service = new RealtimeSimulationService(
            new RealtimeHostDependencies(
                Config,
                new SimulationJoinService(
                    GameServiceClient,
                    SessionStore,
                    CharacterItemStateStore,
                    Config,
                    Identity,
                    Looks,
                    new DevelopmentBotLooks(AppearanceCatalog, options.ItemCatalog ?? ItemCatalogTestData.CompileFixture()),
                    QuestLogs,
                    options.EnableQuests ? options.QuestCatalog ?? QuestCatalog : null,
                    JoinLogger,
                    ReleaseService,
                    abilityBars: AbilityBars,
                    actionBars: ActionBars),
                ReleaseService,
                SessionStore,
                CharacterItemStateStore,
                EntityRegistry,
                Bindings,
                Readiness,
                CorpseStore,
                CorpseViewers,
                StaticCollisionWorld,
                CollisionWorld,
                CollisionStreamingStore: options.StreamedCollision?.Store ?? options.CollisionStreamingStore,
                NetworkMetrics: NetworkMetrics,
                PerformanceMetrics: PerformanceMetrics,
                RegistrationLease: options.RegistrationLease,
                WorkerIdentity: options.EnableWorldActors ? Identity : null,
                WorldActorStore: WorldActors,
                WorldInteractionLeases: WorldInteractionLeases,
                ShardRules: ShardRules,
                DevelopmentAdmin: options.EnableAdminTools ? new DevelopmentAdminOptions(true) : null,
                GameServiceAvailability: Availability,
                StopReason: StopReason),
            new ItemDependencies(new SimulationItemInteractionService(GameServiceClient)),
            new CorpseDependencies(
                new SimulationCorpseInteractionService(GameServiceClient),
                LiveMobCorpseStore,
                LiveMobCorpseInteraction,
                CorpseRuntimeMetrics),
            new WorldActorDependencies(
                WorldActorScheduler,
                WorldInteractionAuthority,
                WorldActorMetrics),
            new CombatDependencies(
                options.CombatRules ?? CombatRules.Default,
                options.ItemCatalog ?? GearStatTestData.EmptyCatalog(),
                WorldActorDocument,
                GameServiceClient,
                mobCorpses,
                CombatMetrics,
                options.CombatRandom,
                options.Abilities,
                AbilityBars,
                ActionBars),
            new AppearanceDependencies(
                Looks,
                AppearanceDependencies.SettingsFrom(AppearanceCatalog),
                GameServiceClient),
            new QuestDependencies(
                questLogStore,
                QuestOperations,
                options.EnableQuests ? options.QuestCatalog ?? QuestCatalog : null),
            new PersistenceDependencies(GameServiceClient),
            Logger);
    }

    // The fixture quest catalog that the quest tests run.
    public static QuestCatalogRuntimeDocument QuestCatalog => CompiledQuestCatalog.Value;

    private static readonly Lazy<QuestCatalogRuntimeDocument> CompiledQuestCatalog = new(
        QuestCatalogTestData.CompileFixture);

    public CharacterQuestLogStore? QuestLogs { get; }

    public QuestOperationExecutor? QuestOperations { get; }

    // The checked-in appearance content, as the worker loads it.
    public static CharacterAppearanceCatalog AppearanceCatalog => LoadedAppearanceCatalog.Value;

    private static readonly Lazy<CharacterAppearanceCatalog> LoadedAppearanceCatalog = new(
        () => CharacterAppearanceFileLoader.Load(RepositoryPaths.CharacterAppearancePath));

    public CharacterLookStore Looks { get; } = new();

    // The ability bars that the joins fill, of the options' ability catalog.
    public CharacterAbilityBarStore AbilityBars { get; }

    // The action bars that the joins fill, of the options' ability catalog.
    public CharacterActionBarStore ActionBars { get; }

    public WorldActorRuntime? WorldActorDocument { get; }

    public SimulationShardRules ShardRules { get; } = new();

    public CombatMetrics CombatMetrics { get; }

    public RealtimeServerHarnessOptions Options { get; }

    public int Port { get; }

    public SimulationWorkerConfig Config { get; }

    public ScriptedGameServiceHandler GameService { get; }

    public GameServiceClient GameServiceClient { get; }

    // Whether the worker counts GameService as answering; a test turns it, as the registry
    // heartbeat would, with HeartbeatFailed and HeartbeatSucceeded.
    public GameServiceAvailability Availability { get; }

    public CapturingLogger<GameServiceAvailability> AvailabilityLogger { get; } = new();

    public CapturingLogger<SimulationJoinService> JoinLogger { get; } = new();

    // Why the worker stops, which the peers are told.
    public SimulationWorkerStopReason StopReason { get; } = new();

    public SimulationWorkerIdentity Identity { get; }

    public ChunkedStaticCollisionWorld StaticCollisionWorld { get; }

    public ICollisionWorld CollisionWorld { get; }

    public ActiveSimulationSessionStore SessionStore { get; } = new();

    public CharacterItemStateStore CharacterItemStateStore { get; } = new();

    public DurableCorpseStore CorpseStore { get; } = new(TimeProvider.System);

    public CorpseViewerRegistry CorpseViewers { get; } = new();

    public SimulationEntityRegistry EntityRegistry { get; } = new();

    public ConnectionEntityBindingRegistry Bindings { get; } = new();

    public RealtimeTransportReadiness Readiness { get; } = new();

    public RealtimeNetworkMetrics? NetworkMetrics { get; }

    public RealtimePerformanceMetrics? PerformanceMetrics { get; }

    public WorldActorStore? WorldActors { get; }

    public WorldActorActivityScheduler? WorldActorScheduler { get; }

    public WorldInteractionLeaseRegistry? WorldInteractionLeases { get; }

    public WorldInteractionAuthorityService? WorldInteractionAuthority { get; }

    public WorldActorMetrics? WorldActorMetrics { get; }

    public LiveMobCorpseStore? LiveMobCorpseStore { get; }

    public LiveMobCorpseInteractionService? LiveMobCorpseInteraction { get; }

    public CorpseRuntimeMetrics? CorpseRuntimeMetrics { get; }

    public CapturingLogger<RealtimeSimulationService> Logger { get; } = new();

    public SimulationSessionReleaseService ReleaseService { get; }

    public RealtimeSimulationService Service { get; }

    // Every tick phase, loop step, player, and peer failure that the loop guard counted.
    public long LoopFailures => Service.Server.LoopGuard.TotalFailures;

    public static RealtimeServerHarness Create(RealtimeServerHarnessOptions? options = null)
    {
        return new RealtimeServerHarness(options ?? new RealtimeServerHarnessOptions());
    }

    public static CancellationTokenSource CreateTimeout()
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        timeout.CancelAfter(PollTimeout);
        return timeout;
    }

    public RealtimeTestCharacter AddCharacter(string name, bool isSyntheticBot = false)
    {
        var character = new RealtimeTestCharacter($"ticket-{name}", name)
        {
            IsSyntheticBot = isSyntheticBot
        };
        GameService.AddCharacter(character);
        return character;
    }

    public async Task StartAsync()
    {
        using var timeout = CreateTimeout();
        await Service.StartAsync(timeout.Token);
        started = true;
        await Readiness.WaitUntilListeningAsync(timeout.Token);
    }

    public async Task StopAsync()
    {
        if (!started || stopped)
        {
            return;
        }

        stopped = true;
        foreach (var client in clients)
        {
            client.Stop();
        }

        await Service.StopAsync(CancellationToken.None);
    }

    // Stops the realtime service while the clients keep polling, so they receive what the worker
    // tells them before its transport stops.
    public async Task StopWhilePollingAsync()
    {
        if (!started || stopped)
        {
            return;
        }

        stopped = true;
        var stopping = Service.StopAsync(CancellationToken.None);
        using var timeout = CreateTimeout();
        while (!stopping.IsCompleted)
        {
            PollClients();
            await Task.Delay(5, timeout.Token);
        }

        await stopping;
        await PollForAsync(TimeSpan.FromMilliseconds(100));
    }

    // Connects to the worker, or through a relay on viaPort.
    public RealtimeRecordingClient Connect(string name, string? joinTicket = null, int? viaPort = null)
    {
        var client = new RealtimeRecordingClient(name, joinTicket);
        clients.Add(client);
        client.Connect(viaPort ?? Port);
        return client;
    }

    public async Task<RealtimeRecordingClient> JoinAsync(
        RealtimeTestCharacter character,
        string? clientName = null,
        int? viaPort = null)
    {
        var client = Connect(clientName ?? character.Name, character.Ticket, viaPort);
        await PollUntilAsync(
            () => client.JoinAccepted is not null,
            $"{client.Name} to join");
        return client;
    }

    public async Task PollUntilAsync(Func<bool> condition, string description)
    {
        using var timeout = CreateTimeout();
        while (true)
        {
            PollClients();
            if (condition())
            {
                return;
            }

            try
            {
                await Task.Delay(10, timeout.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"Timed out waiting for {description}. {Describe()}");
            }
        }
    }

    // Keeps the clients polling for a fixed time, for assertions that nothing else arrives.
    public async Task PollForAsync(TimeSpan duration)
    {
        using var timeout = CreateTimeout();
        var until = DateTime.UtcNow + duration;
        while (DateTime.UtcNow < until)
        {
            PollClients();
            await Task.Delay(10, timeout.Token);
        }

        PollClients();
    }

    public void PollClients()
    {
        foreach (var client in clients)
        {
            client.PollEvents();
        }
    }

    public string Describe()
    {
        return string.Join(" | ", clients.Select(client => client.Describe()));
    }

    public void SeedDurableCorpse(
        Guid corpseId,
        double positionX,
        double positionY,
        double positionZ,
        long revision = 1)
    {
        var now = DateTime.UtcNow;
        CorpseStore.Apply(new DurableCorpseResponse(
            corpseId,
            null,
            "Fallen Hero",
            ShardId,
            positionX,
            positionY,
            positionZ,
            0d,
            0d,
            0d,
            1d,
            "player_corpse",
            revision,
            now.AddSeconds(-1),
            now.AddMinutes(5),
            false,
            [
                new CorpseSectionResponse("general_inventory", Guid.NewGuid(), 0, 1),
                new CorpseSectionResponse("equipment", Guid.NewGuid(), 0, 0),
                new CorpseSectionResponse("bag", Guid.NewGuid(), 0, 0)
            ]));
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        foreach (var client in clients)
        {
            client.Dispose();
        }

        Service.Dispose();
        foreach (var disposable in disposables)
        {
            disposable.Dispose();
        }

        httpClient.Dispose();

        // The loop logs a failure and goes on, so a failure the test did not expect would pass
        // unnoticed; it fails the test here instead.
        if (LoopFailures > 0 && !Options.ExpectLoopFailures)
        {
            Assert.Fail(
                $"The realtime loop counted {LoopFailures} unexpected failures: "
                + string.Join(
                    " | ",
                    Logger.Entries
                        .Where(entry => entry.Level >= LogLevel.Error)
                        .Select(entry => $"{entry.Message} {entry.Exception?.GetType().Name}: {entry.Exception?.Message}")));
        }
    }

    public static SimulationWorkerConfig CreateConfig(
        int port,
        RealtimeServerHarnessOptions options)
    {
        return new SimulationWorkerConfig(
            WorkerId,
            "local-fleet",
            "local-node-1",
            ShardId,
            WorldId,
            "CollisionData",
            port,
            "127.0.0.1",
            port,
            16,
            options.JoinHandshakeTimeout,
            TimeSpan.FromMilliseconds(5),
            15,
            new MovementSimulationSettings(
                30,
                5f,
                720f,
                -24f,
                -2f,
                0f,
                -14f,
                14f,
                -14f,
                14f),
            new MovementSpawnConfig(0f, 0f, -1f, 0f),
            new Uri("http://game-service.test"),
            TimeSpan.FromSeconds(2),
            "test-simulation-worker-secret-at-least-32-characters",
            TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(10))
        {
            UdpQuotas = options.UdpQuotas ?? UdpQuotaConfig.Default,
            InterestManagement = options.InterestManagement
                ?? InterestManagementConfig.Default,
            CharacterCheckpointInterval = options.CharacterCheckpointInterval ?? TimeSpan.FromSeconds(30),
            LingeringBodySeconds = options.LingeringBodySeconds ?? SimulationWorkerConfig.DefaultLingeringBodySeconds,
            TickPhaseFailureLimit = options.TickPhaseFailureLimit ?? SimulationWorkerConfig.DefaultTickPhaseFailureLimit,
            GracefulDisconnectMaximum = options.GracefulDisconnectMaximum
                ?? TimeSpan.FromMilliseconds(SimulationWorkerConfig.DefaultGracefulDisconnectMaximumMilliseconds),
            UncertainOperationRetryHorizon = options.UncertainOperationRetryHorizon
                ?? TimeSpan.FromSeconds(SimulationWorkerConfig.DefaultUncertainOperationRetryHorizonSeconds),
            Places = options.Places ?? WorldPlaceLayout.Unrestricted
        };
    }

    private T Track<T>(T disposable)
        where T : IDisposable
    {
        disposables.Add(disposable);
        return disposable;
    }

    // Keep an ephemeral port unique across harnesses between selection and binding.
    private sealed class HarnessPort : IDisposable
    {
        private static readonly HashSet<int> Reserved = [];

        public HarnessPort()
        {
            lock (Reserved)
            {
                do
                {
                    using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                    Port = ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
                }
                while (!Reserved.Add(Port));
            }
        }

        public int Port { get; }

        public void Dispose()
        {
            lock (Reserved)
            {
                Reserved.Remove(Port);
            }
        }
    }
}

// Answers the GameService routes the realtime service uses, and the worker registry routes of
// the other hosted services. Each realtime route can be replaced per test, and the default
// answers succeed for registered characters.
internal sealed class ScriptedGameServiceHandler : HttpMessageHandler
{
    private readonly object sync = new();
    private readonly List<string> calls = [];
    private readonly Dictionary<Guid, RealtimeTestCharacter> charactersByTicket = [];
    private readonly Dictionary<Guid, RealtimeTestCharacter> charactersBySession = [];
    private int consumeCount;
    private int releaseCount;
    private int itemOperationCount;
    private int corpseOpenCount;
    private int corpseMutationCount;

    public ScriptedGameServiceHandler()
    {
        OnConsume = (request, _) => Task.FromResult(DefaultConsume(request));
        OnRelease = (sessionId, _, _) => Task.FromResult(DefaultRelease(sessionId));
        OnItemOperation = (_, request, _) => Task.FromResult(
            CommittedItemOperation(request, 1, 0, 200));
        OnCorpseOpen = (_, _, _, _) => Task.FromResult(
            Problem(HttpStatusCode.NotFound, "corpse_not_found", "The corpse is not active."));
        OnCorpseMutation = (_, _, _, _) => Task.FromResult(
            Problem(HttpStatusCode.NotFound, "corpse_not_found", "The corpse is not active."));
        OnMobLootGrant = (_, request, _) => Task.FromResult(
            CommittedMobLootGrant(request, 1, 1, 200));
        OnAmmunitionConsumption = (_, request, _) => Task.FromResult(DefaultAmmunitionConsumption(request));
        OnPlayerDeath = (_, request, _) => Task.FromResult(DefaultPlayerDeath(request));
        OnAppearanceChange = (sessionId, request, _) => Task.FromResult(DefaultAppearanceChange(sessionId, request));
        OnAbilityBarChange = (_, request, _) => Task.FromResult(Json(new SimulationAbilityBar(request.Slots)));
        OnActionBarChange = (_, request, _) => Task.FromResult(Json(new SimulationActionBar(request.Slots)));
        OnQuestLog = (_, request, _) => Task.FromResult(QuestLog(request.CharacterId, 0));
        OnQuestOperation = (_, _, _) => Task.FromResult(
            Problem(HttpStatusCode.NotFound, "quest_not_found", "The quest catalog holds no such quest."));
        OnQuestDrops = (_, request, _) => Task.FromResult(Json(new SimulationQuestDropResponse(request.Drops)));
        OnCheckpoint = (request, _) => Task.FromResult(Json(new SimulationCharacterCheckpointResponse(request.States.Count, 0)));
        OnSessionHeartbeat = DefaultSessionHeartbeat;
    }

    // Answers a whole session heartbeat request before its sessions, such as with a failure;
    // null lets every session of the request answer through OnSessionHeartbeat.
    public Func<SimulationSessionHeartbeatRequest, CancellationToken, Task<HttpResponseMessage?>>?
        OnSessionHeartbeatRequest
    { get; set; }

    // Answers one session of a session heartbeat; by default GameService renews the lease of a
    // registered character with the carry state its ticket named.
    public Func<Guid, SimulationSessionHeartbeatResult> OnSessionHeartbeat { get; set; }

    // Every session heartbeat request in arrival order.
    public List<SimulationSessionHeartbeatRequest> SessionHeartbeats
    {
        get
        {
            lock (sync)
            {
                return [.. sessionHeartbeats];
            }
        }
    }

    private readonly List<SimulationSessionHeartbeatRequest> sessionHeartbeats = [];

    public SimulationSessionHeartbeatResult DefaultSessionHeartbeat(Guid simulationSessionId)
    {
        return DefaultSessionHeartbeat(simulationSessionId, null);
    }

    public SimulationSessionHeartbeatResult DefaultSessionHeartbeat(Guid simulationSessionId, string? accountSessionEnded)
    {
        RealtimeTestCharacter? character;
        lock (sync)
        {
            charactersBySession.TryGetValue(simulationSessionId, out character);
        }

        if (character is null)
        {
            return RefusedSessionHeartbeat(simulationSessionId);
        }

        return new SimulationSessionHeartbeatResult(
            simulationSessionId,
            new SimulationSessionLeaseResponse(
                simulationSessionId,
                character.CharacterId,
                RealtimeServerHarness.ShardId,
                RealtimeServerHarness.WorkerId,
                RealtimeServerHarness.RuntimeId,
                DateTime.UtcNow.AddMilliseconds(character.SessionLeaseDurationMilliseconds),
                character.ItemStateRevision,
                character.CarriedWeight,
                character.CarryCapacity,
                false)
            {
                LeaseDurationMilliseconds = character.SessionLeaseDurationMilliseconds,
                Equipment = character.Equipment,
                AccountSessionEnded = accountSessionEnded
            },
            null);
    }

    public static SimulationSessionHeartbeatResult RefusedSessionHeartbeat(Guid simulationSessionId)
    {
        return new SimulationSessionHeartbeatResult(
            simulationSessionId,
            null,
            new SimulationWorkerErrorResponse("invalid_simulation_session", "The session is not active."));
    }

    // Answers a checkpoint; by default GameService saves every state.
    public Func<SimulationCharacterCheckpointRequest, CancellationToken, Task<HttpResponseMessage>>
        OnCheckpoint
    { get; set; }

    // Every checkpoint request in arrival order.
    public List<SimulationCharacterCheckpointRequest> Checkpoints
    {
        get
        {
            lock (sync)
            {
                return [.. checkpoints];
            }
        }
    }

    private readonly List<SimulationCharacterCheckpointRequest> checkpoints = [];

    // Every release request in arrival order.
    public List<(Guid SimulationSessionId, SimulationSessionReleaseRequest Request)> Releases
    {
        get
        {
            lock (sync)
            {
                return [.. releases];
            }
        }
    }

    private readonly List<(Guid SimulationSessionId, SimulationSessionReleaseRequest Request)> releases = [];

    // Answers the quest drops of a live corpse; by default the owner still needs all of them.
    public Func<Guid, SimulationQuestDropRequest, CancellationToken, Task<HttpResponseMessage>>
        OnQuestDrops
    { get; set; }

    public List<(Guid SimulationSessionId, SimulationQuestDropRequest Request)> QuestDropReads { get; } = [];

    public Func<Guid, SimulationQuestLogRequest, CancellationToken, Task<HttpResponseMessage>>
        OnQuestLog
    { get; set; }

    public Func<Guid, SimulationQuestOperationRequest, CancellationToken, Task<HttpResponseMessage>>
        OnQuestOperation
    { get; set; }

    public List<SimulationQuestLogRequest> QuestLogReads { get; } = [];

    public List<SimulationQuestOperationRequest> QuestOperations { get; } = [];

    // A quest log of the fixture quest catalog with the given active quests.
    public static HttpResponseMessage QuestLog(
        Guid characterId,
        long revision,
        params SimulationActiveQuest[] activeQuests)
    {
        return Json(new SimulationQuestLogResponse(
            characterId,
            RealtimeServerHarness.QuestCatalog.Revision,
            revision,
            activeQuests,
            []));
    }

    // A quest action that moved no item and changed the given quests.
    public static HttpResponseMessage CommittedQuestOperation(
        SimulationQuestOperationRequest request,
        long itemStateRevision,
        long questLogRevision,
        params SimulationQuestChange[] quests)
    {
        return Json(new SimulationItemTransactionResponse(
            request.OperationId,
            request.OperationKind,
            true,
            null,
            [],
            [],
            [],
            [],
            CharacterStateTestData.Create(request.CharacterId, itemStateRevision),
            null,
            new SimulationQuestLogChange(request.CharacterId, questLogRevision, quests)));
    }

    // A quest action that moved no item, changed the given quests, and left the character's
    // progression as given; its character id is the request's.
    public static HttpResponseMessage CommittedProgression(
        SimulationQuestOperationRequest request,
        long questLogRevision,
        SimulationProgressionChange progression,
        params SimulationQuestChange[] quests)
    {
        return Json(new SimulationItemTransactionResponse(
            request.OperationId,
            request.OperationKind,
            true,
            null,
            [],
            [],
            [],
            [],
            CharacterStateTestData.Create(request.CharacterId, 0),
            null,
            new SimulationQuestLogChange(request.CharacterId, questLogRevision, quests),
            progression with { CharacterId = request.CharacterId }));
    }

    public Func<Guid, SimulationAppearanceChangeRequest, CancellationToken, Task<HttpResponseMessage>>
        OnAppearanceChange
    { get; set; }

    public List<SimulationAppearanceChangeRequest> AppearanceChanges { get; } = [];

    private readonly Dictionary<Guid, SimulationAppearance> appearanceBySession = [];

    // Stores the change on the session's look as GameService would.
    public HttpResponseMessage DefaultAppearanceChange(Guid simulationSessionId, SimulationAppearanceChangeRequest request)
    {
        SimulationAppearance changed;
        lock (sync)
        {
            if (!charactersBySession.TryGetValue(simulationSessionId, out var character))
            {
                return Problem(HttpStatusCode.Unauthorized, "invalid_simulation_session", "The session is not active.");
            }

            var current = appearanceBySession.GetValueOrDefault(simulationSessionId, character.Appearance);
            changed = request.Change == "headwear"
                ? current with { HeadwearLowered = request.HeadwearLowered!.Value }
                : current with { BodyModel = request.BodyModel!, Choices = request.Choices!.ToArray() };
            appearanceBySession[simulationSessionId] = changed;
        }

        return Json(changed);
    }

    // Stores the bar as GameService would, unless a test answers otherwise.
    public Func<Guid, SimulationAbilityBarChangeRequest, CancellationToken, Task<HttpResponseMessage>>
        OnAbilityBarChange
    { get; set; }

    public List<SimulationAbilityBarChangeRequest> AbilityBarChanges { get; } = [];

    // Stores the bar as GameService would, unless a test answers otherwise.
    public Func<Guid, SimulationActionBarChangeRequest, CancellationToken, Task<HttpResponseMessage>>
        OnActionBarChange
    { get; set; }

    public List<SimulationActionBarChangeRequest> ActionBarChanges { get; } = [];

    public Func<Guid, SimulationAmmunitionConsumptionRequest, CancellationToken, Task<HttpResponseMessage>>
        OnAmmunitionConsumption
    { get; set; }

    public Func<Guid, SimulationPlayerDeathRequest, CancellationToken, Task<HttpResponseMessage>>
        OnPlayerDeath
    { get; set; }

    private readonly Dictionary<Guid, SimulationEquippedItem[]> equipmentByCharacter = [];

    public List<SimulationAmmunitionConsumptionRequest> AmmunitionConsumptions { get; } = [];

    public List<SimulationPlayerDeathRequest> PlayerDeaths { get; } = [];

    // Commits a batch against the character's equipment as the join ticket named it.
    public HttpResponseMessage DefaultAmmunitionConsumption(SimulationAmmunitionConsumptionRequest request)
    {
        SimulationEquippedItem[] equipment;
        lock (sync)
        {
            if (!equipmentByCharacter.TryGetValue(request.CharacterId, out var current))
            {
                current = charactersBySession.Values
                    .FirstOrDefault(value => value.CharacterId == request.CharacterId)?.Equipment.ToArray() ?? [];
            }

            equipment = current
                .Select(item => item.ItemInstanceId == request.ItemInstanceId
                    ? item with { Quantity = item.Quantity - request.Quantity, Revision = request.ExpectedItemRevision + 1 }
                    : item)
                .Where(item => item.Quantity > 0)
                .ToArray();
            equipmentByCharacter[request.CharacterId] = equipment;
        }

        var revision = request.ExpectedCharacterRevision + 1;
        var remaining = equipment.FirstOrDefault(item => item.ItemInstanceId == request.ItemInstanceId);
        return Json(new SimulationItemTransactionResponse(
            request.OperationId,
            "consume_equipped_ammunition",
            true,
            null,
            [new SimulationItemCharacterRevision(request.CharacterId, revision, 0, 200)],
            [],
            remaining is null ? [] : [new SimulationItemInstanceRevision(remaining.ItemInstanceId, remaining.Revision)],
            [],
            CharacterStateTestData.Create(request.CharacterId, revision, equipment: equipment)));
    }

    // Partitions every item to a corpse at the place of death.
    public static HttpResponseMessage DefaultPlayerDeath(SimulationPlayerDeathRequest request)
    {
        var now = DateTime.UtcNow;
        var revision = request.ExpectedCharacterRevision + 1;
        return Json(new PlayerDeathPartitionResponse(
            request.OperationId,
            request.DeathEventId,
            new DurableCorpseResponse(
                Guid.NewGuid(),
                request.CharacterId,
                "Fallen Hero",
                request.ShardId,
                request.PositionX,
                request.PositionY,
                request.PositionZ,
                request.RotationX,
                request.RotationY,
                request.RotationZ,
                request.RotationW,
                request.PresentationKey,
                1,
                now,
                now.AddMinutes(5),
                true,
                [
                    new CorpseSectionResponse("general_inventory", Guid.NewGuid(), 0, 0),
                    new CorpseSectionResponse("equipment", Guid.NewGuid(), 0, 0),
                    new CorpseSectionResponse("bag", Guid.NewGuid(), 0, 0)
                ]),
            new SimulationItemCharacterRevision(request.CharacterId, revision, 0, 200),
            [],
            CharacterStateTestData.Create(request.CharacterId, revision)));
    }

    public Func<ConsumeSimulationJoinTicketRequest, CancellationToken, Task<HttpResponseMessage>>
        OnConsume
    { get; set; }

    public Func<Guid, SimulationSessionReleaseRequest, CancellationToken, Task<HttpResponseMessage>>
        OnRelease
    { get; set; }

    public Func<Guid, SimulationItemOperationRequest, CancellationToken, Task<HttpResponseMessage>>
        OnItemOperation
    { get; set; }

    public Func<Guid, Guid, SimulationCorpseOpenRequest, CancellationToken, Task<HttpResponseMessage>>
        OnCorpseOpen
    { get; set; }

    public Func<Guid, Guid, SimulationCorpseMutationRequest, CancellationToken, Task<HttpResponseMessage>>
        OnCorpseMutation
    { get; set; }

    public Func<Guid, SimulationMobLootGrantRequest, CancellationToken, Task<HttpResponseMessage>>
        OnMobLootGrant
    { get; set; }

    // The path of every request in arrival order.
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (sync)
            {
                return calls.ToArray();
            }
        }
    }

    // The rule set that a worker heartbeat assigns to the Shard.
    public string WorkerRuleSet { get; set; } = "test";

    // The session lease that every registry heartbeat answer reports: two hours, which outlasts the
    // longest session heartbeat interval that a harness host configures, so the worker's check of
    // the lease against its own timing never ends a test.
    public const int SessionLeaseSeconds = 7_200;

    public int ConsumeCount => Volatile.Read(ref consumeCount);

    public int ReleaseCount => Volatile.Read(ref releaseCount);

    public int ItemOperationCount => Volatile.Read(ref itemOperationCount);

    public int CorpseOpenCount => Volatile.Read(ref corpseOpenCount);

    public int CorpseMutationCount => Volatile.Read(ref corpseMutationCount);

    public void AddCharacter(RealtimeTestCharacter character)
    {
        lock (sync)
        {
            charactersByTicket[RealtimeTestTickets.IdOf(character.Ticket)] = character;
            charactersBySession[character.SimulationSessionId] = character;
        }
    }

    // Consumes the ticket that the request names and proves, as GameService does, and hands the
    // worker its transport key.
    public HttpResponseMessage DefaultConsume(ConsumeSimulationJoinTicketRequest request)
    {
        RealtimeTestCharacter? character;
        lock (sync)
        {
            charactersByTicket.TryGetValue(request.TicketId, out character);
        }

        if (character is null)
        {
            return Problem(
                HttpStatusCode.NotFound,
                "join_ticket_not_found",
                "The join ticket is not active.");
        }

        if (!RealtimeTestTickets.Proves(request, character.Ticket))
        {
            return Problem(
                HttpStatusCode.Unauthorized,
                "invalid_ticket",
                "Join ticket is invalid or expired.");
        }

        return Json(new ConsumedSimulationJoinTicketResponse(
            character.AccountId,
            character.CharacterId,
            character.Name,
            RealtimeServerHarness.ShardId,
            RealtimeServerHarness.WorldId,
            RealtimeServerHarness.WorkerId,
            RealtimeServerHarness.RuntimeId,
            character.SimulationSessionId,
            character.SimulationSessionToken,
            DateTime.UtcNow.AddMilliseconds(character.SessionLeaseDurationMilliseconds),
            character.ItemStateRevision,
            character.CarriedWeight,
            character.CarryCapacity,
            false)
        {
            SessionLeaseDurationMilliseconds = character.SessionLeaseDurationMilliseconds,
            IsSyntheticBot = character.IsSyntheticBot,
            Equipment = character.Equipment,
            Appearance = character.IsSyntheticBot ? null : character.Appearance,
            AbilityBar = character.IsSyntheticBot ? null : character.AbilityBar,
            ActionBar = character.IsSyntheticBot ? null : character.ActionBar,
            SavedState = character.SavedState,
            Progression = character.Progression,
            TransportKey = RealtimeTestTickets.TransportKeyOf(character.Ticket)
        });
    }

    public HttpResponseMessage DefaultRelease(Guid simulationSessionId)
    {
        RealtimeTestCharacter? character;
        lock (sync)
        {
            charactersBySession.TryGetValue(simulationSessionId, out character);
        }

        return Json(new SimulationSessionLeaseResponse(
            simulationSessionId,
            character?.CharacterId ?? Guid.NewGuid(),
            RealtimeServerHarness.ShardId,
            RealtimeServerHarness.WorkerId,
            RealtimeServerHarness.RuntimeId,
            DateTime.UtcNow,
            character?.ItemStateRevision ?? 0,
            character?.CarriedWeight ?? 0,
            character?.CarryCapacity ?? 200,
            true)
        {
            LeaseDurationMilliseconds = 30_000
        });
    }

    public static HttpResponseMessage CommittedItemOperation(
        SimulationItemOperationRequest request,
        long revision,
        long carriedWeight,
        long carryCapacity)
    {
        return Json(new SimulationItemTransactionResponse(
            request.OperationId,
            request.OperationKind,
            true,
            null,
            [new SimulationItemCharacterRevision(
                request.CharacterId,
                revision,
                carriedWeight,
                carryCapacity)],
            [],
            [],
            [],
            CharacterStateTestData.Create(
                request.CharacterId,
                revision,
                carriedWeight,
                carryCapacity)));
    }

    // Grants the whole loot entry into the requested empty destination slot.
    public static HttpResponseMessage CommittedMobLootGrant(
        SimulationMobLootGrantRequest request,
        long revision,
        long carriedWeight,
        long carryCapacity)
    {
        return Json(new SimulationItemTransactionResponse(
            request.GrantId,
            "grant_mob_loot",
            true,
            null,
            [new SimulationItemCharacterRevision(
                request.CharacterId,
                revision,
                carriedWeight,
                carryCapacity)],
            [new SimulationItemContainerRevision(
                request.DestinationContainerId,
                request.ExpectedDestinationContainerRevision + 1)],
            [new SimulationItemInstanceRevision(Guid.NewGuid(), 0)],
            [],
            CharacterStateTestData.Create(
                request.CharacterId,
                revision,
                carriedWeight,
                carryCapacity)));
    }

    public static HttpResponseMessage Json<T>(T value)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(value)
        };
    }

    public static HttpResponseMessage Problem(
        HttpStatusCode statusCode,
        string code,
        string detail)
    {
        return new HttpResponseMessage(statusCode)
        {
            Content = JsonContent.Create(new { code, detail })
        };
    }

    // While set, every call fails as a GameService that cannot be reached does, and is recorded.
    public bool Unreachable { get; set; }

    // Answers the creation of a durable Mob corpse; by default GameService creates it.
    public Func<CreatePersistentMobCorpseRequest, CancellationToken, Task<HttpResponseMessage>> OnDurableMobCorpse
    { get; set; } = (request, _) => Task.FromResult(Json(DurableMobCorpse(request)));

    // Every durable Mob corpse creation in arrival order.
    public List<CreatePersistentMobCorpseRequest> DurableMobCorpses
    {
        get
        {
            lock (sync)
            {
                return [.. durableMobCorpses];
            }
        }
    }

    private readonly List<CreatePersistentMobCorpseRequest> durableMobCorpses = [];

    public static PersistentMobCorpseResponse DurableMobCorpse(CreatePersistentMobCorpseRequest request)
    {
        var createdAt = DateTime.UtcNow;
        return new PersistentMobCorpseResponse(
            request.OperationId,
            new DurableCorpseResponse(
                request.CorpseId,
                null,
                null,
                request.ShardId,
                request.PositionX,
                request.PositionY,
                request.PositionZ,
                request.RotationX,
                request.RotationY,
                request.RotationZ,
                request.RotationW,
                request.PresentationKey,
                1,
                createdAt,
                createdAt.AddSeconds(request.LifetimeSeconds),
                false,
                [
                    new CorpseSectionResponse("general_inventory", Guid.NewGuid(), 1, request.Loot.Count),
                    new CorpseSectionResponse("equipment", Guid.NewGuid(), 1, 0),
                    new CorpseSectionResponse("bag", Guid.NewGuid(), 1, 0)
                ])
            {
                SourceActorDefinitionId = request.SourceActorDefinitionId,
                OwnerCharacterId = request.OwnerCharacterId,
                LootGroupId = request.LootGroupId
            });
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        lock (sync)
        {
            calls.Add(request.RequestUri!.AbsolutePath);
        }

        if (Unreachable)
        {
            throw new HttpRequestException("GameService cannot be reached.");
        }

        var segments = request.RequestUri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 5
            && segments[1] == "simulation-workers"
            && segments[3] == "mob-corpses"
            && segments[4] == "durable")
        {
            var creation = await request.Content!
                .ReadFromJsonAsync<CreatePersistentMobCorpseRequest>(cancellationToken);
            lock (sync)
            {
                durableMobCorpses.Add(creation!);
            }

            return await OnDurableMobCorpse(creation!, cancellationToken);
        }

        if (segments.Length == 4
            && segments[0] == "api"
            && segments[1] == "simulation-workers")
        {
            return await AnswerWorkerAsync(request, segments[2], segments[3], cancellationToken);
        }

        if (request.RequestUri.AbsolutePath == "/api/simulation-join-tickets/consume")
        {
            Interlocked.Increment(ref consumeCount);
            var consume = await request.Content!
                .ReadFromJsonAsync<ConsumeSimulationJoinTicketRequest>(cancellationToken);
            return await OnConsume(consume!, cancellationToken);
        }

        if (segments.Length >= 4
            && segments[0] == "api"
            && segments[1] == "simulation-sessions"
            && Guid.TryParse(segments[2], out var simulationSessionId))
        {
            if (segments.Length == 4 && segments[3] == "release")
            {
                Interlocked.Increment(ref releaseCount);
                var release = await request.Content!
                    .ReadFromJsonAsync<SimulationSessionReleaseRequest>(cancellationToken);
                lock (sync)
                {
                    releases.Add((simulationSessionId, release!));
                }

                return await OnRelease(simulationSessionId, release!, cancellationToken);
            }

            if (segments.Length == 4 && segments[3] == "ammunition-consumptions")
            {
                var consumption = await request.Content!
                    .ReadFromJsonAsync<SimulationAmmunitionConsumptionRequest>(cancellationToken);
                lock (sync)
                {
                    AmmunitionConsumptions.Add(consumption!);
                }

                return await OnAmmunitionConsumption(simulationSessionId, consumption!, cancellationToken);
            }

            if (segments.Length == 4 && segments[3] == "player-deaths")
            {
                var death = await request.Content!
                    .ReadFromJsonAsync<SimulationPlayerDeathRequest>(cancellationToken);
                lock (sync)
                {
                    PlayerDeaths.Add(death!);
                }

                return await OnPlayerDeath(simulationSessionId, death!, cancellationToken);
            }

            if (segments.Length == 4 && segments[3] == "mob-loot-grants")
            {
                var grant = await request.Content!
                    .ReadFromJsonAsync<SimulationMobLootGrantRequest>(cancellationToken);
                return await OnMobLootGrant(simulationSessionId, grant!, cancellationToken);
            }

            if (segments.Length == 4 && segments[3] == "appearance")
            {
                var change = await request.Content!
                    .ReadFromJsonAsync<SimulationAppearanceChangeRequest>(cancellationToken);
                lock (sync)
                {
                    AppearanceChanges.Add(change!);
                }

                return await OnAppearanceChange(simulationSessionId, change!, cancellationToken);
            }

            if (segments.Length == 4 && segments[3] == "ability-bar")
            {
                var change = await request.Content!
                    .ReadFromJsonAsync<SimulationAbilityBarChangeRequest>(cancellationToken);
                lock (sync)
                {
                    AbilityBarChanges.Add(change!);
                }

                return await OnAbilityBarChange(simulationSessionId, change!, cancellationToken);
            }

            if (segments.Length == 4 && segments[3] == "action-bar")
            {
                var change = await request.Content!
                    .ReadFromJsonAsync<SimulationActionBarChangeRequest>(cancellationToken);
                lock (sync)
                {
                    ActionBarChanges.Add(change!);
                }

                return await OnActionBarChange(simulationSessionId, change!, cancellationToken);
            }

            if (segments.Length == 4 && segments[3] == "quest-log")
            {
                var read = await request.Content!
                    .ReadFromJsonAsync<SimulationQuestLogRequest>(cancellationToken);
                lock (sync)
                {
                    QuestLogReads.Add(read!);
                }

                return await OnQuestLog(simulationSessionId, read!, cancellationToken);
            }

            if (segments.Length == 4 && segments[3] == "quest-drops")
            {
                var read = await request.Content!
                    .ReadFromJsonAsync<SimulationQuestDropRequest>(cancellationToken);
                lock (sync)
                {
                    QuestDropReads.Add((simulationSessionId, read!));
                }

                return await OnQuestDrops(simulationSessionId, read!, cancellationToken);
            }

            if (segments.Length == 4 && segments[3] == "quest-operations")
            {
                var operation = await request.Content!
                    .ReadFromJsonAsync<SimulationQuestOperationRequest>(cancellationToken);
                lock (sync)
                {
                    QuestOperations.Add(operation!);
                }

                return await OnQuestOperation(simulationSessionId, operation!, cancellationToken);
            }

            if (segments.Length == 4 && segments[3] == "item-operations")
            {
                Interlocked.Increment(ref itemOperationCount);
                var operation = await request.Content!
                    .ReadFromJsonAsync<SimulationItemOperationRequest>(cancellationToken);
                return await OnItemOperation(simulationSessionId, operation!, cancellationToken);
            }

            if (segments.Length == 6
                && segments[3] == "corpses"
                && Guid.TryParse(segments[4], out var corpseId))
            {
                if (segments[5] == "open")
                {
                    Interlocked.Increment(ref corpseOpenCount);
                    var open = await request.Content!
                        .ReadFromJsonAsync<SimulationCorpseOpenRequest>(cancellationToken);
                    return await OnCorpseOpen(
                        simulationSessionId,
                        corpseId,
                        open!,
                        cancellationToken);
                }

                if (segments[5] == "item-operations")
                {
                    Interlocked.Increment(ref corpseMutationCount);
                    var mutation = await request.Content!
                        .ReadFromJsonAsync<SimulationCorpseMutationRequest>(cancellationToken);
                    return await OnCorpseMutation(
                        simulationSessionId,
                        corpseId,
                        mutation!,
                        cancellationToken);
                }
            }
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    // Registers the worker for 30 seconds, marks it offline, restores no durable corpse, and
    // answers checkpoints and session heartbeats.
    private async Task<HttpResponseMessage> AnswerWorkerAsync(
        HttpRequestMessage request,
        string workerId,
        string action,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        switch (action)
        {
            case "heartbeat":
                var heartbeat = await request.Content!
                    .ReadFromJsonAsync<SimulationWorkerHeartbeatRequest>(cancellationToken);
                return Json(new SimulationWorkerHeartbeatResponse(
                    workerId,
                    heartbeat!.RuntimeId,
                    heartbeat.FleetId,
                    heartbeat.NodeId,
                    heartbeat.ShardId,
                    heartbeat.WorldId,
                    WorkerRuleSet,
                    heartbeat.Host,
                    heartbeat.UdpPort,
                    heartbeat.MaxConnections,
                    heartbeat.ActiveConnections,
                    heartbeat.ProtocolVersion,
                    heartbeat.SimulationRevision,
                    heartbeat.CollisionRevision,
                    heartbeat.ItemCatalogRevision,
                    heartbeat.QuestCatalogRevision,
                    heartbeat.AbilityCatalogRevision,
                    now,
                    now.AddSeconds(30),
                    SessionLeaseSeconds));
            case "offline":
                var offline = await request.Content!
                    .ReadFromJsonAsync<SimulationWorkerOfflineRequest>(cancellationToken);
                return Json(new SimulationWorkerOfflineResponse(workerId, offline!.RuntimeId, now));
            case "corpses":
                return Json(new CorpseRestoreResponse(now, []));
            case "checkpoint":
                var checkpoint = await request.Content!
                    .ReadFromJsonAsync<SimulationCharacterCheckpointRequest>(cancellationToken);
                lock (sync)
                {
                    checkpoints.Add(checkpoint!);
                }

                return await OnCheckpoint(checkpoint!, cancellationToken);
            case "session-heartbeat":
                var sessionHeartbeat = await request.Content!
                    .ReadFromJsonAsync<SimulationSessionHeartbeatRequest>(cancellationToken);
                lock (sync)
                {
                    sessionHeartbeats.Add(sessionHeartbeat!);
                }

                if (OnSessionHeartbeatRequest is { } onRequest
                    && await onRequest(sessionHeartbeat!, cancellationToken) is { } answered)
                {
                    return answered;
                }

                return Json(new SimulationSessionHeartbeatResponse(sessionHeartbeat!.Sessions
                    .Select(session => OnSessionHeartbeat(session.SimulationSessionId))
                    .ToArray()));
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}

// Lets a test hold a GameService call open and observe that it started.
internal sealed class TestGate
{
    private readonly TaskCompletionSource entered = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource released = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private int entryCount;

    public bool HasEntered => entered.Task.IsCompleted;

    public int EntryCount => Volatile.Read(ref entryCount);

    public async Task WaitAsync()
    {
        Interlocked.Increment(ref entryCount);
        entered.TrySetResult();
        await released.Task;
    }

    public void Release()
    {
        released.TrySetResult();
    }
}

// LoggedAtUtc lets timing assertions anchor on when the server acted, which client-side
// polling delays cannot move.
internal sealed record CapturedLogEntry(
    LogLevel Level,
    string? Template,
    string Message,
    Exception? Exception,
    DateTime LoggedAtUtc);

internal sealed class CapturingLogger<T> : ILogger<T>
{
    private readonly object sync = new();
    private readonly List<CapturedLogEntry> entries = [];

    public IReadOnlyList<CapturedLogEntry> Entries
    {
        get
        {
            lock (sync)
            {
                return entries.ToArray();
            }
        }
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
    {
        return null;
    }

    public bool IsEnabled(LogLevel logLevel)
    {
        return true;
    }

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var template = state is IReadOnlyList<KeyValuePair<string, object?>> values
            ? values.FirstOrDefault(value => value.Key == "{OriginalFormat}").Value as string
            : null;
        lock (sync)
        {
            entries.Add(new CapturedLogEntry(
                logLevel,
                template,
                formatter(state, exception),
                exception,
                DateTime.UtcNow));
        }
    }
}

// A clock that moves only when a test advances it, on the wall clock and on the timestamps alike.
internal sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    private long utcNowTicks = utcNow.UtcTicks;
    private long elapsedTicks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public void Advance(TimeSpan duration)
    {
        Interlocked.Add(ref utcNowTicks, duration.Ticks);
        Interlocked.Add(ref elapsedTicks, duration.Ticks);
    }

    public override DateTimeOffset GetUtcNow()
    {
        return new DateTimeOffset(Interlocked.Read(ref utcNowTicks), TimeSpan.Zero);
    }

    public override long GetTimestamp()
    {
        // Above zero, so no code mistakes the start for an unset timestamp.
        return TimeSpan.TicksPerDay + Interlocked.Read(ref elapsedTicks);
    }
}

internal static class RealtimeCorpseTestData
{
    public static CorpseViewSnapshotResponse Snapshot(
        Guid corpseId,
        long revision,
        double positionX = 1d,
        double positionY = 0d,
        double positionZ = -1d,
        Guid? itemInstanceId = null)
    {
        var now = DateTime.UtcNow;
        return new CorpseViewSnapshotResponse(
            corpseId,
            null,
            "Fallen Hero",
            RealtimeServerHarness.ShardId,
            positionX,
            positionY,
            positionZ,
            "player_corpse",
            revision,
            now.AddSeconds(-1),
            now.AddMinutes(5),
            [
                new CorpseViewSectionResponse(
                    "general_inventory",
                    GeneralContainerId(corpseId),
                    "corpse_general_inventory",
                    revision,
                    1,
                    [
                        new CorpseViewSlotResponse(
                            0,
                            "general",
                            [],
                            itemInstanceId is null
                                ? null
                                : new CorpseViewItemResponse(
                                    itemInstanceId.Value,
                                    "fixture.ore",
                                    1,
                                    revision,
                                    null,
                                    null))
                    ]),
                new CorpseViewSectionResponse(
                    "equipment",
                    EquipmentContainerId(corpseId),
                    "corpse_equipment",
                    0,
                    1,
                    [new CorpseViewSlotResponse(0, "equipment", [], null, "chest")]),
                new CorpseViewSectionResponse(
                    "bag",
                    BagContainerId(corpseId),
                    "corpse_bag",
                    0,
                    1,
                    [new CorpseViewSlotResponse(0, "bag", [], null)])
            ],
            Array.Empty<CorpsePresentationSnapshotResponse>());
    }

    private static Guid GeneralContainerId(Guid corpseId) => Derive(corpseId, 1);

    private static Guid EquipmentContainerId(Guid corpseId) => Derive(corpseId, 2);

    private static Guid BagContainerId(Guid corpseId) => Derive(corpseId, 3);

    private static Guid Derive(Guid corpseId, byte marker)
    {
        var bytes = corpseId.ToByteArray();
        bytes[0] ^= marker;
        return new Guid(bytes);
    }
}
