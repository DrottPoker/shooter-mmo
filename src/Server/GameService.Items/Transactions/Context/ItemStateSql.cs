namespace Mmorpg.GameService.Items.Transactions;

// The state of an item in the form that ItemChangeJournal stores, for statements that record many
// items at once. The item row must use the alias "item".
internal static class ItemStateSql
{
    public const string State = """
        jsonb_build_object(
            'itemInstanceId', item.id,
            'definitionId', item.definition_id,
            'quantity', item.quantity,
            'revision', item.revision,
            'containerId', item.container_id,
            'containerSlotIndex', item.container_slot_index,
            'equippedCharacterId', item.equipped_character_id,
            'equipmentSlotId', item.equipment_slot_id,
            'policies', (
                select coalesce(
                    jsonb_agg(
                        jsonb_build_object(
                            'policyKind', policy.policy_kind,
                            'status', policy.status,
                            'sourceKind', policy.source_kind,
                            'sourceId', policy.source_id,
                            'revision', policy.revision)
                        order by policy.created_at, policy.id),
                    '[]')
                from item_instance_policies policy
                where policy.item_instance_id = item.id))
        """;
}
