using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.Testing;
using WorkerAccessRequest = Mmorpg.SimulationWorker.GameServiceApi.SimulationItemAccessRequest;
using WorkerItemOperationRequest = Mmorpg.SimulationWorker.GameServiceApi.SimulationItemOperationRequest;

namespace Mmorpg.Integration.Tests;

// The worker's calls against two GameService processes on one database, where the process that did
// the work goes away before its answer arrives, so the same call reaches the other process. What it
// did must stand once, whichever process says so.
public sealed class TwoGameServicesIntegrationTests
{
    private const string Item = "fixture.potion";

    [PostgresIntegrationFact]
    public async Task AnItemOperationWhoseAnswerWasLostIsDoneOnceAndAnsweredByTheOtherProcess()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var services = await TwoGameServices.StartAsync(context);
        var player = await context.RegisterPlayerAsync();
        await HeartbeatAsync(services, cancellationToken);
        var session = await JoinAsync(context, services, player.Account, player.Character.Id, cancellationToken);
        var world = new ItemScenarioWorld(context);
        var before = await world.LoadStateAsync(player.Character.Id);
        var itemId = await world.GrantAsync(player.Character.Id, Item, 1, before.PermanentInventoryContainerId, 0);
        var revision = (await world.LoadStateAsync(player.Character.Id)).Revision;
        var request = new WorkerItemOperationRequest(
            Guid.NewGuid(),
            session.AccountId,
            session.CharacterId,
            TwoGameServices.WorkerId,
            TwoGameServices.RuntimeId,
            TwoGameServices.ShardId,
            session.SimulationSessionToken,
            new WorkerAccessRequest(false, false, false),
            "relocate",
            revision,
            itemId,
            (await world.LoadItemAsync(itemId)).Revision,
            DestinationContainerId: before.PermanentInventoryContainerId,
            DestinationSlotIndex: 3);

        services.CutNextAnswer();
        var moved = await services.Client.MutateSimulationItemsAsync(session.SimulationSessionId, request, cancellationToken);

