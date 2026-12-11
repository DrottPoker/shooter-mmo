namespace Mmorpg.GameService.Items.Persistence;

internal static class IronSwordOffHandMigration
{
    public const string Id = "202612111200_iron_sword_off_hand";

    // The Iron Sword fits the off hand as well as the main hand, so a second one makes a dual
    // wielder. The new compatible slot changes its structural fingerprint, so the stored
    // fingerprint as it was before is restamped to its new value, and the definition gains the
    // off-hand slot row that the catalog seeder writes for it. No item moves: every sword stays
    // where it is. A definition with any other stored fingerprint keeps it and its slot rows,
    // and the catalog seeder still refuses a structural change of a definition with live
    // instances.
    public const string Sql = """
        with restamped as (
            update item_definitions definition
            set structural_fingerprint = restamp.new_fingerprint,
                updated_at = now()
            from (values
                ('weapon.iron_sword', '5ef67777a6bf9e234523ec5548fcc519ab9c225e15ae2fdf6e708dbc74d0c12e', '1912b15f64d69968657c164a779d83fd243796972c4504a54891b44bcd8b7859'))
                as restamp(id, old_fingerprint, new_fingerprint)
            where definition.id = restamp.id
              and definition.structural_fingerprint = restamp.old_fingerprint
            returning definition.id)
        insert into item_definition_equipment_slots (definition_id, equipment_slot_id)
        select restamped.id, 'off_hand'
        from restamped
        on conflict (definition_id, equipment_slot_id) do nothing;
        """;
}
