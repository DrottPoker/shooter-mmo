using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Database;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.Integration.Tests;

public sealed class AuthSimulationFlowIntegrationTests
{
    private const string LocalWorkerId = "local-simulation-worker-1";
    private const string LocalRuntimeId = "integration-worker-runtime";
    private const string LocalShardId = "local-shard-1";

    [PostgresIntegrationFact]
    public async Task RegistrationCharacterAndSimulationSessionLifecyclePersistsAcrossServices()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await context.InitializeDatabaseAsync();

        Assert.Equal(12, await CountFoundationTablesAsync(context));
        Assert.Equal(ExpectedMigrationCount(context), await CountAppliedMigrationsAsync(context));
        Assert.Equal(
            2,
            await context.ExecuteScalarIntAsync(
                "select count(*) from world_definitions where id in ('development-world-1', 'development-world-2');"));
        Assert.Equal(
            0,
            await context.ExecuteScalarIntAsync(
                "select count(*) from world_definitions where id = 'local-world-1';"));

        var player = await context.RegisterPlayerAsync();
        var characters = await context.CharacterService.ListAsync(
            player.Registration.AccountId,
            CancellationToken.None);

        Assert.Single(characters.Value!);
        Assert.Equal(player.Character.Id, characters.Value!.Single().Id);

