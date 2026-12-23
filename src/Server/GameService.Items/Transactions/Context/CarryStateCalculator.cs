using Mmorpg.GameService.Platform.Database;
using Mmorpg.WorldData.Items;

namespace Mmorpg.GameService.Items.Transactions;

// Recomputes carried weight and carry capacity from the carried containers and the equipped
// Bag. Item transactions and the startup recompute share this one rule.
internal static class CarryStateCalculator
{
    // Adds the reads of the carry state of every listed character that has item state, next to
    // the stored state that it replaces. Arithmetic overflow throws OverflowException when the
    // caller reads the result, so callers decide whether it is a rejection.
    public static PostgresBatchResult<IReadOnlyDictionary<Guid, CalculatedCarryState>> AddCalculate(
        PostgresBatch batch,
        Guid[] characterIds)
    {
        var parameters = new
        {
            CharacterIds = characterIds,
            BagSlotId = ItemEquipmentSlotIds.Bag,
            BagContentsType = ItemContainerTypeIds.BagContents
        };
        var weights = batch.Query<CarriedItemWeightRow>(
            """
            -- Each branch is an indexed lookup; an OR across joined tables scans every item.
            with carried_containers as (
                select state.character_id, state.permanent_inventory_container_id as container_id
                from character_item_states state
                where state.character_id = any(@CharacterIds)
                union
                select bag.equipped_character_id, container.id
                from item_instances bag
                join item_containers container
                  on container.bound_bag_item_instance_id = bag.id
                where bag.equipped_character_id = any(@CharacterIds)
                  and bag.equipment_slot_id = @BagSlotId
                  and container.container_type = @BagContentsType
                  and container.lifecycle = 'active'
            )
            select
                carried.character_id as "CharacterId",
                definition.unit_weight as "UnitWeight",
                item.quantity as "Quantity"
            from carried_containers carried
            join item_instances item on item.container_id = carried.container_id
            join item_definitions definition on definition.id = item.definition_id;
            """,
            parameters);
        var capacities = batch.Query<CarryCapacityRow>(
            """
            select
                state.character_id as "CharacterId",
                state.base_carry_capacity as "BaseCarryCapacity",
                coalesce((
                    select max(bag.carry_capacity_bonus)
                    from item_instances item
                    join bag_definitions bag on bag.definition_id = item.definition_id
                    where item.equipped_character_id = state.character_id
                      and item.equipment_slot_id = @BagSlotId
                ), 0) as "BagCarryCapacityBonus",
                state.carried_weight as "PreviousCarriedWeight",
                state.carry_capacity as "PreviousCarryCapacity"
            from character_item_states state
            where state.character_id = any(@CharacterIds);
            """,
            parameters);
        return PostgresBatchResult.Combine(weights, capacities, Calculate);
    }

    private static IReadOnlyDictionary<Guid, CalculatedCarryState> Calculate(
        IReadOnlyList<CarriedItemWeightRow> weights,
        IReadOnlyList<CarryCapacityRow> capacities)
    {
        var weightsByCharacter = weights.ToLookup(row => row.CharacterId);
        return capacities.ToDictionary(
            row => row.CharacterId,
            row => new CalculatedCarryState(
                ItemWeightRules.SumWeight(weightsByCharacter[row.CharacterId].Select(weight =>
                    ItemWeightRules.CalculateStackWeight(weight.UnitWeight, weight.Quantity))),
                checked(row.BaseCarryCapacity + row.BagCarryCapacityBonus),
                row.PreviousCarriedWeight,
                row.PreviousCarryCapacity));
    }

    private sealed class CarriedItemWeightRow
    {
        public Guid CharacterId { get; set; }

        public long UnitWeight { get; set; }

        public int Quantity { get; set; }
    }

    private sealed class CarryCapacityRow
    {
        public Guid CharacterId { get; set; }

        public long BaseCarryCapacity { get; set; }

        public long BagCarryCapacityBonus { get; set; }

        public long PreviousCarriedWeight { get; set; }

        public long PreviousCarryCapacity { get; set; }
    }
}

// The carry state that the items give now, and the stored one before the update.
internal sealed record CalculatedCarryState(
    long CarriedWeight,
    long CarryCapacity,
    long PreviousCarriedWeight,
    long PreviousCarryCapacity);