        Assert.True(moved.Succeeded, moved.Error?.Code + ": " + moved.Error?.Message);
        AssertSentToBoth(services);
        Assert.Equal(revision + 1, Assert.Single(moved.Value!.CharacterRevisions).Revision);
        Assert.Equal(revision + 1, (await world.LoadStateAsync(player.Character.Id)).Revision);
        Assert.Equal(3, (await world.LoadItemAsync(itemId)).ContainerSlotIndex);
        Assert.Equal(1, await context.ExecuteScalarIntAsync($"select count(*) from item_operations where operation_id = '{request.OperationId}';"));
        await EconomyAudit.AssertCleanAsync(context);
    }

    // A consumed ticket is never sent again. The session that nobody got is taken over by the next
    // ticket, which the player's client asks for, whichever process answers.
    [PostgresIntegrationFact]
    public async Task AJoinWhoseAnswerWasLostIsNotRepeatedAndTheNextTicketTakesTheSessionOver()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var services = await TwoGameServices.StartAsync(context);
        var player = await context.RegisterPlayerAsync();
        await HeartbeatAsync(services, cancellationToken);
        var sent = services.Requests.Count;

        services.CutNextAnswer();
        var lost = await ConsumeAsync(context, services, player.Account, player.Character.Id, cancellationToken);

        Assert.False(lost.Succeeded);
        Assert.True(GameServiceOutcome.IsTransient(lost.Error!.Code, lost.StatusCode), lost.Error.Code);
        Assert.Equal(sent + 1, services.Requests.Count);
        Assert.Equal(1, await LiveSessionsAsync(context));

        var next = await ConsumeAsync(context, services, player.Account, player.Character.Id, cancellationToken);

        Assert.True(next.Succeeded, next.Error?.Code + ": " + next.Error?.Message);
        Assert.Equal(1, await LiveSessionsAsync(context));
    }

    [PostgresIntegrationFact]
    public async Task ALeaseRenewalACheckpointAListAndAReleaseStandOnceWhenTheirAnswersAreLost()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var services = await TwoGameServices.StartAsync(context);
        var player = await context.RegisterPlayerAsync();
        var epoch = (await HeartbeatAsync(services, cancellationToken)).SessionLeaseEpoch;
        var session = await JoinAsync(context, services, player.Account, player.Character.Id, cancellationToken);

        services.CutNextAnswer();
        var renewed = await HeartbeatAsync(services, cancellationToken);
        AssertSentToBoth(services);
        Assert.Equal(epoch, renewed.SessionLeaseEpoch);

        services.CutNextAnswer();
        var compared = await services.Client.CompareSimulationSessionsAsync(
            TwoGameServices.WorkerId,
            new SimulationSessionComparisonRequest(
                TwoGameServices.RuntimeId,
                [new SimulationSessionComparisonEntry(session.SimulationSessionId, session.SimulationSessionToken)
                {
                    ItemStateRevision = session.CarryState.ItemStateRevision,
                    BlockRevision = session.BlockRevision,
                    ChatMutedUntil = session.ChatMutedUntil
                }]),
            cancellationToken);
        Assert.True(compared.Succeeded, compared.Error?.Code + ": " + compared.Error?.Message);
        Assert.Empty(compared.Value!.Differences);
        AssertSentToBoth(services);

        services.CutNextAnswer();
        var saved = await services.Client.CheckpointCharacterStatesAsync(
            TwoGameServices.WorkerId,
            new SimulationCharacterCheckpointRequest(
                TwoGameServices.RuntimeId,
                [new SimulationCharacterCheckpointEntry(session.SimulationSessionId, 1, 4f, 0f, 5f, 90f, 50, 40)]),
            cancellationToken);
        Assert.True(saved.Succeeded, saved.Error?.Code + ": " + saved.Error?.Message);
        AssertSentToBoth(services);

        services.CutNextAnswer();
        var released = await services.Client.ReleaseSimulationSessionAsync(
            session.SimulationSessionId,
            TwoGameServices.RuntimeId,
            session.SimulationSessionToken,
            null,
            cancellationToken);
        Assert.True(released.Succeeded, released.Error?.Code + ": " + released.Error?.Message);
        AssertSentToBoth(services);
        Assert.Equal(0, await LiveSessionsAsync(context));
        await EconomyAudit.AssertCleanAsync(context);
    }

    // The orderly stop: calls go on at the other process, without a failure for the worker.
    [PostgresIntegrationFact]
    public async Task CallsGoOnWhenOneProcessStops()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var services = await TwoGameServices.StartAsync(context);
        var player = await context.RegisterPlayerAsync();
        await HeartbeatAsync(services, cancellationToken);
        await HeartbeatAsync(services, cancellationToken);
        Assert.Equal(2, services.Requests.Select(request => request.Host).Distinct().Count());

        await services.StopHostAsync(0);

        for (var call = 0; call < 10; call++)
        {
            await HeartbeatAsync(services, cancellationToken);
        }

        var session = await JoinAsync(context, services, player.Account, player.Character.Id, cancellationToken);
        Assert.False(session.IsReconnect);
    }

    private static async Task<SimulationWorkerHeartbeatResponse> HeartbeatAsync(
        TwoGameServices services,
        CancellationToken cancellationToken)
    {
        var template = PostgresIntegrationTestContext.CreateHeartbeatRequest(TwoGameServices.RuntimeId);
        var result = await services.Client.HeartbeatSimulationWorkerAsync(
            TwoGameServices.WorkerId,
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
                template.ServiceContractVersion!.Value),
            cancellationToken);
        Assert.True(result.Succeeded, result.Error?.Code + ": " + result.Error?.Message);
        return result.Value!;
    }

    private static async Task<ActiveSimulationSession> JoinAsync(
        PostgresIntegrationTestContext context,
        TwoGameServices services,
        AuthenticatedAccount account,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var consumed = await ConsumeAsync(context, services, account, characterId, cancellationToken);
        Assert.True(consumed.Succeeded, consumed.Error?.Code + ": " + consumed.Error?.Message);
        return ActiveSimulationSession.FromJoinTicket(consumed.Value!);
    }

    private static async Task<GameServiceResult<ConsumedSimulationJoinTicketResponse>> ConsumeAsync(
        PostgresIntegrationTestContext context,
        TwoGameServices services,
        AuthenticatedAccount account,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var ticket = await context.ShardService.CreateJoinTicketAsync(
            account,
            TwoGameServices.ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(characterId),
            cancellationToken);
        Assert.True(ticket.Succeeded, ticket.Error?.Message);
        return await services.Client.ConsumeJoinTicketAsync(
            JoinTicketProofs.JoinRequest(ticket.Value!),
            TwoGameServices.WorkerId,
            TwoGameServices.RuntimeId,
            TwoGameServices.ShardId,
            cancellationToken);
    }

    // The last two requests are the same call, first at one process and then at the other.
    private static void AssertSentToBoth(TwoGameServices services)
    {
        var last = services.Requests.TakeLast(2).ToArray();
        Assert.Equal(last[0].Path, last[1].Path);
        Assert.NotEqual(last[0].Host, last[1].Host);
    }

    private static Task<int> LiveSessionsAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync("select count(*) from character_simulation_sessions where released_at is null;");
    }
}
