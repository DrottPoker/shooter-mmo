using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.Server.Common.Identity;

namespace Mmorpg.GameService.Items.Transactions.Domain;

// The item writes of a live Mob loot grant: a new item under the id derived from its grant id,
// in a container slot or an equipment slot, or a top-up of an existing stack, each with its
// audit rows. A quest drop is created with its quest's lineage. The writes stay in the
// transaction's pending writes, so a caller that reads or writes after one runs them first.
internal static class MobLootWrites
{
    public static Guid ItemInstanceId(Guid grantId)
    {
        return ScopedGuid.Create("mob-loot-item", grantId);
    }

    public static void CreateInContainer(
        ItemTransactionContext context,
        MobLootGrantSource grant,
        ResolvedItemDefinition definition,
        int quantity,
        Guid containerId,
        int slotIndex)
    {
        var itemInstanceId = ItemInstanceId(grant.GrantId);
        context.Writes.Execute(
            """
            insert into item_instances (
                id,
                definition_id,
                quantity,
                container_id,
                container_slot_index)
            values (
                @ItemInstanceId,
                @DefinitionId,
                @Quantity,
                @ContainerId,
                @SlotIndex);
            """,
            new
            {
                ItemInstanceId = itemInstanceId,
                DefinitionId = definition.RuntimeDefinition.Id,
                Quantity = quantity,
                ContainerId = containerId,
                SlotIndex = slotIndex
            });
        Journal(context, grant, itemInstanceId, "live_mob_loot_granted", null);
        context.Journal.TouchContainer(containerId);
    }

    public static async Task CreateQuestDropInContainerAsync(
        ItemTransactionContext context,
        MobLootGrantSource grant,
        ResolvedItemDefinition definition,
        int quantity,
        Guid containerId,
        int slotIndex,
        string questId,
        CancellationToken cancellationToken)
    {
        var itemInstanceId = ItemInstanceId(grant.GrantId);
        await NewItemInstances.CreateAsync(
            context,
            context.Writes,
            itemInstanceId,
            definition,
            quantity,
            containerId,
            slotIndex,
            ItemPolicySourceKinds.QuestGrant,
            questId,
            cancellationToken);
        Journal(context, grant, itemInstanceId, "live_mob_quest_drop_granted", null);
        context.Journal.TouchContainer(containerId);
    }

    public static void CreateEquipped(
        ItemTransactionContext context,
        MobLootGrantSource grant,
        ResolvedItemDefinition definition,
        int quantity,
        string equipmentSlotId)
    {
        var itemInstanceId = ItemInstanceId(grant.GrantId);
        context.Writes.Execute(
            """
            insert into item_instances (
                id,
                definition_id,
                quantity,
                equipped_character_id,
                equipment_slot_id)
            values (
                @ItemInstanceId,
                @DefinitionId,
                @Quantity,
                @CharacterId,
                @EquipmentSlotId);
            """,
            new
            {
                ItemInstanceId = itemInstanceId,
                DefinitionId = definition.RuntimeDefinition.Id,
                Quantity = quantity,
                grant.CharacterId,
                EquipmentSlotId = equipmentSlotId
            });
        Journal(context, grant, itemInstanceId, "live_mob_loot_granted", null);
    }

    public static void TopUp(
        ItemTransactionContext context,
        MobLootGrantSource grant,
        Guid targetItemInstanceId,
        int quantity)
    {
        var beforeState = context.Journal.CaptureItemStateJson(context.Writes, targetItemInstanceId);
        context.Writes.Execute(
            """
            update item_instances
            set quantity = quantity + @Quantity,
                revision = revision + 1,
                updated_at = now()
            where id = @ItemInstanceId;
            """,
            new { Quantity = quantity, ItemInstanceId = targetItemInstanceId });
        Journal(context, grant, targetItemInstanceId, "live_mob_loot_merged", beforeState);
    }

    // The item's state after the pending write, and the audit rows.
    private static void Journal(
        ItemTransactionContext context,
        MobLootGrantSource grant,
        Guid itemInstanceId,
        string auditKind,
        PostgresBatchResult<string?>? beforeState)
    {
        var afterState = context.Journal.CaptureItemStateJson(context.Writes, itemInstanceId);
        context.Journal.AddPendingItemAudit(auditKind, itemInstanceId, beforeState, afterState);
        context.Journal.AddMetadataAudit(
            "live_mob_loot_grant_committed",
            null,
            new
            {
                grant.GrantId,
                grant.SourceCorpseId,
                grant.SourceActorDefinitionId,
                grant.CharacterId,
                ItemInstanceId = itemInstanceId
            });
        context.Journal.TouchCharacter(grant.CharacterId);
        context.Journal.IncludeResultItem(itemInstanceId);
    }
}

// Where one live Mob loot grant comes from and who receives it.
internal sealed record MobLootGrantSource(
    Guid GrantId,
    Guid SourceCorpseId,
    string SourceActorDefinitionId,
    Guid CharacterId);
