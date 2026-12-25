using Microsoft.Extensions.DependencyInjection;
using Mmorpg.DirectoryService.Config;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.Testing;

namespace Mmorpg.Integration.Tests;

// DirectoryService and GameService as they run live: each as its Program.cs builds it, with its
// background services, a database of its own and real sockets between them. The players and the
// worker of the local Shard reach them over HTTP too.
internal sealed class TwoServices : IAsyncDisposable
{
    public const string ShardId = "local-shard-1";
    public const string RuntimeId = "integration-worker-runtime";

    private readonly HttpClient toGame;

    private TwoServices(PostgresIntegrationTestContext database, DirectoryTestService directory, GameTestService game)
    {
        Database = database;
        Directory = directory;
        Game = game;
        World = new ItemScenarioWorld(database);
        toGame = new HttpClient { BaseAddress = game.Address, Timeout = TimeSpan.FromSeconds(20) };
        toGame.DefaultRequestHeaders.Add(GameServiceAuthenticationHandler.SimulationWorkerIdHeader, GameTestService.WorkerId);
        toGame.DefaultRequestHeaders.Add(GameServiceAuthenticationHandler.SimulationWorkerSecretHeader, GameTestService.WorkerSecret);
        Worker = new GameServiceClient(toGame);
    }

    // The database of GameService, for what the test looks at and prepares in it.
    public PostgresIntegrationTestContext Database { get; }

    public DirectoryTestService Directory { get; }

    public GameTestService Game { get; }

    public ItemScenarioWorld World { get; }

    public GameServiceClient Worker { get; }

    // Both services on the database of a game, which the caller owns, and none of them started. The
    // directory's database is empty of players.
    public static async Task<TwoServices> CreateAsync(
        PostgresIntegrationTestContext database,
        PostgresTestTemplate? directoryTemplate = null)
    {
        var gameAddress = TestServiceProcess.FreeAddress();
        var directory = await DirectoryTestService.CreateAsync(
            new()
            {
                [$"ShardGroups:{ShardGroups.First}:ServiceAddresses"] = gameAddress.ToString(),
                [$"ShardGroups:{ShardGroups.First}:PublicAddress"] = gameAddress.ToString(),
                ["RateLimiting:Authentication:PermitLimit"] = "1000",
                [ImportSettings.GameDatabaseKey] = database.ConnectionString
            },
            directoryTemplate);
        return new TwoServices(
            database, directory, new GameTestService(database.ConnectionString, directory.Address, gameAddress));
    }

    // Starts both, and waits until players see the Shard of the worker. The settings that GameService
    // ships name other Shards than those of the kit, so its migrate comes first, as in every release.
    public async Task StartAsync()
    {
        var migrated = await Game.RunAsync("migrate");
        Assert.True(migrated.ExitCode == 0, migrated.Error);
        await Directory.StartAsync();
        await Game.StartAsync();
        await OpenShardAsync();
    }

    // The worker comes, and the group tells the directory so within a few seconds.
    public async Task OpenShardAsync()
    {
        await HeartbeatAsync();
        using var player = NewPlayer();
        await UntilAsync(
            async () => (await player.ReadShardsAsync()).Any(shard => shard.Id == ShardId && shard.IsOnline),
            "The directory never showed the Shard as online.");
    }

    public PlayerClient NewPlayer()
    {
        return new PlayerClient(Directory.Address);
    }

    public async Task<PlayerClient> RegisterAsync(string name)
    {
        var player = NewPlayer();
        await player.RegisterAsync(name);
        return player;
    }

    public async Task<SimulationWorkerHeartbeatResponse> HeartbeatAsync(
        IEnumerable<SimulationSessionChange>? confirmed = null)
    {
        var template = PostgresIntegrationTestContext.CreateHeartbeatRequest(RuntimeId);
        return Succeeded(await Worker.HeartbeatSimulationWorkerAsync(
            GameTestService.WorkerId,
            new SimulationWorkerHeartbeatRequest(
                template.FleetId!,
                template.NodeId!,
                template.ShardId!,
                template.WorldId!,
                template.RuntimeId!,
                template.StartedAt,
                template.Host!,
                template.UdpPort,
                template.MaxConnections,
                0,
                template.ProtocolVersion,
                template.SimulationRevision!,
                template.CollisionRevision!,
                template.ItemCatalogRevision!,
                template.QuestCatalogRevision!,
                template.AbilityCatalogRevision!,
                template.ServiceContractVersion!.Value)
            {
                ConfirmedSessionChanges = confirmed?
                    .Select(change => new SimulationSessionChangeConfirmation(change.SimulationSessionId, change.Revision))
                    .ToArray()
            },
            TestContext.Current.CancellationToken));
    }

    public async Task<ActiveSimulationSession> ConsumeAsync(JoinShardResponse ticket)
    {
        return ActiveSimulationSession.FromJoinTicket(Succeeded(await Worker.ConsumeJoinTicketAsync(
            JoinTicketProofs.JoinRequest(ticket),
            GameTestService.WorkerId,
            RuntimeId,
            ShardId,
            TestContext.Current.CancellationToken)));
    }

