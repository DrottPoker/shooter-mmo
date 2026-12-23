using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.Integration.Tests;

// The worker's own client and session store against GameService's routes, one message at a time,
// with the store calls that the worker makes around each message.
internal sealed class InProcessWorkerSessions : IDisposable
{
    private const string WorkerId = "local-simulation-worker-1";
    private const string RuntimeId = "integration-worker-runtime";
    private const string ShardId = "local-shard-1";

    private readonly PostgresIntegrationTestContext context;
    private readonly InProcessWorkerRoutes routes;
    private readonly HttpClient httpClient;

    public InProcessWorkerSessions(PostgresIntegrationTestContext context)
    {
        this.context = context;
        routes = new InProcessWorkerRoutes(context, WorkerId);
        httpClient = new HttpClient(routes) { BaseAddress = new Uri("http://game-service.test") };
        Client = new GameServiceClient(httpClient);
    }

    public GameServiceClient Client { get; }

    public ActiveSimulationSessionStore Sessions { get; } = new();

    // Asks GameService for a ticket and consumes it as the worker's join service does.
    public async Task<ActiveSimulationSession> ConsumeAsync(
        AuthenticatedAccount account,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var consumed = await SendConsumeAsync(account, characterId, cancellationToken);
        Assert.True(consumed.Succeeded, consumed.Error?.Code + ": " + consumed.Error?.Message);
        return ActiveSimulationSession.FromJoinTicket(consumed.Value!);
    }

    // GameService creates the session and its answer never reaches the worker.
    public async Task LoseConsumeAnswerAsync(
        AuthenticatedAccount account,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        routes.LoseNextAnswer = true;
        AssertLost(await SendConsumeAsync(account, characterId, cancellationToken));
    }

    // Sends the registry heartbeat and applies its answer. Returns the account sessions that the
    // answer ended, by simulation session.
    public async Task<IReadOnlyDictionary<Guid, string>> HeartbeatAsync(CancellationToken cancellationToken)
    {
        var requested = Sessions.GetTimestamp();
        var confirmations = Sessions.ListChangeConfirmations(1_000);
        var heartbeat = await SendHeartbeatAsync(confirmations, cancellationToken);
        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Code + ": " + heartbeat.Error?.Message);
        Sessions.ForgetChangeConfirmations(confirmations);
        Sessions.RenewLease(
            heartbeat.Value!.SessionLeaseEpoch,
            requested,
            TimeSpan.FromSeconds(heartbeat.Value.SessionLeaseSeconds));
        return new Dictionary<Guid, string>(Sessions.ApplyChanges(heartbeat.Value.SessionChanges));
    }

    // GameService renews the lease and takes the confirmations, and its answer never reaches the
    // worker.
    public async Task LoseHeartbeatAnswerAsync(CancellationToken cancellationToken)
    {
        routes.LoseNextAnswer = true;
        AssertLost(await SendHeartbeatAsync(Sessions.ListChangeConfirmations(1_000), cancellationToken));
    }

    private async Task<GameServiceResult<ConsumedSimulationJoinTicketResponse>> SendConsumeAsync(
        AuthenticatedAccount account,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var join = await context.ShardService.CreateJoinTicketAsync(
            account,
            ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(characterId),
            cancellationToken);
        Assert.True(join.Succeeded, join.Error?.Message);
        return await Client.ConsumeJoinTicketAsync(
            JoinTicketProofs.JoinRequest(join.Value!),
            WorkerId,
            RuntimeId,
            ShardId,
            cancellationToken);
    }

    private Task<GameServiceResult<SimulationWorkerHeartbeatResponse>> SendHeartbeatAsync(
        IReadOnlyList<SimulationSessionChangeConfirmation> confirmations,
        CancellationToken cancellationToken)
    {
        var template = PostgresIntegrationTestContext.CreateHeartbeatRequest(RuntimeId);
        return Client.HeartbeatSimulationWorkerAsync(
            WorkerId,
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
                Sessions.ListActiveSessions().Count,
                template.ProtocolVersion,
                template.SimulationRevision!,
                template.CollisionRevision!,
                template.ItemCatalogRevision!,
                template.QuestCatalogRevision!,
                template.AbilityCatalogRevision!,
                template.ServiceContractVersion!.Value)
            {
                ConfirmedSessionChanges = confirmations
            },
            cancellationToken);
    }

    // Sends the list of the store's sessions and returns what GameService finds different.
    public async Task<IReadOnlyList<SimulationSessionDifference>> CompareAsync(CancellationToken cancellationToken)
    {
        var comparison = await Client.CompareSimulationSessionsAsync(
            WorkerId,
            new SimulationSessionComparisonRequest(
                RuntimeId,
                Sessions.ListForComparison()
                    .Select(entry => new SimulationSessionComparisonEntry(
                        entry.Key.SimulationSessionId,
                        entry.Key.SimulationSessionToken)
                    {
                        ItemStateRevision = entry.Key.CarryState.ItemStateRevision,
                        BlockRevision = entry.Key.BlockRevision,
                        ChatMutedUntil = entry.Key.ChatMutedUntil,
                        AccountSessionEnded = entry.Value
                    })
                    .ToArray()),
            cancellationToken);
        Assert.True(comparison.Succeeded, comparison.Error?.Code + ": " + comparison.Error?.Message);
        return comparison.Value!.Differences;
    }

    public void Dispose()
    {
        httpClient.Dispose();
        routes.Dispose();
    }

    private static void AssertLost<T>(GameServiceResult<T> result)
    {
        Assert.False(result.Succeeded);
        Assert.True(GameServiceOutcome.IsTransient(result.Error!.Code, result.StatusCode), result.Error.Code);
    }
}