        var join = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);

        Assert.True(join.Succeeded, join.Error?.Message);
        Assert.False(join.Value!.IsReconnect);
        Assert.Equal(LocalShardId, join.Value.Shard.Id);
        Assert.Equal("development-world-1", join.Value.Shard.WorldId);
        Assert.Equal(LocalWorkerId, join.Value.Endpoint.WorkerId);
        Assert.Equal(LocalRuntimeId, join.Value.Endpoint.RuntimeId);

        var wrongWorker = await context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(
                join.Value,
                "another-worker",
                LocalRuntimeId,
                LocalShardId),
            CancellationToken.None);

        Assert.False(wrongWorker.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, wrongWorker.StatusCode);
        Assert.Equal("wrong_simulation_worker", wrongWorker.Error!.Code);
        Assert.Equal(1, await CountActiveTicketsAsync(context));

        var consumed = await ConsumeLocalTicketAsync(context, join.Value);

        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        Assert.Equal(player.Character.Id, consumed.Value!.CharacterId);
        Assert.Equal("Integration Hero", consumed.Value.CharacterName);
        Assert.Equal(LocalShardId, consumed.Value.ShardId);
        Assert.Equal("development-world-1", consumed.Value.WorldId);
        Assert.Equal(LocalWorkerId, consumed.Value.WorkerId);
        Assert.Equal(LocalRuntimeId, consumed.Value.WorkerRuntimeId);
        Assert.NotEqual(Guid.Empty, consumed.Value.SimulationSessionId);
        Assert.False(string.IsNullOrWhiteSpace(consumed.Value.SimulationSessionToken));
        Assert.Equal(0, consumed.Value.CarriedWeight);
        Assert.Equal(200, consumed.Value.CarryCapacity);
        Assert.True(consumed.Value.ItemStateRevision >= 0);
        Assert.False(consumed.Value.IsReconnect);
        Assert.Equal(1, await CountActiveSimulationSessionsAsync(context));

        var consumedAgain = await ConsumeLocalTicketAsync(context, join.Value);
        Assert.False(consumedAgain.Succeeded);
        Assert.Equal(StatusCodes.Status401Unauthorized, consumedAgain.StatusCode);

        var heartbeat = (await HeartbeatAsync(context, consumed.Value.SimulationSessionId, consumed.Value.SimulationSessionToken)).Lease;

        Assert.NotNull(heartbeat);
        Assert.False(heartbeat.Released);
        Assert.True(heartbeat.ExpiresAt >= consumed.Value.SessionExpiresAt);
        Assert.Equal(consumed.Value.ItemStateRevision, heartbeat.ItemStateRevision);
        Assert.Equal(consumed.Value.CarriedWeight, heartbeat.CarriedWeight);
        Assert.Equal(consumed.Value.CarryCapacity, heartbeat.CarryCapacity);

        var firstRelease = await context.SimulationSessionService.ReleaseAsync(
            consumed.Value.SimulationSessionId,
            LocalWorkerId,
            Release(consumed.Value.SimulationSessionToken),
            CancellationToken.None);
        var secondRelease = await context.SimulationSessionService.ReleaseAsync(
            consumed.Value.SimulationSessionId,
            LocalWorkerId,
            Release(consumed.Value.SimulationSessionToken),
            CancellationToken.None);

        Assert.True(firstRelease.Succeeded, firstRelease.Error?.Message);
        Assert.True(secondRelease.Succeeded, secondRelease.Error?.Message);
        Assert.True(firstRelease.Value!.Released);
        Assert.True(secondRelease.Value!.Released);
        Assert.Equal(0, await CountActiveSimulationSessionsAsync(context));

        var heartbeatAfterRelease = await HeartbeatAsync(
            context,
            consumed.Value.SimulationSessionId,
            consumed.Value.SimulationSessionToken);

        Assert.Null(heartbeatAfterRelease.Lease);
        Assert.Equal("invalid_simulation_session", heartbeatAfterRelease.Error!.Code);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task RevokingAnotherAccountsSessionLeavesItsTicketsAndSimulationSessionsUntouched()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var attacker = await context.RegisterPlayerAsync(
            "revoke-attacker@example.com",
            "revoke_attacker",
            "Revoke Attacker");
        var victim = await context.RegisterPlayerAsync(
            "revoke-victim@example.com",
            "revoke_victim",
            "Revoke Victim");

        var join = await context.ShardService.CreateJoinTicketAsync(
            victim.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(victim.Character.Id),
            CancellationToken.None);
        Assert.True(join.Succeeded, join.Error?.Message);

        var revokeWithPendingTicket = await context.SessionService.RevokeAsync(
            attacker.Registration.AccountId,
            victim.Registration.SessionId,
            AccountSessionRevocationReason.ManualRevoke,
            CancellationToken.None);
        Assert.True(revokeWithPendingTicket.Succeeded, revokeWithPendingTicket.Error?.Message);
        Assert.Equal(1, await CountActiveTicketsAsync(context));

        var consumed = await ConsumeLocalTicketAsync(context, join.Value!);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);

        var revokeWithActiveSession = await context.SessionService.RevokeAsync(
            attacker.Registration.AccountId,
            victim.Registration.SessionId,
            AccountSessionRevocationReason.ManualRevoke,
            CancellationToken.None);
        Assert.True(revokeWithActiveSession.Succeeded, revokeWithActiveSession.Error?.Message);
        Assert.Equal(1, await CountActiveSimulationSessionsAsync(context));

        var heartbeat = (await HeartbeatAsync(context, consumed.Value!.SimulationSessionId, consumed.Value.SimulationSessionToken)).Lease;
        Assert.NotNull(heartbeat);
        Assert.False(heartbeat.Released);
        Assert.NotNull(await context.SessionService.AuthenticateTokenAsync(
            victim.Registration.SessionToken,
            CancellationToken.None));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task CarryStateAndEquipmentAreFencedIntoJoinHeartbeatAndReconnect()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync(
            "carry-join@example.com",
            "carry_join_player",
            "Carry Join Hero");
        var actor = ItemTransactionActor.ForOfflineAccount(player.Registration.AccountId);
        var snapshot = (await context.ItemQueryService.GetCharacterInventoryAsync(
            player.Registration.AccountId,
            player.Character.Id,
            CancellationToken.None)).Value!;
        var grantBag = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<GrantItemCommand>(
                Guid.NewGuid(),
                actor,
                new GrantItemCommand(
                    player.Character.Id,
                    snapshot.ItemStateRevision,
                    "fixture.pack",
                    1,
                    snapshot.PermanentInventory.ContainerId,
                    0)),
            CancellationToken.None);
        Assert.True(grantBag.Succeeded, grantBag.Error?.Message);
        var bag = Assert.Single(grantBag.ItemRevisions);

        snapshot = (await context.ItemQueryService.GetCharacterInventoryAsync(
            player.Registration.AccountId,
            player.Character.Id,
            CancellationToken.None)).Value!;
        var equipBag = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<EquipItemCommand>(
                Guid.NewGuid(),
                actor,
                new EquipItemCommand(
                    player.Character.Id,
                    snapshot.ItemStateRevision,
                    bag.ItemInstanceId,
                    bag.Revision,
                    "bag")),
            CancellationToken.None);
        Assert.True(equipBag.Succeeded, equipBag.Error?.Message);

        snapshot = (await context.ItemQueryService.GetCharacterInventoryAsync(
            player.Registration.AccountId,
            player.Character.Id,
            CancellationToken.None)).Value!;
        var grantAmmunition = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<GrantItemCommand>(
                Guid.NewGuid(),
                actor,
                new GrantItemCommand(
                    player.Character.Id,
                    snapshot.ItemStateRevision,
                    "fixture.arrow",
                    60,
                    snapshot.EquippedBag!.Contents.ContainerId,
                    6)),
            CancellationToken.None);
        Assert.True(grantAmmunition.Succeeded, grantAmmunition.Error?.Message);

        snapshot = (await context.ItemQueryService.GetCharacterInventoryAsync(
            player.Registration.AccountId,
            player.Character.Id,
            CancellationToken.None)).Value!;
        Assert.Equal(60, snapshot.CarriedWeight);
        Assert.Equal(250, snapshot.CarryCapacity);

        // Only worn definitions reach character selection. The arrows inside the bag stay private.
        var roster = await context.CharacterService.ListAsync(player.Registration.AccountId, CancellationToken.None);
        var worn = Assert.Single(Assert.Single(roster.Value!).Preview!.Equipment);
        Assert.Equal("bag", worn.EquipmentSlotId);
        Assert.Equal("fixture.pack", worn.DefinitionId);

        var join = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(join.Succeeded, join.Error?.Message);
        var consumed = await ConsumeLocalTicketAsync(context, join.Value!);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        Assert.Equal(snapshot.ItemStateRevision, consumed.Value!.ItemStateRevision);
        Assert.Equal(snapshot.CarriedWeight, consumed.Value.CarriedWeight);
        Assert.Equal(snapshot.CarryCapacity, consumed.Value.CarryCapacity);
        var joinedBag = Assert.Single(consumed.Value.Equipment);
        Assert.Equal("bag", joinedBag.EquipmentSlotId);
        Assert.Equal(bag.ItemInstanceId, joinedBag.ItemInstanceId);
        Assert.Equal("fixture.pack", joinedBag.DefinitionId);
        Assert.Equal(1, joinedBag.Quantity);

        var grantWhileActive = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<GrantItemCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForSystem(),
                new GrantItemCommand(
                    player.Character.Id,
                    consumed.Value.ItemStateRevision,
                    "fixture.ring",
                    1,
                    snapshot.PermanentInventory.ContainerId,
                    0)),
            CancellationToken.None);
        Assert.True(grantWhileActive.Succeeded, grantWhileActive.Error?.Message);
        var committedCarry = Assert.Single(grantWhileActive.CharacterRevisions);
        Assert.True(committedCarry.Revision > consumed.Value.ItemStateRevision);
        Assert.Equal(61, committedCarry.CarriedWeight);
        Assert.Equal(250, committedCarry.CarryCapacity);

        var heartbeat = (await HeartbeatAsync(context, consumed.Value.SimulationSessionId, consumed.Value.SimulationSessionToken)).Lease;
        Assert.NotNull(heartbeat);
        Assert.Equal(committedCarry.Revision, heartbeat.ItemStateRevision);
        Assert.Equal(committedCarry.CarriedWeight, heartbeat.CarriedWeight);
        Assert.Equal(committedCarry.CarryCapacity, heartbeat.CarryCapacity);
        Assert.Equal(consumed.Value.Equipment, heartbeat.Equipment);

        var reconnectTicket = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(reconnectTicket.Succeeded, reconnectTicket.Error?.Message);
        var reconnect = await ConsumeLocalTicketAsync(
            context,
            reconnectTicket.Value!);
        Assert.True(reconnect.Succeeded, reconnect.Error?.Message);
        Assert.True(reconnect.Value!.IsReconnect);
        Assert.Equal(heartbeat.ItemStateRevision, reconnect.Value.ItemStateRevision);
        Assert.Equal(heartbeat.CarriedWeight, reconnect.Value.CarriedWeight);
        Assert.Equal(heartbeat.CarryCapacity, reconnect.Value.CarryCapacity);
        Assert.Equal(heartbeat.Equipment, reconnect.Value.Equipment);

        await EconomyAudit.AssertCleanAsync(context);
    }

    // The worker enforces the rule set of the Shard row, so a changed row reaches it.
    [PostgresIntegrationFact]
    public async Task WorkerHeartbeatReturnsTheShardRuleSet()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);
        var seeded = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(),
            CancellationToken.None);
        Assert.True(seeded.Succeeded, seeded.Error?.Message);
        Assert.Equal("mvp-open-risk", seeded.Value!.RuleSet);

        await context.ExecuteAsync(
            "update shards set rule_set = 'closed-test' where id = 'local-shard-1';");
        var changed = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(),
            CancellationToken.None);

        Assert.True(changed.Succeeded, changed.Error?.Message);
        Assert.Equal("closed-test", changed.Value!.RuleSet);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task JoinRequiresTheWorkerToRunTheMirroredItemCatalog()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var mismatched = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                ItemCatalogRevision = "another-item-catalog-revision"
            },
            CancellationToken.None);
        Assert.True(mismatched.Succeeded, mismatched.Error?.Message);
        Assert.Equal("another-item-catalog-revision", mismatched.Value!.ItemCatalogRevision);

        var rejected = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.False(rejected.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, rejected.StatusCode);
        Assert.Equal("simulation_worker_item_catalog_mismatch", rejected.Error!.Code);
        Assert.Equal(0, await CountActiveTicketsAsync(context));

        var matching = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(),
            CancellationToken.None);
        Assert.True(matching.Succeeded, matching.Error?.Message);
        Assert.Equal(
            PostgresIntegrationTestContext.FixtureItemCatalogRevision,
            matching.Value!.ItemCatalogRevision);
        var join = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(join.Succeeded, join.Error?.Message);
        var consumed = await ConsumeLocalTicketAsync(context, join.Value!);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);

        // A reconnect to the owning worker is rejected once that worker reports another catalog.
        var changed = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                ItemCatalogRevision = "another-item-catalog-revision"
            },
            CancellationToken.None);
        Assert.True(changed.Succeeded, changed.Error?.Message);
        var reconnect = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.False(reconnect.Succeeded);
        Assert.Equal("simulation_worker_item_catalog_mismatch", reconnect.Error!.Code);

        var missing = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                ItemCatalogRevision = null
            },
            CancellationToken.None);
        Assert.False(missing.Succeeded);
        Assert.Equal(StatusCodes.Status400BadRequest, missing.StatusCode);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task JoinRequiresTheWorkerToRunTheMirroredQuestCatalog()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var mismatched = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                QuestCatalogRevision = "another-quest-catalog-revision"
            },
            CancellationToken.None);
        Assert.True(mismatched.Succeeded, mismatched.Error?.Message);
        Assert.Equal("another-quest-catalog-revision", mismatched.Value!.QuestCatalogRevision);

        var rejected = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.False(rejected.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, rejected.StatusCode);
        Assert.Equal("simulation_worker_quest_catalog_mismatch", rejected.Error!.Code);
        Assert.Equal(0, await CountActiveTicketsAsync(context));

        var matching = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(),
            CancellationToken.None);
        Assert.True(matching.Succeeded, matching.Error?.Message);
        Assert.Equal(
            PostgresIntegrationTestContext.FixtureQuestCatalogRevision,
            matching.Value!.QuestCatalogRevision);
        var join = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(join.Succeeded, join.Error?.Message);

        var missing = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                QuestCatalogRevision = null
            },
            CancellationToken.None);
        Assert.False(missing.Succeeded);
        Assert.Equal(StatusCodes.Status400BadRequest, missing.StatusCode);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task JoinRequiresTheWorkerToRunTheServedAbilityCatalog()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var mismatched = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                AbilityCatalogRevision = "another-ability-catalog-revision"
            },
            CancellationToken.None);
        Assert.True(mismatched.Succeeded, mismatched.Error?.Message);
        Assert.Equal("another-ability-catalog-revision", mismatched.Value!.AbilityCatalogRevision);

        var rejected = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.False(rejected.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, rejected.StatusCode);
        Assert.Equal("simulation_worker_ability_catalog_mismatch", rejected.Error!.Code);
        Assert.Equal(0, await CountActiveTicketsAsync(context));

        var matching = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(),
            CancellationToken.None);
        Assert.True(matching.Succeeded, matching.Error?.Message);
        Assert.Equal(
            PostgresIntegrationTestContext.FixtureAbilityCatalogRevision,
            matching.Value!.AbilityCatalogRevision);
        var join = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(join.Succeeded, join.Error?.Message);

        var missing = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                AbilityCatalogRevision = null
            },
            CancellationToken.None);
        Assert.False(missing.Succeeded);
        Assert.Equal(StatusCodes.Status400BadRequest, missing.StatusCode);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task RetriedJoinIsNotBlockedByTheAccountsOwnPendingTicket()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);
        var heartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                MaxConnections = 1,
                ActiveConnections = 0
            },
            CancellationToken.None);
        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);
        var player = await context.RegisterPlayerAsync();

        var firstAttempt = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(firstAttempt.Succeeded, firstAttempt.Error?.Message);

        // The UDP join failed and the player clicks Join again on the full worker.
        var retry = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);

        Assert.True(retry.Succeeded, retry.Error?.Message);
        Assert.Equal(1, await CountActiveTicketsAsync(context));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task PlayerPlacementCountsDevelopmentBotReservations()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);
        var heartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                MaxConnections = 3,
                ActiveConnections = 0
            },
            CancellationToken.None);
        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);
        var botAuthority = new DevelopmentSimulationBotAuthority(
            new DevelopmentSimulationBotOptions(
                true,
                new string('s', 32),
                TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(30),
                "Active Bot",
                1),
            TimeProvider.System);
        var shardService = ActivatorUtilities.CreateInstance<ShardService>(
            context.Services,
            botAuthority);
        var botPlacement = await context.Services
            .GetRequiredService<DevelopmentSimulationBotPlacementService>()
            .SelectPlacementAsync(LocalShardId, CancellationToken.None);
        Assert.NotNull(botPlacement);

        // Two bots reserve two of the three connections before either one connects.
        for (var botIndex = 1; botIndex <= 2; botIndex++)
        {
            var botTicket = botAuthority.IssueTicket(
                new DevelopmentSimulationBotTicketRequest(Guid.NewGuid(), botIndex, LocalShardId),
                botPlacement);
            Assert.True(botTicket.Succeeded, botTicket.Error?.Message);
        }

        var firstPlayer = await context.RegisterPlayerAsync();
        var firstJoin = await shardService.CreateJoinTicketAsync(
            firstPlayer.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(firstPlayer.Character.Id),
            CancellationToken.None);
        Assert.True(firstJoin.Succeeded, firstJoin.Error?.Message);

        var secondPlayer = await context.RegisterPlayerAsync(
            "bot-capacity@example.com",
            "bot_capacity",
            "Bot Capacity");
        var secondJoin = await shardService.CreateJoinTicketAsync(
            secondPlayer.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(secondPlayer.Character.Id),
            CancellationToken.None);

        Assert.False(secondJoin.Succeeded);
        Assert.Equal("shard_unavailable", secondJoin.Error!.Code);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task PlacementUsesAuthoritativeSessionsWithoutWaitingForWorkerHeartbeat()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);
        var heartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                MaxConnections = 1,
                ActiveConnections = 0
            },
            CancellationToken.None);
        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);

        var firstPlayer = await context.RegisterPlayerAsync();
        var firstJoin = await context.ShardService.CreateJoinTicketAsync(
            firstPlayer.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(firstPlayer.Character.Id),
            CancellationToken.None);
        Assert.True(firstJoin.Succeeded, firstJoin.Error?.Message);

        var firstSession = await ConsumeLocalTicketAsync(context, firstJoin.Value!);
        Assert.True(firstSession.Succeeded, firstSession.Error?.Message);

        var secondPlayer = await context.RegisterPlayerAsync(
            "capacity@example.com",
            "capacity_player",
            "Capacity Hero");
        var rejectedJoin = await context.ShardService.CreateJoinTicketAsync(
            secondPlayer.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(secondPlayer.Character.Id),
            CancellationToken.None);

        Assert.False(rejectedJoin.Succeeded);
        Assert.Equal("shard_unavailable", rejectedJoin.Error!.Code);

        var shards = await context.ShardService.ListShardsAsync(CancellationToken.None);
        var shard = Assert.Single(shards.Value!);
        Assert.False(shard.IsOnline);
        Assert.Equal(1, shard.ActivePlayers);
        Assert.Equal(1, shard.Capacity);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task ConcurrentTicketsReconnectAndCrossShardRulesKeepOneActiveSession()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync(
            "concurrency@example.com",
            "concurrency_player",
            "Concurrency Hero");

        var ticketTasks = Enumerable.Range(0, 2)
            .Select(_ => context.ShardService.CreateJoinTicketAsync(
                player.Account,
                LocalShardId,
                PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
                CancellationToken.None));

        var tickets = await Task.WhenAll(ticketTasks);
        Assert.All(tickets, result => Assert.True(result.Succeeded, result.Error?.Message));
        Assert.Equal(1, await CountActiveTicketsAsync(context));

        var consumedSessions = new List<ConsumedSimulationJoinTicketResponse>();
        foreach (var ticket in tickets)
        {
            var consume = await ConsumeLocalTicketAsync(context, ticket.Value!);
            if (consume.Succeeded)
            {
                consumedSessions.Add(consume.Value!);
            }
            else
            {
                Assert.Equal(StatusCodes.Status401Unauthorized, consume.StatusCode);
            }
        }

        var firstSession = Assert.Single(consumedSessions);
        Assert.Equal(1, await CountActiveSimulationSessionsAsync(context));

        var secondCharacter = await context.CharacterService.CreateAsync(
            player.Registration.AccountId,
            new CreateCharacterRequest("Concurrency Alt"),
            CancellationToken.None);
        Assert.True(secondCharacter.Succeeded, secondCharacter.Error?.Message);

        var secondCharacterJoin = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(secondCharacter.Value!.Id),
            CancellationToken.None);
        Assert.False(secondCharacterJoin.Succeeded);
        Assert.Equal("account_character_already_active", secondCharacterJoin.Error!.Code);

        var reconnectTicket = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(reconnectTicket.Succeeded, reconnectTicket.Error?.Message);
        Assert.True(reconnectTicket.Value!.IsReconnect);

        var reconnect = await ConsumeLocalTicketAsync(
            context,
            reconnectTicket.Value);
        Assert.True(reconnect.Succeeded, reconnect.Error?.Message);
        Assert.True(reconnect.Value!.IsReconnect);
        Assert.Equal(firstSession.SimulationSessionId, reconnect.Value.SimulationSessionId);
        Assert.NotEqual(
            firstSession.SimulationSessionToken,
            reconnect.Value.SimulationSessionToken);

        await context.AddShardAsync("local-shard-2");

        var crossShardWhileActive = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            "local-shard-2",
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.False(crossShardWhileActive.Succeeded);
        Assert.Equal("character_already_active", crossShardWhileActive.Error!.Code);

        var staleTokenRelease = await context.SimulationSessionService.ReleaseAsync(
            firstSession.SimulationSessionId,
            LocalWorkerId,
            Release(firstSession.SimulationSessionToken),
            CancellationToken.None);
        Assert.False(staleTokenRelease.Succeeded);
        Assert.Equal(1, await CountActiveSimulationSessionsAsync(context));

        var release = await context.SimulationSessionService.ReleaseAsync(
            reconnect.Value.SimulationSessionId,
            LocalWorkerId,
            Release(reconnect.Value.SimulationSessionToken),
            CancellationToken.None);
        Assert.True(release.Succeeded, release.Error?.Message);

        var crossShardAfterRelease = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            "local-shard-2",
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(crossShardAfterRelease.Succeeded, crossShardAfterRelease.Error?.Message);
        Assert.Equal("worker-local-shard-2", crossShardAfterRelease.Value!.Endpoint.WorkerId);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task ConcurrentMigrationInitializationAppliesEachMigrationOnce()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            initializeDatabase: false);

        await Task.WhenAll(
            context.InitializeDatabaseAsync(),
            context.InitializeDatabaseAsync());
        var catalog = await ItemCatalogRuntimeLoader.LoadAsync(
            context.CatalogSource.RuntimeCatalogPath,
            CancellationToken.None);

        Assert.Equal(12, await CountFoundationTablesAsync(context));
        Assert.Equal(ExpectedMigrationCount(context), await CountAppliedMigrationsAsync(context));
        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                "select count(*) from item_catalog_revisions where is_current;"));
        Assert.Equal(
            catalog.Definitions.Length,
            await context.ExecuteScalarIntAsync("select count(*) from item_definitions;"));
        Assert.Equal(
            catalog.EquipmentSlots.Length,
            await context.ExecuteScalarIntAsync(
                "select count(*) from equipment_slots where is_active;"));
        Assert.Equal(
            5,
            await context.ExecuteScalarIntAsync(
                """
                select count(*)
                from pg_indexes
                where schemaname = 'public'
                  and indexname in (
                      'ux_account_sessions_active_account',
                      'ux_character_simulation_sessions_active_account',
                      'ux_character_simulation_sessions_active_character',
                      'ux_simulation_join_tickets_active_character',
                      'ux_simulation_assignments_active_shard');
                """));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task SecondLoginReplacesPreviousSessionAndSimulationAccess()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();

        var firstJoin = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(firstJoin.Succeeded, firstJoin.Error?.Message);

        var firstSimulationSession = await ConsumeLocalTicketAsync(
            context,
            firstJoin.Value!);
        Assert.True(firstSimulationSession.Succeeded, firstSimulationSession.Error?.Message);

        var secondCharacter = await context.CharacterService.CreateAsync(
            player.Registration.AccountId,
            new Mmorpg.GameService.Characters.CreateCharacterRequest("Second Hero"),
            CancellationToken.None);
        Assert.True(secondCharacter.Succeeded, secondCharacter.Error?.Message);
        var secondCharacterId = secondCharacter.Value!.Id;

        var pendingTicket = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(pendingTicket.Succeeded, pendingTicket.Error?.Message);
        Assert.True(pendingTicket.Value!.IsReconnect);

        var secondLogin = await context.AccountService.LoginAsync(
            new Mmorpg.GameService.Accounts.LoginAccountRequest("integration_player", "TestPass123!"),
            CancellationToken.None);
        Assert.True(secondLogin.Succeeded, secondLogin.Error?.Message);

        // The tickets of the replaced session are gone, while its simulation session goes on for
        // the character's body: the heartbeat renews it and names the replacement.
        Assert.Equal(0, await CountActiveTicketsAsync(context));
        Assert.Equal(1, await CountActiveSimulationSessionsAsync(context));

        var replacedHeartbeat = (await HeartbeatAsync(
            context,
            firstSimulationSession.Value!.SimulationSessionId,
            firstSimulationSession.Value.SimulationSessionToken)).Lease;
        Assert.NotNull(replacedHeartbeat);
        Assert.Equal(
            Mmorpg.GameService.Accounts.Contracts.AccountSessionErrorCode.SessionReplaced,
            replacedHeartbeat.AccountSessionEnded);

        var replacementAccount = await context.SessionService.AuthenticateTokenAsync(
            secondLogin.Value!.SessionToken,
            CancellationToken.None);
        Assert.NotNull(replacementAccount);

        var blockedJoin = await context.ShardService.CreateJoinTicketAsync(
            replacementAccount!,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(secondCharacterId),
            CancellationToken.None);
        Assert.Equal("account_character_already_active", blockedJoin.Error!.Code);

        // Once the worker releases the body's session, the new session enters another character.
        var released = await context.SimulationSessionService.ReleaseAsync(
            firstSimulationSession.Value.SimulationSessionId,
            LocalWorkerId,
            Release(firstSimulationSession.Value.SimulationSessionToken),
            CancellationToken.None);
        Assert.True(released.Succeeded, released.Error?.Message);
        var replacementJoin = await context.ShardService.CreateJoinTicketAsync(
            replacementAccount!,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(secondCharacterId),
            CancellationToken.None);
        Assert.True(replacementJoin.Succeeded, replacementJoin.Error?.Message);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task ConcurrentLoginsLeaveExactlyOneActiveAccountSession()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();

        var logins = await Task.WhenAll(
            context.AccountService.LoginAsync(
                new Mmorpg.GameService.Accounts.LoginAccountRequest("integration_player", "TestPass123!"),
                CancellationToken.None),
            context.AccountService.LoginAsync(
                new Mmorpg.GameService.Accounts.LoginAccountRequest("integration_player", "TestPass123!"),
                CancellationToken.None));

        Assert.All(logins, login => Assert.True(login.Succeeded, login.Error?.Message));
        Assert.Null(await context.SessionService.AuthenticateTokenAsync(
            player.Registration.SessionToken,
            CancellationToken.None));

        var authenticatedLoginCount = 0;
        foreach (var login in logins)
        {
            if (await context.SessionService.AuthenticateTokenAsync(
                    login.Value!.SessionToken,
                    CancellationToken.None) is not null)
            {
                authenticatedLoginCount++;
            }
        }

        Assert.Equal(1, authenticatedLoginCount);
        Assert.Equal(1, await CountActiveAccountSessionsAsync(context));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task ReplacementRuntimeWithASlowerClockTakesOverAnOfflineOrSilentRuntime()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);
        var first = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("clock-first-runtime") with
            {
                StartedAt = DateTime.UtcNow.AddMinutes(-2)
            },
            CancellationToken.None);
        Assert.True(first.Succeeded, first.Error?.Message);
        var offline = await context.SimulationWorkerRegistryService.MarkOfflineAsync(
            LocalWorkerId,
            new SimulationWorkerOfflineRequest("clock-first-runtime"),
            CancellationToken.None);
        Assert.True(offline.Succeeded, offline.Error?.Message);

        // The replacement host clock is an hour behind the previous host clock.
        var replacement = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("clock-replacement-runtime") with
            {
                StartedAt = DateTime.UtcNow.AddHours(-1)
            },
            CancellationToken.None);
        Assert.True(replacement.Succeeded, replacement.Error?.Message);
        Assert.Equal("clock-replacement-runtime", replacement.Value!.RuntimeId);

        // A runtime that stops heartbeating can be replaced the same way.
        await context.ExecuteAsync(
            "update simulation_workers set last_heartbeat_at = now() - interval '1 hour';");
        var afterSilence = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("clock-third-runtime") with
            {
                StartedAt = DateTime.UtcNow.AddHours(-2)
            },
            CancellationToken.None);
        Assert.True(afterSilence.Succeeded, afterSilence.Error?.Message);

        var future = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("clock-future-runtime") with
            {
                StartedAt = DateTime.UtcNow.AddHours(1)
            },
            CancellationToken.None);
        Assert.False(future.Succeeded);
        Assert.Equal("invalid_worker_started_at", future.Error!.Code);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task SeedShardRequiresFreshWorkerHeartbeatAndRejectsStaleRuntime()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);

        var beforeHeartbeat = await context.ShardService.ListShardsAsync(CancellationToken.None);
        var offlineShard = Assert.Single(beforeHeartbeat.Value!);
        Assert.False(offlineShard.IsOnline);
        Assert.Equal(0, offlineShard.Capacity);

        var firstStartedAt = DateTime.UtcNow.AddMinutes(-2);
        var heartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(
                runtimeId: "first-runtime",
                host: "worker.test.local",
                udpPort: 28015) with
            {
                StartedAt = firstStartedAt
            },
            CancellationToken.None);
        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);
        Assert.Equal(LocalShardId, heartbeat.Value!.ShardId);
        Assert.Equal("development-world-1", heartbeat.Value.WorldId);
        Assert.Equal("worker.test.local", heartbeat.Value.Host);
        Assert.Equal(28015, heartbeat.Value.UdpPort);

        var afterHeartbeat = await context.ShardService.ListShardsAsync(CancellationToken.None);
        var onlineShard = Assert.Single(afterHeartbeat.Value!);
        Assert.True(onlineShard.IsOnline);
        Assert.Equal(100, onlineShard.Capacity);

        await context.ExecuteAsync(
            "update simulation_workers set last_heartbeat_at = now() - interval '1 hour';");
        var afterTimeout = await context.ShardService.ListShardsAsync(CancellationToken.None);
        Assert.False(Assert.Single(afterTimeout.Value!).IsOnline);

        var replacementHeartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("replacement-runtime") with
            {
                StartedAt = firstStartedAt.AddMinutes(1)
            },
            CancellationToken.None);
        Assert.True(replacementHeartbeat.Succeeded, replacementHeartbeat.Error?.Message);

        var staleHeartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("first-runtime") with
            {
                StartedAt = firstStartedAt
            },
            CancellationToken.None);
        Assert.False(staleHeartbeat.Succeeded);
        Assert.Equal("worker_runtime_changed", staleHeartbeat.Error!.Code);

        var staleOffline = await context.SimulationWorkerRegistryService.MarkOfflineAsync(
            LocalWorkerId,
            new SimulationWorkerOfflineRequest("first-runtime"),
            CancellationToken.None);
        Assert.False(staleOffline.Succeeded);
        Assert.Equal("worker_runtime_changed", staleOffline.Error!.Code);

        var offline = await context.SimulationWorkerRegistryService.MarkOfflineAsync(
            LocalWorkerId,
            new SimulationWorkerOfflineRequest("replacement-runtime"),
            CancellationToken.None);
        Assert.True(offline.Succeeded, offline.Error?.Message);

        var afterOffline = await context.ShardService.ListShardsAsync(CancellationToken.None);
        Assert.False(Assert.Single(afterOffline.Value!).IsOnline);
        Assert.Equal(
            0,
            await context.ExecuteScalarIntAsync(
                "select count(*) from simulation_assignments where released_at is null;"));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task WorkerHeartbeatRejectsUnknownWorldWithoutChangingTheShardBinding()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);

        var heartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest() with
            {
                WorldId = "unknown-world"
            },
            CancellationToken.None);

        Assert.False(heartbeat.Succeeded);
        Assert.Equal("simulation_world_not_found", heartbeat.Error!.Code);
        Assert.Equal(
            "development-world-1",
            await context.ExecuteScalarStringAsync(
                "select world_id from shards where id = 'local-shard-1';"));
        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                """
                select count(*)
                from simulation_workers
                where id = 'local-simulation-worker-1'
                  and not is_online
                  and runtime_id is null;
                """));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task FirstWorkerHeartbeatBindsAnUnboundShardToItsConfiguredWorld()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);
        await context.ExecuteAsync(
            """
            insert into shards (id, display_name, fleet_id, rule_set)
            values ('unbound-shard', 'Unbound Shard', 'local-fleet', 'mvp-open-risk');
            """);
        var beforeHeartbeat = await context.ShardService.ListShardsAsync(CancellationToken.None);
        Assert.DoesNotContain(beforeHeartbeat.Value!, shard => shard.Id == "unbound-shard");

        var heartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            "unbound-worker",
            PostgresIntegrationTestContext.CreateHeartbeatRequest(
                runtimeId: "unbound-runtime",
                workerShardId: "unbound-shard") with
            {
                WorldId = "development-world-2"
            },
            CancellationToken.None);

        Assert.True(heartbeat.Succeeded, heartbeat.Error?.Message);
        Assert.Equal("development-world-2", heartbeat.Value!.WorldId);
        Assert.Equal(
            "development-world-2",
            await context.ExecuteScalarStringAsync(
                "select world_id from shards where id = 'unbound-shard';"));
        var afterHeartbeat = await context.ShardService.ListShardsAsync(CancellationToken.None);
        Assert.Contains(
            afterHeartbeat.Value!,
            shard => shard.Id == "unbound-shard"
                && shard.WorldId == "development-world-2");

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task ShardWorldRebindRequiresOfflineRuntimeAndThenFencesTheReplacementWorld()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var activePlayer = await context.RegisterPlayerAsync(
            "active-rebind@example.com",
            "active_rebind_player",
            "Active Rebind Hero");
        var activeJoin = await context.ShardService.CreateJoinTicketAsync(
            activePlayer.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(activePlayer.Character.Id),
            CancellationToken.None);
        Assert.True(activeJoin.Succeeded, activeJoin.Error?.Message);
        var consumed = await ConsumeLocalTicketAsync(context, activeJoin.Value!);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);

        var pendingPlayer = await context.RegisterPlayerAsync(
            "pending-rebind@example.com",
            "pending_rebind_player",
            "Pending Rebind Hero");
        var pendingJoin = await context.ShardService.CreateJoinTicketAsync(
            pendingPlayer.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(pendingPlayer.Character.Id),
            CancellationToken.None);
        Assert.True(pendingJoin.Succeeded, pendingJoin.Error?.Message);
        var blocked = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("replacement-runtime") with
            {
                WorldId = "development-world-2"
            },
            CancellationToken.None);

        Assert.False(blocked.Succeeded);
        Assert.Equal("shard_assignment_conflict", blocked.Error!.Code);

        var offline = await context.SimulationWorkerRegistryService.MarkOfflineAsync(
            LocalWorkerId,
            new SimulationWorkerOfflineRequest(LocalRuntimeId),
            CancellationToken.None);
        Assert.True(offline.Succeeded, offline.Error?.Message);

        var replacementHeartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("replacement-runtime") with
            {
                WorldId = "development-world-2"
            },
            CancellationToken.None);
        Assert.True(replacementHeartbeat.Succeeded, replacementHeartbeat.Error?.Message);
        Assert.Equal("development-world-2", replacementHeartbeat.Value!.WorldId);

        var shards = await context.ShardService.ListShardsAsync(CancellationToken.None);
        Assert.Equal("development-world-2", Assert.Single(shards.Value!).WorldId);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task ShardWorldRebindRejectsOpenDurableCorpseAfterWorkerStops()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);
        await context.ExecuteAsync(
            """
            insert into corpses (
                id,
                source_type,
                source_npc_definition_id,
                shard_id,
                position_x,
                position_y,
                position_z,
                rotation_x,
                rotation_y,
                rotation_z,
                rotation_w,
                persistence_mode,
                presentation_key,
                expires_at,
                expiry_operation_id)
            values (
                '10000000-0000-0000-0000-000000000001',
                'persistent_npc',
                'npc.rebind_guard',
                'local-shard-1',
                0,
                0,
                0,
                0,
                0,
                0,
                1,
                'durable',
                'corpse.rebind_guard',
                now() + interval '5 minutes',
                '20000000-0000-0000-0000-000000000001');
            """);
        var blocked = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("replacement-runtime") with
            {
                WorldId = "development-world-2"
            },
            CancellationToken.None);

        Assert.False(blocked.Succeeded);
        Assert.Equal("shard_world_rebind_blocked", blocked.Error!.Code);
        Assert.Contains("1 open durable corpses", blocked.Error.Message);
        var shards = await context.ShardService.ListShardsAsync(CancellationToken.None);
        Assert.Equal("development-world-1", Assert.Single(shards.Value!).WorldId);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task ShardAssignmentFencesHealthyWorkerAndAllowsTimedOutWorkerFailover()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);

        var firstHeartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            "simulation-worker-a",
            PostgresIntegrationTestContext.CreateHeartbeatRequest("runtime-a"),
            CancellationToken.None);
        Assert.True(firstHeartbeat.Succeeded, firstHeartbeat.Error?.Message);

        var conflictingHeartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            "simulation-worker-b",
            PostgresIntegrationTestContext.CreateHeartbeatRequest("runtime-b"),
            CancellationToken.None);
        Assert.False(conflictingHeartbeat.Succeeded);
        Assert.Equal("shard_assignment_conflict", conflictingHeartbeat.Error!.Code);

        await context.ExecuteAsync(
            "update simulation_workers set last_heartbeat_at = now() - interval '1 hour' where id = 'simulation-worker-a';");

        var failoverHeartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            "simulation-worker-b",
            PostgresIntegrationTestContext.CreateHeartbeatRequest("runtime-b"),
            CancellationToken.None);
        Assert.True(failoverHeartbeat.Succeeded, failoverHeartbeat.Error?.Message);
        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                "select count(*) from simulation_assignments where worker_id = 'simulation-worker-b' and released_at is null;"));
        Assert.Equal(
            0,
            await context.ExecuteScalarIntAsync(
                "select count(*) from simulation_assignments where worker_id = 'simulation-worker-a' and released_at is null;"));
        Assert.Equal(
            0,
            await context.ExecuteScalarIntAsync(
                "select count(*) from simulation_workers where id = 'simulation-worker-a' and is_online;"));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task NewWorkerRuntimeReleasesOldAccessWhenWorkerMovesToAnotherShard()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(
            heartbeatSeedShard: false);

        var firstStartedAt = DateTime.UtcNow.AddMinutes(-2);
        var firstHeartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest("first-runtime") with
            {
                StartedAt = firstStartedAt
            },
            CancellationToken.None);
        Assert.True(firstHeartbeat.Succeeded, firstHeartbeat.Error?.Message);

        var player = await context.RegisterPlayerAsync();
        var firstJoin = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(firstJoin.Succeeded, firstJoin.Error?.Message);

        var firstSession = await context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(
                firstJoin.Value!,
                LocalWorkerId,
                "first-runtime",
                LocalShardId),
            CancellationToken.None);
        Assert.True(firstSession.Succeeded, firstSession.Error?.Message);

        var reconnectTicket = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(reconnectTicket.Succeeded, reconnectTicket.Error?.Message);
        Assert.True(reconnectTicket.Value!.IsReconnect);

        await context.ExecuteAsync(
            """
            insert into shards (id, display_name, world_id, fleet_id, rule_set)
            values ('secondary-shard', 'Secondary Shard', 'development-world-1', 'local-fleet', 'mvp-open-risk');
            """);

        var replacementHeartbeat = await context.SimulationWorkerRegistryService.HeartbeatAsync(
            LocalWorkerId,
            PostgresIntegrationTestContext.CreateHeartbeatRequest(
                runtimeId: "replacement-runtime",
                workerShardId: "secondary-shard") with
            {
                StartedAt = firstStartedAt.AddMinutes(1)
            },
            CancellationToken.None);
        Assert.True(replacementHeartbeat.Succeeded, replacementHeartbeat.Error?.Message);

        Assert.Equal(0, await CountActiveTicketsAsync(context));
        Assert.Equal(0, await CountActiveSimulationSessionsAsync(context));
        Assert.Equal(
            0,
            await context.ExecuteScalarIntAsync(
                "select count(*) from simulation_assignments where shard_id = 'local-shard-1' and released_at is null;"));
        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                "select count(*) from simulation_assignments where worker_id = 'local-simulation-worker-1' and shard_id = 'secondary-shard' and released_at is null;"));

        await EconomyAudit.AssertCleanAsync(context);
    }

    private static Task<ServiceResult<ConsumedSimulationJoinTicketResponse>> ConsumeLocalTicketAsync(
        PostgresIntegrationTestContext context,
        JoinShardResponse ticket)
    {
        return context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(ticket, LocalWorkerId, LocalRuntimeId, LocalShardId),
            CancellationToken.None);
    }

    // The session's answer in a session heartbeat of the local worker runtime.
    private static Task<SimulationSessionHeartbeatResult> HeartbeatAsync(
        PostgresIntegrationTestContext context,
        Guid simulationSessionId,
        string sessionToken)
    {
        return context.HeartbeatSessionAsync(simulationSessionId, sessionToken, LocalWorkerId, LocalRuntimeId);
    }

    private static SimulationSessionReleaseRequest Release(string token)
    {
        return new SimulationSessionReleaseRequest(LocalRuntimeId, token);
    }

    private static Task<int> CountFoundationTablesAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync(
            """
            select count(*)
            from information_schema.tables
            where table_schema = 'public'
              and table_name in (
                  'accounts',
                  'account_sessions',
                  'characters',
                  'world_definitions',
                  'fleets',
                  'simulation_nodes',
                  'shards',
                  'simulation_workers',
                  'simulation_assignments',
                  'simulation_join_tickets',
                  'character_simulation_sessions',
                  'schema_migrations');
            """);
    }

    private static Task<int> CountAppliedMigrationsAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync("select count(*) from schema_migrations;");
    }

    // Every migration of the composed schema is applied exactly once.
    private static int ExpectedMigrationCount(PostgresIntegrationTestContext context)
    {
        return context.Services.GetRequiredService<GameServiceSchema>().Migrations.Count;
    }

    private static Task<int> CountActiveTicketsAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync(
            "select count(*) from simulation_join_tickets where consumed_at is null;");
    }

    private static Task<int> CountActiveAccountSessionsAsync(
        PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync(
            "select count(*) from account_sessions where revoked_at is null;");
    }

    private static Task<int> CountActiveSimulationSessionsAsync(
        PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarIntAsync(
            "select count(*) from character_simulation_sessions where released_at is null;");
    }
}
