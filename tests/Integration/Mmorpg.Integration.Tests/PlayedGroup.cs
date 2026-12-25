using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.Integration.Tests;

// A GameService as it runs live and the worker of its Shard, which reaches it over HTTP.
internal sealed class PlayedGroup : IAsyncDisposable
{
    public const string RuntimeId = "integration-worker-runtime";

    private readonly HttpClient toGame;

    public PlayedGroup(PostgresIntegrationTestContext database, GameTestService game, string shardId)
    {
        Database = database;
        Game = game;
        ShardId = shardId;
        World = new ItemScenarioWorld(database);
        toGame = new HttpClient { BaseAddress = game.Address, Timeout = TimeSpan.FromSeconds(20) };
        toGame.DefaultRequestHeaders.Add(GameServiceAuthenticationHandler.SimulationWorkerIdHeader, GameTestService.WorkerId);
        toGame.DefaultRequestHeaders.Add(GameServiceAuthenticationHandler.SimulationWorkerSecretHeader, GameTestService.WorkerSecret);
        Worker = new GameServiceClient(toGame);
    }

    // The database of GameService, for what the test looks at and prepares in it.
    public PostgresIntegrationTestContext Database { get; }

    public GameTestService Game { get; }

    public string ShardId { get; }

    public ItemScenarioWorld World { get; }

    public GameServiceClient Worker { get; }

    public async Task<SimulationWorkerHeartbeatResponse> HeartbeatAsync(
        IEnumerable<SimulationSessionChange>? confirmed = null)
    {
        var template = PostgresIntegrationTestContext.CreateHeartbeatRequest(RuntimeId, workerShardId: ShardId);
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

    public ValueTask DisposeAsync()
    {
        toGame.Dispose();
        return Game.DisposeAsync();
    }

    private static T Succeeded<T>(GameServiceResult<T> result)
        where T : class
    {
        Assert.True(result.Succeeded, $"{result.Error?.Code}: {result.Error?.Message}");
        return result.Value!;
    }
}
