using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Items.Tests;

public sealed class ItemApiIntegrationTests
{
    private const string LocalWorkerId = "local-simulation-worker-1";
    private const string LocalRuntimeId = "integration-worker-runtime";
    private const string LocalShardId = "local-shard-1";

    [PostgresIntegrationFact]
    public async Task CharacterReadsAreAuthenticatedOwnerScopedAndNeverCacheable()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var owner = await context.RegisterPlayerAsync();
        var other = await context.RegisterPlayerAsync(
            "other-api@example.com",
            "other_api_player",
            "Other API Hero");
        await using var host = await ItemApiTestHost.StartAsync(context);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            owner.Registration.SessionToken);

        foreach (var path in new[]
                 {
                     $"/api/characters/{owner.Character.Id}/item-state",
                     $"/api/characters/{owner.Character.Id}/bank",
                     $"/api/characters/{owner.Character.Id}/recovery"
                 })
        {
            using var response = await host.Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Contains("no-cache", response.Headers.Pragma.Select(value => value.Name));
        }

        using (var itemStateResponse = await host.Client.GetAsync(
                   $"/api/characters/{owner.Character.Id}/item-state"))
        {
            // The Secure Container is gone from the snapshot and the API.
            using var itemState = JsonDocument.Parse(
                await itemStateResponse.Content.ReadAsStringAsync());
            Assert.True(itemState.RootElement.TryGetProperty("permanentInventory", out _));
            Assert.False(itemState.RootElement.TryGetProperty("secureContainer", out _));
            using var removedRoute = await host.Client.PostAsJsonAsync(
                "/api/items/secure-container-tier",
                new { operationId = Guid.NewGuid() });
            Assert.Equal(HttpStatusCode.NotFound, removedRoute.StatusCode);
        }

        // The item catalog is served as a file by the Content module; the old route is gone.
        using (var removedCatalog = await host.Client.GetAsync("/api/item-catalog"))
        {
            Assert.Equal(HttpStatusCode.NotFound, removedCatalog.StatusCode);
        }

        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            other.Registration.SessionToken);
        using var forbiddenRead = await host.Client.GetAsync(
            $"/api/characters/{owner.Character.Id}/bank");
        Assert.Equal(HttpStatusCode.NotFound, forbiddenRead.StatusCode);
        Assert.Equal("character_bank_not_found", await ReadProblemCodeAsync(forbiddenRead));

        host.Client.DefaultRequestHeaders.Authorization = null;
        using var unauthenticated = await host.Client.GetAsync(
            $"/api/characters/{owner.Character.Id}/item-state");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal("invalid_session_token", await ReadProblemCodeAsync(unauthenticated));

        await EconomyAudit.AssertCleanAsync(context);
    }

    // The client knew the character's items from before it moved away, and from before it came back.
    [PostgresIntegrationFact]
    public async Task RequestsFromBeforeAMoveChangeNothing()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var other = await context.RegisterPlayerAsync("moved-api@example.com", "moved_api_player", "Moved Api Hero");
        var characterId = player.Character.Id;
        var state = await LoadStateAsync(context, characterId);
        var potion = await new ItemScenarioWorld(context).GrantAsync(
            characterId, "fixture.potion", 1, state.PermanentInventoryContainerId, 0);
        state = await LoadStateAsync(context, characterId);
        var path = $"/api/characters/{characterId}/item-operations/relocate";
        await using var host = await ItemApiTestHost.StartAsync(context);

        var moves = context.Services.GetRequiredService<IGroupMoves>();
        var sealing = await moves.SealAsync(
            new SealOrder(Guid.NewGuid(), characterId, 1, "group-2"), CancellationToken.None);
        Assert.Null(sealing.Refusal);
        Assert.Equal((HttpStatusCode.Conflict, "character_moved"), await RelocateAsync(player));
        foreach (var read in new[] { "item-state", "bank", "recovery" })
        {
            Assert.Equal((HttpStatusCode.Conflict, "character_moved"), await ReadAsync(player, read));
            Assert.Equal(HttpStatusCode.NotFound, (await ReadAsync(other, read)).Status);
        }

        // Whose character it was is nobody else's business.
        Assert.Equal((HttpStatusCode.NotFound, "item_not_owned"), await RelocateAsync(other));

        var arrival = await moves.UnpackAsync(
            new CharacterArrival(
                Guid.NewGuid(), characterId, player.Registration.AccountId, player.Character.Name,
                player.Character.Name.ToUpperInvariant(), 3, sealing.Package!),
            CancellationToken.None);
        Assert.Null(arrival.Refusal);
        Assert.Equal((HttpStatusCode.Conflict, "item_state_conflict"), await RelocateAsync(player));
        Assert.Equal(HttpStatusCode.OK, (await ReadAsync(player, "bank")).Status);
        Assert.Equal(0, await context.ExecuteScalarIntAsync($"select container_slot_index from item_instances where id = '{potion}';"));

        async Task<(HttpStatusCode Status, string? Code)> RelocateAsync(IntegrationPlayer sender)
        {
            Authorize(sender);
            using var response = await host.Client.PostAsJsonAsync(path, new RelocateAccountItemRequest(
                Guid.NewGuid(), state.Revision, potion, 1, state.PermanentInventoryContainerId, 1));
            return (response.StatusCode, response.IsSuccessStatusCode ? null : await ReadProblemCodeAsync(response));
        }

        async Task<(HttpStatusCode Status, string? Code)> ReadAsync(IntegrationPlayer sender, string what)
        {
            Authorize(sender);
            using var response = await host.Client.GetAsync($"/api/characters/{characterId}/{what}");
            return (response.StatusCode, response.IsSuccessStatusCode ? null : await ReadProblemCodeAsync(response));
        }

        void Authorize(IntegrationPlayer sender)
        {
            host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", sender.Registration.SessionToken);
        }
    }

    [PostgresIntegrationFact]
    public async Task OfflineMutationSucceedsAndActiveSimulationSessionReturnsStableConflict()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var state = await LoadStateAsync(context, player.Character.Id);
        var grant = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<GrantItemCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForAccount(player.Registration.AccountId),
                new GrantItemCommand(
                    player.Character.Id,
                    state.Revision,
                    "fixture.potion",
                    1,
                    state.PermanentInventoryContainerId,
                    0)),
            CancellationToken.None);
        Assert.True(grant.Succeeded, grant.Error?.Message);
        var item = Assert.Single(grant.ItemRevisions);
        var character = Assert.Single(grant.CharacterRevisions);

        await using var host = await ItemApiTestHost.StartAsync(context);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            player.Registration.SessionToken);
        using var moved = await host.Client.PostAsJsonAsync(
            $"/api/characters/{player.Character.Id}/item-operations/relocate",
            new RelocateAccountItemRequest(
                Guid.NewGuid(),
                character.Revision,
                item.ItemInstanceId,
                item.Revision,
                state.PermanentInventoryContainerId,
                1));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.True(moved.Headers.CacheControl?.NoStore);
        var moveResult = await moved.Content.ReadFromJsonAsync<ItemTransactionResult>();
        Assert.NotNull(moveResult);
        item = Assert.Single(moveResult.ItemRevisions);
        character = Assert.Single(moveResult.CharacterRevisions);

        var join = await context.PlayService.JoinAsync(
            player.Account,
            LocalShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(join.Succeeded, join.Error?.Message);
        var consumed = await context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(
                join.Value!,
                LocalWorkerId,
                LocalRuntimeId,
                LocalShardId),
            CancellationToken.None);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);

        using var blocked = await host.Client.PostAsJsonAsync(
            $"/api/characters/{player.Character.Id}/item-operations/relocate",
            new RelocateAccountItemRequest(
                Guid.NewGuid(),
                character.Revision,
                item.ItemInstanceId,
                item.Revision,
                state.PermanentInventoryContainerId,
                0));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal(
            ItemTransactionErrorCodes.OfflineAccessRequired,
            await ReadProblemCodeAsync(blocked));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task StackAndDestroyRoutesReturnStableValidationProblems()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        await using var host = await ItemApiTestHost.StartAsync(context);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            player.Registration.SessionToken);

        var requests = new (string Path, object Body)[]
        {
            (
                $"/api/characters/{player.Character.Id}/item-operations/split",
                new SplitAccountItemStackRequest(
                    Guid.Empty,
                    0,
                    Guid.NewGuid(),
                    0,
                    1,
                    Guid.NewGuid(),
                    null)),
            (
                $"/api/characters/{player.Character.Id}/item-operations/merge",
                new MergeAccountItemStacksRequest(
                    Guid.Empty,
                    0,
                    Guid.NewGuid(),
                    0,
                    Guid.NewGuid(),
                    0)),
            (
                $"/api/characters/{player.Character.Id}/item-operations/destroy",
                new DestroyAccountItemRequest(
                    Guid.Empty,
                    0,
                    Guid.NewGuid(),
                    0))
        };
        foreach (var request in requests)
        {
            using var response = await host.Client.PostAsJsonAsync(request.Path, request.Body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal(ItemApiErrorCodes.OperationIdRequired, await ReadProblemCodeAsync(response));
        }

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task OfflineRoutesCannotReachBankOrRecoveryStorage()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var state = await LoadStateAsync(context, player.Character.Id);
        var grant = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<GrantItemCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForAccount(player.Registration.AccountId),
                new GrantItemCommand(
                    player.Character.Id,
                    state.Revision,
                    "fixture.potion",
                    1,
                    state.PermanentInventoryContainerId,
                    0)),
            CancellationToken.None);
        Assert.True(grant.Succeeded, grant.Error?.Message);
        var item = Assert.Single(grant.ItemRevisions);
        var character = Assert.Single(grant.CharacterRevisions);

        await using var host = await ItemApiTestHost.StartAsync(context);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            player.Registration.SessionToken);
        using var deposit = await host.Client.PostAsJsonAsync(
            $"/api/characters/{player.Character.Id}/item-operations/relocate",
            new RelocateAccountItemRequest(
                Guid.NewGuid(),
                character.Revision,
                item.ItemInstanceId,
                item.Revision,
                state.RecoveryStorageContainerId,
                null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, deposit.StatusCode);
        Assert.Equal(
            ItemTransactionErrorCodes.RecoveryAccessRequired,
            await ReadProblemCodeAsync(deposit));

        // The bank is a city service, so an offline route cannot move items into it.
        using var bankDeposit = await host.Client.PostAsJsonAsync(
            $"/api/characters/{player.Character.Id}/item-operations/relocate",
            new RelocateAccountItemRequest(
                Guid.NewGuid(),
                character.Revision,
                item.ItemInstanceId,
                item.Revision,
                state.BankContainerId,
                null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bankDeposit.StatusCode);
        Assert.Equal(
            ItemTransactionErrorCodes.BankAccessRequired,
            await ReadProblemCodeAsync(bankDeposit));

        var delivery = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<AddRecoveryDeliveryCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForSystem(),
                new AddRecoveryDeliveryCommand(
                    player.Character.Id,
                    character.Revision,
                    "phase6_test",
                    Guid.NewGuid().ToString("N"),
                    DateTime.UtcNow,
                    null,
                    [new ItemRevisionExpectation(item.ItemInstanceId, item.Revision)])),
            CancellationToken.None);
        Assert.True(delivery.Succeeded, delivery.Error?.Message);
        var deliveryId = Assert.Single(delivery.RecoveryDeliveryIds);
        item = Assert.Single(delivery.ItemRevisions);
        character = Assert.Single(delivery.CharacterRevisions);

        // Recovery is claimed in the world at a city service; the offline route is gone.
        using var offlineClaim = await host.Client.PostAsJsonAsync(
            $"/api/characters/{player.Character.Id}/recovery/{deliveryId}/claim",
            new { operationId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, offlineClaim.StatusCode);
        var offlineKernelClaim = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<ClaimRecoveryDeliveryCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForOfflineAccount(player.Registration.AccountId),
                new ClaimRecoveryDeliveryCommand(
                    player.Character.Id,
                    character.Revision,
                    deliveryId,
                    0,
                    state.PermanentInventoryContainerId,
                    [new ItemRevisionExpectation(item.ItemInstanceId, item.Revision)])),
            CancellationToken.None);
        Assert.False(offlineKernelClaim.Succeeded);
        Assert.Equal(
            ItemTransactionErrorCodes.RecoveryAccessRequired,
            offlineKernelClaim.Error!.Code);

        var claimResult = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<ClaimRecoveryDeliveryCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForSystem(),
                new ClaimRecoveryDeliveryCommand(
                    player.Character.Id,
                    character.Revision,
                    deliveryId,
                    0,
                    state.BankContainerId,
                    [new ItemRevisionExpectation(item.ItemInstanceId, item.Revision)])),
            CancellationToken.None);
        Assert.True(claimResult.Succeeded, claimResult.Error?.Message);

        await using var connection = await context.DataSource.OpenConnectionAsync();
        Assert.Equal(
            state.BankContainerId,
            await connection.QuerySingleAsync<Guid>(
                "select container_id from item_instances where id = @ItemInstanceId;",
                new { item.ItemInstanceId }));

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task RecoveryClaimRollsBackWhenDestinationWouldExceedHardCap()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        var state = await LoadStateAsync(context, player.Character.Id);
        var heavy = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<GrantItemCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForAccount(player.Registration.AccountId),
                new GrantItemCommand(
                    player.Character.Id,
                    state.Revision,
                    "fixture.ore",
                    46,
                    state.PermanentInventoryContainerId,
                    0)),
            CancellationToken.None);
        Assert.True(heavy.Succeeded, heavy.Error?.Message);
        var character = Assert.Single(heavy.CharacterRevisions);
        Assert.Equal(276, character.CarriedWeight);

        var recoverable = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<GrantItemCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForSystem(),
                new GrantItemCommand(
                    player.Character.Id,
                    character.Revision,
                    "fixture.potion",
                    3,
                    state.BankContainerId,
                    0)),
            CancellationToken.None);
        Assert.True(recoverable.Succeeded, recoverable.Error?.Message);
        var item = Assert.Single(recoverable.ItemRevisions);
        character = Assert.Single(recoverable.CharacterRevisions);
        Assert.Equal(276, character.CarriedWeight);

        var delivery = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<AddRecoveryDeliveryCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForSystem(),
                new AddRecoveryDeliveryCommand(
                    player.Character.Id,
                    character.Revision,
                    "phase6_hard_cap",
                    Guid.NewGuid().ToString("N"),
                    DateTime.UtcNow,
                    null,
                    [new ItemRevisionExpectation(item.ItemInstanceId, item.Revision)])),
            CancellationToken.None);
        Assert.True(delivery.Succeeded, delivery.Error?.Message);
        var deliveryId = Assert.Single(delivery.RecoveryDeliveryIds);
        item = Assert.Single(delivery.ItemRevisions);
        character = Assert.Single(delivery.CharacterRevisions);

        var claim = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<ClaimRecoveryDeliveryCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForSystem(),
                new ClaimRecoveryDeliveryCommand(
                    player.Character.Id,
                    character.Revision,
                    deliveryId,
                    0,
                    state.PermanentInventoryContainerId,
                    [new ItemRevisionExpectation(item.ItemInstanceId, item.Revision)])),
            CancellationToken.None);
        Assert.False(claim.Succeeded);
        Assert.Equal(ItemTransactionErrorCodes.CarryWeightLimitExceeded, claim.Error!.Code);

        await using var connection = await context.DataSource.OpenConnectionAsync();
        Assert.Equal(
            state.RecoveryStorageContainerId,
            await connection.QuerySingleAsync<Guid>(
                "select container_id from item_instances where id = @ItemInstanceId;",
                new { item.ItemInstanceId }));
        Assert.Null(await connection.QuerySingleAsync<DateTime?>(
            "select claimed_at from recovery_deliveries where id = @DeliveryId;",
            new { DeliveryId = deliveryId }));

        await EconomyAudit.AssertCleanAsync(context);
    }

    private static async Task<string> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("code").GetString()
            ?? throw new InvalidOperationException("Problem Details has no code.");
    }

    private static async Task<CharacterStateRow> LoadStateAsync(
        PostgresIntegrationTestContext context,
        Guid characterId)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        return await connection.QuerySingleAsync<CharacterStateRow>(
            """
            select
                revision as "Revision",
                permanent_inventory_container_id as "PermanentInventoryContainerId",
                bank_container_id as "BankContainerId",
                recovery_storage_container_id as "RecoveryStorageContainerId"
            from character_item_states
            where character_id = @CharacterId;
            """,
            new { CharacterId = characterId });
    }

    private sealed class CharacterStateRow
    {
        public long Revision { get; set; }

        public Guid PermanentInventoryContainerId { get; set; }

        public Guid BankContainerId { get; set; }

        public Guid RecoveryStorageContainerId { get; set; }
    }
}
