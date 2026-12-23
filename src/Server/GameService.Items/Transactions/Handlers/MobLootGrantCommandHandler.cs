using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Items.Transactions.Domain;
using Mmorpg.Server.Common.Identity;
using Mmorpg.WorldData.Items;

namespace Mmorpg.GameService.Items.Transactions.Handlers;

// Grants live Mob loot to the looting character: under a derived item id into an empty container
// or equipment slot, or as a top-up of a compatible stack that the worker names in that slot. It
// never swaps, because the worker holds the corpse in memory and cannot take an item back. A
// quest drop goes into a container slot with its quest's lineage, at most the quantity that the
// quest still needs.
internal sealed class MobLootGrantCommandHandler(CorpseQuestDrops questDrops)
    : IItemCommandHandler<GrantMobLootCommand>
{
    private readonly CorpseQuestDrops questDrops = questDrops;

    public async Task ExecuteAsync(
        ItemTransactionContext context,
        GrantMobLootCommand command,
        CancellationToken cancellationToken)
    {
        var toEquipment = command.EquipmentSlotId is not null;
        if (context.Actor.Authority != ItemTransactionAuthority.SimulationWorker
            || command.GrantId == Guid.Empty
            || command.GrantId != context.OperationId
            || command.SourceCorpseId == Guid.Empty
            || !Identifiers.IsContentIdentifier(command.SourceActorDefinitionId)
            || command.CharacterId == Guid.Empty
            || command.ExpectedCharacterRevision < 0
            || (command.TargetItemInstanceId is null) != (command.ExpectedTargetItemRevision is null)
            || command.TargetItemInstanceId == Guid.Empty
            || command.ExpectedTargetItemRevision < 0
            || (command.QuestId is not null && !Identifiers.IsContentIdentifier(command.QuestId))
            || (toEquipment
                ? string.IsNullOrWhiteSpace(command.EquipmentSlotId)
                    || !MobLootRules.NamesEquipmentDestinationOnly(
                        command.DestinationContainerId,
                        command.ExpectedDestinationContainerRevision,
                        command.DestinationSlotIndex)
                : command.DestinationContainerId == Guid.Empty
                    || command.ExpectedDestinationContainerRevision < 0
                    || command.DestinationSlotIndex < 0))
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.MobLootGrantInvalid,
                "The live Mob loot grant is incomplete or invalid.");
        }

        // A container destination and its slot are known, so their reads travel with the locks.
        var loaded = await context.Locks.LockCharacterStatesAndScopeAsync(
            [new CharacterLockRequest(
                command.CharacterId,
                command.ExpectedCharacterRevision)],
            command.TargetItemInstanceId is Guid targetId ? [targetId] : [],
            toEquipment ? [] : [command.DestinationContainerId],
            (batch, _) => (
                Definition: context.State.AddLoadDefinition(batch, command.DefinitionId),
                Destination: toEquipment
                    ? null
                    : context.State.AddLoadContainer(batch, command.DestinationContainerId),
                Slots: toEquipment
                    ? null
                    : context.Placement.AddLoadSlots(
                        batch,
                        command.DestinationContainerId,
                        command.DestinationSlotIndex)),
            cancellationToken);
        var definition = loaded.Definition.Value();
        var quantity = command.Quantity;
        if (command.QuestId is null)
        {
            MobLootRules.ValidateMobLootDefinition(definition, command.Quantity);
        }
        else
        {
            quantity = await NeededQuestDropAsync(context, command, definition, toEquipment, cancellationToken);
        }

        await MobLootRules.RecordGrantAsync(
            context,
            command.GrantId,
            command.CharacterId,
            command.SourceCorpseId,
            cancellationToken);
        var grant = new MobLootGrantSource(
            command.GrantId,
            command.SourceCorpseId,
            command.SourceActorDefinitionId,
            command.CharacterId);
        var destination = loaded.Destination is null
            ? null
            : EnsureDestination(context, command, loaded.Destination.Value);

        if (command.TargetItemInstanceId is not null)
        {
            await TopUpAsync(
                context,
                command,
                grant,
                definition,
                destination,
                loaded.Slots?.Value ?? [],
                quantity,
                cancellationToken);
            return;
        }

        if (destination is null)
        {
            await context.Placement.EnsureEquipmentDestinationAsync(
                command.CharacterId,
                command.EquipmentSlotId!,
                definition,
                quantity,
                false,
                cancellationToken);
            MobLootWrites.CreateEquipped(context, grant, definition, quantity, command.EquipmentSlotId!);
            return;
        }

        var slotIndex = ItemSlotPlacement.SelectDestinationSlot(
            destination,
            loaded.Slots!.Value,
            definition,
            quantity,
            command.DestinationSlotIndex,
            false,
            null);
        if (command.QuestId is null)
        {
            MobLootWrites.CreateInContainer(
                context,
                grant,
                definition,
                quantity,
                destination.ContainerId,
                slotIndex);
        }
        else
        {
            await MobLootWrites.CreateQuestDropInContainerAsync(
                context,
                grant,
                definition,
                quantity,
                destination.ContainerId,
                slotIndex,
                command.QuestId,
                cancellationToken);
        }
    }

    // A quest drop is a protected quest item that never equips, and its quest must still need it.
    private async Task<int> NeededQuestDropAsync(
        ItemTransactionContext context,
        GrantMobLootCommand command,
        ResolvedItemDefinition definition,
        bool toEquipment,
        CancellationToken cancellationToken)
    {
        if (toEquipment
            || !CorpseQuestDrops.IsQuestDropItem(definition)
            || command.Quantity > definition.RuntimeDefinition.MaximumStackSize)
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.MobLootGrantInvalid,
                "A quest drop must be a protected quest item within its stack limit, looted into a container slot.");
        }

        var needed = await questDrops.NeededAsync(
            context,
            command.CharacterId,
            command.QuestId!,
            command.SourceActorDefinitionId,
            definition,
            command.Quantity,
            cancellationToken);
        if (needed == 0)
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.QuestItemNotNeeded,
                "Your quests do not need this item anymore.");
        }

        return needed;
    }

    private static LockedContainer EnsureDestination(
        ItemTransactionContext context,
        GrantMobLootCommand command,
        LockedContainer? loaded)
    {
        var destination = context.State.EnsureOwnedContainer(loaded, command.CharacterId);
        if (destination.Revision != command.ExpectedDestinationContainerRevision)
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.ItemStateConflict,
                "The Mob loot destination container revision is stale.");
        }

        return destination;
    }

    // Adds the loot to the named stack, which must still be in the named slot, have the loot's
    // definition, merge under the stack rules, and stay within its slot's limit. A quest drop
    // merges only with a stack that carries the same quest's lineage.
    private static async Task TopUpAsync(
        ItemTransactionContext context,
        GrantMobLootCommand command,
        MobLootGrantSource grant,
        ResolvedItemDefinition definition,
        LockedContainer? destination,
        IReadOnlyList<ItemSlotPlacement.ContainerSlotQueryRow> slots,
        int quantity,
        CancellationToken cancellationToken)
    {
        var target = await context.State.LoadOwnedItemAsync(
            command.TargetItemInstanceId!.Value,
            command.CharacterId,
            command.ExpectedTargetItemRevision!.Value,
            cancellationToken);
        var inNamedSlot = destination is null
            ? target.EquippedCharacterId == command.CharacterId
                && string.Equals(target.EquipmentSlotId, command.EquipmentSlotId, StringComparison.Ordinal)
            : target.ContainerId == destination.ContainerId
                && target.ContainerSlotIndex == command.DestinationSlotIndex;
        if (!inNamedSlot)
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.ItemStateConflict,
                "The stack moved before the Mob loot top-up committed.");
        }

        if (!string.Equals(target.DefinitionId, definition.RuntimeDefinition.Id, StringComparison.Ordinal))
        {
            ItemTransactionContext.Reject(
                destination is null
                    ? ItemTransactionErrorCodes.EquipmentSlotOccupied
                    : ItemTransactionErrorCodes.ItemSlotOccupied,
                "Live Mob loot cannot swap with another item. Drop it on an empty slot or a stack of the same item.");
        }

        var targetPolicies = await context.State.LoadPoliciesAsync(target.ItemInstanceId, cancellationToken);
        var activeTargetPolicies = targetPolicies.Where(policy => string.Equals(
            policy.Status,
            ItemPolicyRules.ActiveStatus,
            StringComparison.Ordinal));
        var lootState = new ItemStackState(
            definition.RuntimeDefinition.Id,
            quantity,
            ItemPolicyStates.CalculatePolicyFingerprint(command.QuestId is null
                ? []
                : CorpseQuestDrops.LineagePolicies(definition, command.QuestId)),
            ItemPolicyStates.EmptyStackStateFingerprint);
        var targetState = new ItemStackState(
            target.DefinitionId,
            target.Quantity,
            ItemPolicyStates.CalculatePolicyFingerprint(activeTargetPolicies),
            ItemPolicyStates.EmptyStackStateFingerprint);
        var targetCanStack = ItemPolicyRules.Evaluate(
            definition.RuntimeDefinition,
            ItemPolicyStates.ToPolicyStates(targetPolicies)).CanStack;
        if (!targetCanStack || !ItemStackRules.CanMerge(definition.RuntimeDefinition, lootState, targetState))
        {
            var limitExceeded = targetCanStack && ItemStackRules.AreCompatible(lootState, targetState);
            ItemTransactionContext.Reject(
                limitExceeded
                    ? ItemTransactionErrorCodes.ItemStackLimitExceeded
                    : ItemTransactionErrorCodes.ItemStackIncompatible,
                limitExceeded
                    ? "The Mob loot would exceed the target stack limit."
                    : "The Mob loot and the target stack have incompatible state.");
        }

        if (destination is null)
        {
            await context.Placement.EnsureEquippedStackQuantityAsync(
                command.CharacterId,
                command.EquipmentSlotId!,
                definition,
                target.Quantity + quantity,
                cancellationToken);
        }
        else
        {
            ItemSlotPlacement.SelectDestinationSlot(
                destination,
                slots,
                definition,
                target.Quantity + quantity,
                command.DestinationSlotIndex,
                false,
                null,
                target.ItemInstanceId);
        }

        MobLootWrites.TopUp(context, grant, target.ItemInstanceId, quantity);
        if (destination is not null)
        {
            context.Journal.TouchContainer(destination.ContainerId);
        }
    }
}