    public async Task<ActiveSimulationSession> EnterAsync(PlayerClient player, Guid characterId)
    {
        return await ConsumeAsync(await player.JoinAsync(characterId));
    }

    public async Task SaveAsync(ActiveSimulationSession session, long sequence, float x)
    {
        Succeeded(await Worker.CheckpointCharacterStatesAsync(
            GameTestService.WorkerId,
            new SimulationCharacterCheckpointRequest(
                RuntimeId,
                [new SimulationCharacterCheckpointEntry(session.SimulationSessionId, sequence, x, 0f, 5f, 90f, 50, 40)]),
            TestContext.Current.CancellationToken));
    }

    public async Task MoveItemAsync(ActiveSimulationSession session, Guid itemId, int slotIndex)
    {
        var state = await World.LoadStateAsync(session.CharacterId);
        Succeeded(await Worker.MutateSimulationItemsAsync(
            session.SimulationSessionId,
            new SimulationItemOperationRequest(
                Guid.NewGuid(),
                session.AccountId,
                session.CharacterId,
                GameTestService.WorkerId,
                RuntimeId,
                ShardId,
                session.SimulationSessionToken,
                new SimulationItemAccessRequest(false, false, false),
                "relocate",
                state.Revision,
                itemId,
                (await World.LoadItemAsync(itemId)).Revision,
                DestinationContainerId: state.PermanentInventoryContainerId,
                DestinationSlotIndex: slotIndex),
            TestContext.Current.CancellationToken));
        Assert.Equal(slotIndex, (await World.LoadItemAsync(itemId)).ContainerSlotIndex);
    }

    public async Task LeaveAsync(ActiveSimulationSession session)
    {
        Succeeded(await Worker.ReleaseSimulationSessionAsync(
            session.SimulationSessionId,
            RuntimeId,
            session.SimulationSessionToken,
            TestContext.Current.CancellationToken));
    }

    public async Task<Guid> GrantAsync(Guid characterId, int slotIndex)
    {
        var inventory = (await World.LoadStateAsync(characterId)).PermanentInventoryContainerId;
        return await World.GrantAsync(characterId, "fixture.potion", 1, inventory, slotIndex);
    }

    // Gives gold with its row in the ledger.
    public static async Task CreditAsync(PostgresIntegrationTestContext context, Guid characterId, long amount)
    {
        var wallet = context.Services.GetRequiredService<ICharacterWallet>();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var credit = await wallet.CreditAsync(
            new PostgresTransactionScope(connection, transaction),
            characterId,
            amount,
            new CurrencyChangeSource(CurrencySourceKinds.Development, "two_services_test", null),
            CancellationToken.None);
        Assert.True(credit.Succeeded);
        await transaction.CommitAsync();
    }

    // How the plays of a character stand in the directory, oldest first.
    public Task<string> DirectoryPlaysAsync(Guid characterId)
    {
        return ReadDirectoryAsync(
            $"""
            select coalesce(string_agg(
                case when ended_at is not null then 'ended' when started_at is not null then 'in world' else 'open' end,
                ', ' order by opened_at), '')
            from account_plays where character_id = '{characterId}';
            """);
    }

    // The background service of the group reports a play right after each change, and again every few
    // seconds while the directory does not answer.
    public async Task UntilPlaysAsync(Guid characterId, string expected)
    {
        var plays = "";
        for (var attempt = 0; attempt < 450 && plays != expected; attempt++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            plays = await DirectoryPlaysAsync(characterId);
        }

        Assert.Equal(expected, plays);
    }

    // Nothing waits, the audit across both databases finds nothing, and neither does the one of the
    // items and the gold.
    public async Task AssertBothSidesAgreeAsync()
    {
        await UntilAsync(
            async () => await Database.ExecuteScalarIntAsync("select count(*) from simulation_plays where unreported;") == 0
                && await ReadDirectoryAsync("select count(*)::text from account_notes;") == "0",
            "The two sides never told each other everything.");
        var (exitCode, output, error) = await Directory.RunAsync("opening-check", "--audit");
        Assert.True(exitCode == 0, output + error);
        await EconomyAudit.AssertCleanAsync(Database);
    }

    public async Task<string> ReadDirectoryAsync(string sql)
    {
        await using var command = Directory.DataSource.CreateCommand(sql);
        return (string)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    // Longer than every pause between two rounds of a background service.
    public static async Task UntilAsync(Func<Task<bool>> isTrue, string otherwise)
    {
        for (var attempt = 0; attempt < 450; attempt++)
        {
            if (await isTrue())
            {
                return;
            }

            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Fail(otherwise);
    }

    public async ValueTask DisposeAsync()
    {
        toGame.Dispose();
        await Game.DisposeAsync();
        await Directory.DisposeAsync();
    }

    private static T Succeeded<T>(GameServiceResult<T> result)
        where T : class
    {
        Assert.True(result.Succeeded, $"{result.Error?.Code}: {result.Error?.Message}");
        return result.Value!;
    }
}
