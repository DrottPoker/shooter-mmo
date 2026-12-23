using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Items.Integration;

internal sealed class CharacterPreviewEquipment : ICharacterPreviewEquipment
{
    public async Task<ILookup<Guid, CharacterPreviewItem>> ReadAsync(
        PostgresTransactionScope scope,
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(characterIds);

        var rows = await scope.Connection.QueryAsync<EquipmentRow>(new CommandDefinition(
            """
            select item.equipped_character_id as "CharacterId",
                   item.equipment_slot_id as "EquipmentSlotId",
                   item.definition_id as "DefinitionId"
            from item_instances item
            join equipment_slots slot on slot.id = item.equipment_slot_id
            where item.equipped_character_id = any(@CharacterIds) and slot.is_active
            order by item.equipped_character_id, slot.display_order, slot.id;
            """,
            new { CharacterIds = characterIds.ToArray() },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return rows.ToLookup(row => row.CharacterId,
            row => new CharacterPreviewItem(row.EquipmentSlotId, row.DefinitionId));
    }

    private sealed record EquipmentRow(Guid CharacterId, string EquipmentSlotId, string DefinitionId);
}
