using System.Text.Json;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Items.Tests;

// The worker's consume_carried_item operation, the use of a consumable: it spends one carried
// item of a definition from the first carried stack, the permanent inventory before the equipped
// Bag and each by slot, and never touches the Bank or the equipment.
public sealed class CarriedItemConsumptionIntegrationTests
{
    private const string WorkerId = "local-simulation-worker-1";
    private const string RuntimeId = "integration-worker-runtime";
    private const string ShardId = "local-shard-1";
    private const string Potion = "fixture.potion";

    [PostgresIntegrationFact]
    public async Task AUseSpendsOneFromTheFirstStackDeletesAnEmptiedStackAndLightensTheLoad()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync(
            "carried-use@example.com",
            "carried_use_player",
            "Carried Use Hero");
        var snapshot = await GetSnapshotAsync(context, player);
        await GrantAsync(context, player, snapshot, Potion, 3, snapshot.PermanentInventory.ContainerId, 2);
        snapshot = await GetSnapshotAsync(context, player);
        await GrantAsync(context, player, snapshot, Potion, 2, snapshot.PermanentInventory.ContainerId, 0);
        snapshot = await GetSnapshotAsync(context, player);
        Assert.Equal(10, snapshot.CarriedWeight);
        var session = await JoinAsync(context, player);

        var first = await UseAsync(context, session, snapshot.ItemStateRevision, Potion);

        Assert.True(first.Succeeded, first.Error?.Message);
        Assert.Equal(ItemOperationKinds.ConsumeCarriedItem, first.Value!.OperationKind);
        var carry = Assert.Single(first.Value.CharacterRevisions);
        Assert.Equal(snapshot.ItemStateRevision + 1, carry.Revision);
        Assert.Equal(8, carry.CarriedWeight);
        snapshot = await GetSnapshotAsync(context, player);
        Assert.Equal(1, Slot(snapshot, 0)!.Quantity);
        Assert.Equal(3, Slot(snapshot, 2)!.Quantity);

        var second = await UseAsync(context, session, snapshot.ItemStateRevision, Potion);

