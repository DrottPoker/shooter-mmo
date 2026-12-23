using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Items.Transactions.Handlers;

// Moves an item to another container slot or swaps two container items.
internal sealed class ItemRelocationCommandHandler
    : IItemCommandHandler<RelocateItemCommand>,
    IItemCommandHandler<SwapContainerItemsCommand>
{
    public async Task ExecuteAsync(
        ItemTransactionContext context,
        RelocateItemCommand command,
        CancellationToken cancellationToken)
    {
        // The most frequent item operation, so its reads travel with the locks and its write with
        // the finalizer. The checks keep the order of the reads.
        var loaded = await context.Locks.LockCharacterStatesAndScopeAsync(
            [new CharacterLockRequest(command.CharacterId, command.ExpectedCharacterRevision)],
            [command.ItemInstanceId],
            [command.DestinationContainerId],
            (batch, scope) => (
                Item: context.State.AddLoadItem(batch, command.ItemInstanceId),
                Destination: context.State.AddLoadContainer(batch, command.DestinationContainerId),
                Definition: context.State.AddLoadDefinition(batch, scope.DefinitionIdOf(command.ItemInstanceId)),
                Slots: context.Placement.AddLoadSlots(
                    batch,
                    command.DestinationContainerId,
                    command.DestinationSlotIndex)),
            cancellationToken);
        var item = context.State.EnsureOwnedItem(
            loaded.Item.Value,
            command.ItemInstanceId,
            command.CharacterId,
            command.ExpectedItemRevision);
        if (item.ContainerId is null)
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.ItemSlotIncompatible,
                "Relocate accepts only an item currently assigned to a container slot.");
        }

        if (string.Equals(item.SourceContainerType, "recovery_storage", StringComparison.Ordinal))
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.RecoveryAccessRequired,
                "Recovery Storage items must be withdrawn through a delivery claim.");
        }

        var destination = context.State.EnsureOwnedContainer(loaded.Destination.Value, command.CharacterId);
        var definition = loaded.Definition.Value();
        var bagHasContents = await context.State.BagHasContentsAsync(item, cancellationToken);
        var slotIndex = ItemSlotPlacement.SelectDestinationSlot(
            destination,
            loaded.Slots.Value,
            definition,
            item.Quantity,
            command.DestinationSlotIndex,
            bagHasContents,
            item.IsBag ? item.ItemInstanceId : null);
        var move = context.Writes;
        var beforeState = context.Journal.CaptureItemStateJson(move, item.ItemInstanceId);
        move.Execute(
            """
            update item_instances
            set container_id = @DestinationContainerId,
                container_slot_index = @DestinationSlotIndex,
                equipped_character_id = null,
                equipment_slot_id = null,
                revision = revision + 1,
                updated_at = now()
            where id = @ItemInstanceId;
            """,
            new
            {
                DestinationContainerId = destination.ContainerId,
                DestinationSlotIndex = slotIndex,
                item.ItemInstanceId
            });
        var afterState = context.Journal.CaptureItemStateJson(move, item.ItemInstanceId);
        context.Journal.AddPendingItemAudit("item_relocated", item.ItemInstanceId, beforeState, afterState);
        context.Journal.TouchContainer(item.ContainerId);
        context.Journal.TouchContainer(destination.ContainerId);
        context.Journal.TouchCharacter(command.CharacterId);
        context.Journal.IncludeResultItem(item.ItemInstanceId);
    }

    public async Task ExecuteAsync(
        ItemTransactionContext context,
        SwapContainerItemsCommand command,
        CancellationToken cancellationToken)
    {
        if (command.FirstItemInstanceId == command.SecondItemInstanceId)
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.ItemSlotIncompatible,
                "An item cannot swap its container slot with itself.");
        }

        var loaded = await context.Locks.LockCharacterStatesAndScopeAsync(
            [new CharacterLockRequest(command.CharacterId, command.ExpectedCharacterRevision)],
            [command.FirstItemInstanceId, command.SecondItemInstanceId],
            [],
            (batch, scope) => (
                FirstItem: context.State.AddLoadItem(batch, command.FirstItemInstanceId),
                SecondItem: context.State.AddLoadItem(batch, command.SecondItemInstanceId),
                FirstDefinition: context.State.AddLoadDefinition(
                    batch,
                    scope.DefinitionIdOf(command.FirstItemInstanceId)),
                SecondDefinition: context.State.AddLoadDefinition(
                    batch,
                    scope.DefinitionIdOf(command.SecondItemInstanceId))),
            cancellationToken);
        var firstItem = context.State.EnsureOwnedItem(
            loaded.FirstItem.Value,
            command.FirstItemInstanceId,
            command.CharacterId,
            command.ExpectedFirstItemRevision);
        var secondItem = context.State.EnsureOwnedItem(
            loaded.SecondItem.Value,
            command.SecondItemInstanceId,
            command.CharacterId,
            command.ExpectedSecondItemRevision);
        if (firstItem.ContainerId is null
            || firstItem.ContainerSlotIndex is null
            || secondItem.ContainerId is null
            || secondItem.ContainerSlotIndex is null)
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.ItemSlotIncompatible,
                "Ordinary item swaps require two container-assigned items.");
        }

        if (string.Equals(
                firstItem.SourceContainerType,
                "recovery_storage",
                StringComparison.Ordinal)
            || string.Equals(
                secondItem.SourceContainerType,
                "recovery_storage",
                StringComparison.Ordinal))
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.RecoveryAccessRequired,
                "Recovery Storage items must be withdrawn through a delivery claim.");
        }

        var places = new PostgresBatch(context.Scope);
        var firstPlace = context.State.AddLoadContainer(places, firstItem.ContainerId.Value);
        var secondPlace = context.State.AddLoadContainer(places, secondItem.ContainerId.Value);
        var firstSlot = context.Placement.AddLoadSlots(
            places,
            firstItem.ContainerId.Value,
            firstItem.ContainerSlotIndex.Value);
        var secondSlot = context.Placement.AddLoadSlots(
            places,
            secondItem.ContainerId.Value,
            secondItem.ContainerSlotIndex.Value);
        await places.ExecuteAsync(cancellationToken);
        var firstContainer = context.State.EnsureOwnedContainer(firstPlace.Value, command.CharacterId);
        var secondContainer = context.State.EnsureOwnedContainer(secondPlace.Value, command.CharacterId);
        var firstDefinition = loaded.FirstDefinition.Value();
        var secondDefinition = loaded.SecondDefinition.Value();
        var firstBagHasContents = await context.State.BagHasContentsAsync(
            firstItem,
            cancellationToken);
        var secondBagHasContents = await context.State.BagHasContentsAsync(
            secondItem,
            cancellationToken);

        ItemSlotPlacement.SelectDestinationSlot(
            secondContainer,
            secondSlot.Value,
            firstDefinition,
            firstItem.Quantity,
            secondItem.ContainerSlotIndex.Value,
            firstBagHasContents,
            firstItem.IsBag ? firstItem.ItemInstanceId : null,
            secondItem.ItemInstanceId);
        ItemSlotPlacement.SelectDestinationSlot(
            firstContainer,
            firstSlot.Value,
            secondDefinition,
            secondItem.Quantity,
            firstItem.ContainerSlotIndex.Value,
            secondBagHasContents,
            secondItem.IsBag ? secondItem.ItemInstanceId : null,
            firstItem.ItemInstanceId);

        var swap = context.Writes;
        var firstBeforeState = context.Journal.CaptureItemStateJson(swap, firstItem.ItemInstanceId);
        var secondBeforeState = context.Journal.CaptureItemStateJson(swap, secondItem.ItemInstanceId);
        swap.Execute("set constraints ux_item_instances_container_slot deferred;");
        swap.Execute(
            """
            update item_instances
            set container_id = case
                    when id = @FirstItemInstanceId then @SecondContainerId::uuid
                    else @FirstContainerId::uuid
                end,
                container_slot_index = case
                    when id = @FirstItemInstanceId then @SecondContainerSlotIndex::integer
                    else @FirstContainerSlotIndex::integer
                end,
                revision = revision + 1,
                updated_at = now()
            where id = any(@ItemInstanceIds);
            """,
            new
            {
                command.FirstItemInstanceId,
                command.SecondItemInstanceId,
                ItemInstanceIds = new[]
                {
                    command.FirstItemInstanceId,
                    command.SecondItemInstanceId
                },
                FirstContainerId = firstContainer.ContainerId,
                FirstContainerSlotIndex = firstItem.ContainerSlotIndex.Value,
                SecondContainerId = secondContainer.ContainerId,
                SecondContainerSlotIndex = secondItem.ContainerSlotIndex.Value
            });
        var firstAfterState = context.Journal.CaptureItemStateJson(swap, firstItem.ItemInstanceId);
        var secondAfterState = context.Journal.CaptureItemStateJson(swap, secondItem.ItemInstanceId);
        context.Journal.AddPendingItemAudit(
            "container_items_swapped",
            firstItem.ItemInstanceId,
            firstBeforeState,
            firstAfterState);
        context.Journal.AddPendingItemAudit(
            "container_items_swapped",
            secondItem.ItemInstanceId,
            secondBeforeState,
            secondAfterState);
        context.Journal.TouchContainer(firstContainer.ContainerId);
        context.Journal.TouchContainer(secondContainer.ContainerId);
        context.Journal.TouchCharacter(command.CharacterId);
        context.Journal.IncludeResultItem(firstItem.ItemInstanceId);
        context.Journal.IncludeResultItem(secondItem.ItemInstanceId);
    }
}
