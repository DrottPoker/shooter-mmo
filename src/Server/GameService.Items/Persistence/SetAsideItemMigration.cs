namespace Mmorpg.GameService.Items.Persistence;

internal static class SetAsideItemMigration
{
    public const string Id = "202612251420_set_aside_items";

    // The opening check takes older copies of items out of a group whose database came back from an
    // earlier moment. Each copy is kept here as it was, with where it lay, for support. The rows
    // stay and outlive everything they name, so they have no foreign keys.
    public const string Sql = """
        create table set_aside_items (
            id uuid primary key,
            item_instance_id uuid not null,
            move_count integer not null,
            definition_id text not null,
            quantity integer not null,
            character_id uuid null,
            corpse_id uuid null,
            state jsonb not null,
            operation_id uuid not null,
            set_aside_at timestamptz not null default clock_timestamp(),
            constraint ck_set_aside_items_quantity check (quantity > 0)
        );

        create index ix_set_aside_items_item on set_aside_items (item_instance_id);
        create index ix_set_aside_items_character on set_aside_items (character_id) where character_id is not null;
        """;
}