        Assert.True(second.Succeeded, second.Error?.Message);
        Assert.Empty(second.Value!.ItemRevisions);
        snapshot = await GetSnapshotAsync(context, player);
        Assert.Null(Slot(snapshot, 0));
        Assert.Equal(3, Slot(snapshot, 2)!.Quantity);
        Assert.Equal(6, snapshot.CarriedWeight);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task AUseTakesThePermanentInventoryBeforeTheEquippedBag()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync(
            "carried-use-bag@example.com",
            "carried_use_bag_player",
            "Carried Use Bag Hero");
        var snapshot = await GetSnapshotAsync(context, player);
        var bagGrant = await GrantAsync(context, player, snapshot, "fixture.pack", 1, snapshot.PermanentInventory.ContainerId, 1);
        var bag = Assert.Single(bagGrant.ItemRevisions);
        snapshot = await GetSnapshotAsync(context, player);
        var equipBag = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<EquipItemCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForOfflineAccount(player.Registration.AccountId),
                new EquipItemCommand(
                    player.Character.Id,
                    snapshot.ItemStateRevision,
                    bag.ItemInstanceId,
                    bag.Revision,
                    "bag")),
            CancellationToken.None);
        Assert.True(equipBag.Succeeded, equipBag.Error?.Message);
        snapshot = await GetSnapshotAsync(context, player);
        await GrantAsync(context, player, snapshot, Potion, 1, snapshot.EquippedBag!.Contents.ContainerId, 4);
        snapshot = await GetSnapshotAsync(context, player);
        await GrantAsync(context, player, snapshot, Potion, 1, snapshot.PermanentInventory.ContainerId, 5);
        snapshot = await GetSnapshotAsync(context, player);
        var session = await JoinAsync(context, player);

        var fromInventory = await UseAsync(context, session, snapshot.ItemStateRevision, Potion);

        Assert.True(fromInventory.Succeeded, fromInventory.Error?.Message);
        snapshot = await GetSnapshotAsync(context, player);
        Assert.Null(Slot(snapshot, 5));
        Assert.NotNull(snapshot.EquippedBag!.Contents.Slots.Single(slot => slot.SlotIndex == 4).Item);

        var fromBag = await UseAsync(context, session, snapshot.ItemStateRevision, Potion);

        Assert.True(fromBag.Succeeded, fromBag.Error?.Message);
        snapshot = await GetSnapshotAsync(context, player);
        Assert.Null(snapshot.EquippedBag!.Contents.Slots.Single(slot => slot.SlotIndex == 4).Item);

        var none = await UseAsync(context, session, snapshot.ItemStateRevision, Potion);

        Assert.False(none.Succeeded);
        Assert.Equal(ItemTransactionErrorCodes.ItemNotCarried, none.Error!.Code);
        Assert.Equal(snapshot.ItemStateRevision, (await GetSnapshotAsync(context, player)).ItemStateRevision);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task AUseIgnoresTheBankAndTheEquipment()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync(
            "carried-use-bank@example.com",
            "carried_use_bank_player",
            "Carried Use Bank Hero");
        var snapshot = await GetSnapshotAsync(context, player);
        await GrantAsync(context, player, snapshot, Potion, 4, snapshot.Bank.ContainerId, 0);
        snapshot = await GetSnapshotAsync(context, player);
        var arrowGrant = await GrantAsync(context, player, snapshot, "fixture.arrow", 20, snapshot.PermanentInventory.ContainerId, 0);
        var arrows = Assert.Single(arrowGrant.ItemRevisions);
        snapshot = await GetSnapshotAsync(context, player);
        var equipArrows = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<EquipItemCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForOfflineAccount(player.Registration.AccountId),
                new EquipItemCommand(
                    player.Character.Id,
                    snapshot.ItemStateRevision,
                    arrows.ItemInstanceId,
                    arrows.Revision,
                    "ammunition")),
            CancellationToken.None);
        Assert.True(equipArrows.Succeeded, equipArrows.Error?.Message);
        snapshot = await GetSnapshotAsync(context, player);
        var session = await JoinAsync(context, player);

        var banked = await UseAsync(context, session, snapshot.ItemStateRevision, Potion);
        var equipped = await UseAsync(context, session, snapshot.ItemStateRevision, "fixture.arrow");

        Assert.False(banked.Succeeded);
        Assert.Equal(ItemTransactionErrorCodes.ItemNotCarried, banked.Error!.Code);
        Assert.False(equipped.Succeeded);
        Assert.Equal(ItemTransactionErrorCodes.ItemNotCarried, equipped.Error!.Code);
        var after = await GetSnapshotAsync(context, player);
        Assert.Equal(snapshot.ItemStateRevision, after.ItemStateRevision);
        Assert.Equal(4, after.Bank.Slots.Single(slot => slot.SlotIndex == 0).Item!.Quantity);
        Assert.Equal(20, after.Equipment.Single(slot => slot.EquipmentSlotId == "ammunition").Item!.Quantity);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task AReplayedUseSpendsOnceAndAStaleRevisionSpendsNothing()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync(
            "carried-use-replay@example.com",
            "carried_use_replay_player",
            "Carried Use Replay Hero");
        var snapshot = await GetSnapshotAsync(context, player);
        await GrantAsync(context, player, snapshot, Potion, 5, snapshot.PermanentInventory.ContainerId, 0);
        snapshot = await GetSnapshotAsync(context, player);
        var session = await JoinAsync(context, player);
        var operationId = Guid.NewGuid();

        var first = await UseAsync(context, session, snapshot.ItemStateRevision, Potion, operationId);
        var replay = await UseAsync(context, session, snapshot.ItemStateRevision, Potion, operationId);

        Assert.True(first.Succeeded, first.Error?.Message);
        Assert.True(replay.Succeeded, replay.Error?.Message);
        Assert.Equal(first.Value!.ItemRevisions.ToArray(), replay.Value!.ItemRevisions.ToArray());
        Assert.Equal(first.Value.CharacterRevisions.ToArray(), replay.Value.CharacterRevisions.ToArray());
        Assert.Equal(4, Slot(await GetSnapshotAsync(context, player), 0)!.Quantity);
        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from item_operations where operation_id = '{operationId}';"));

        var stale = await UseAsync(context, session, snapshot.ItemStateRevision, Potion);

        Assert.False(stale.Succeeded);
        Assert.Equal(ItemTransactionErrorCodes.ItemStateConflict, stale.Error!.Code);
        Assert.Equal(4, Slot(await GetSnapshotAsync(context, player), 0)!.Quantity);

        await EconomyAudit.AssertCleanAsync(context);
    }

    [PostgresIntegrationFact]
    public async Task AUseNeedsAValidDefinitionId()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync(
            "carried-use-invalid@example.com",
            "carried_use_invalid_player",
            "Carried Use Invalid Hero");
        var snapshot = await GetSnapshotAsync(context, player);
        var session = await JoinAsync(context, player);

        var missing = await UseAsync(context, session, snapshot.ItemStateRevision, null);
        var invalid = await UseAsync(context, session, snapshot.ItemStateRevision, "Not An Id");

        Assert.Equal(ItemApiErrorCodes.SimulationOperationInvalid, missing.Error!.Code);
        Assert.Equal(ItemApiErrorCodes.SimulationOperationInvalid, invalid.Error!.Code);
    }

    private static Task<ServiceResult<SimulationItemOperationResponse>> UseAsync(
        PostgresIntegrationTestContext context,
        ConsumedSimulationJoinTicketResponse session,
        long expectedCharacterRevision,
        string? definitionId,
        Guid? operationId = null)
    {
        var fields = definitionId is null
            ? new Dictionary<string, JsonElement>()
            : new Dictionary<string, JsonElement> { ["definitionId"] = JsonSerializer.SerializeToElement(definitionId) };
        return context.SimulationItemMutationService.ExecuteAsync(
            WorkerId,
            session.SimulationSessionId,
            new SimulationItemOperationRequest(
                operationId ?? Guid.NewGuid(),
                session.AccountId,
                session.CharacterId,
                session.WorkerId,
                session.WorkerRuntimeId,
                session.ShardId,
                session.SimulationSessionToken,
                new SimulationItemAccessRequest(false, false, false),
                ItemOperationKinds.ConsumeCarriedItem,
                expectedCharacterRevision)
            {
                Fields = fields
            },
            CancellationToken.None);
    }

    private static ItemInstanceSnapshotResponse? Slot(CharacterInventorySnapshotResponse snapshot, int slotIndex)
    {
        return snapshot.PermanentInventory.Slots.Single(slot => slot.SlotIndex == slotIndex).Item;
    }

    private static async Task<ItemTransactionResult> GrantAsync(
        PostgresIntegrationTestContext context,
        IntegrationPlayer player,
        CharacterInventorySnapshotResponse snapshot,
        string definitionId,
        int quantity,
        Guid destinationContainerId,
        int destinationSlotIndex)
    {
        var result = await context.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<GrantItemCommand>(
                Guid.NewGuid(),
                ItemTransactionActor.ForSystem(),
                new GrantItemCommand(
                    player.Character.Id,
                    snapshot.ItemStateRevision,
                    definitionId,
                    quantity,
                    destinationContainerId,
                    destinationSlotIndex)),
            CancellationToken.None);
        Assert.True(result.Succeeded, result.Error?.Message);
        return result;
    }

    private static async Task<CharacterInventorySnapshotResponse> GetSnapshotAsync(
        PostgresIntegrationTestContext context,
        IntegrationPlayer player)
    {
        var result = await context.ItemQueryService.GetCharacterInventoryAsync(
            player.Registration.AccountId,
            player.Character.Id,
            CancellationToken.None);
        Assert.True(result.Succeeded, result.Error?.Message);
        return result.Value!;
    }

    private static async Task<ConsumedSimulationJoinTicketResponse> JoinAsync(
        PostgresIntegrationTestContext context,
        IntegrationPlayer player)
    {
        var join = await context.ShardService.CreateJoinTicketAsync(
            player.Account,
            ShardId,
            PostgresIntegrationTestContext.CreateJoinRequest(player.Character.Id),
            CancellationToken.None);
        Assert.True(join.Succeeded, join.Error?.Message);
        var consumed = await context.ShardService.ConsumeJoinTicketAsync(
            JoinTicketProofs.Consume(
                join.Value!,
                WorkerId,
                RuntimeId,
                ShardId),
            CancellationToken.None);
        Assert.True(consumed.Succeeded, consumed.Error?.Message);
        return consumed.Value!;
    }
}
