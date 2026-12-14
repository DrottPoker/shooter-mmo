namespace Mmorpg.GameService.Characters.Persistence;

internal static class CharacterActionBarMigration
{
    public const string Id = "202612141200_character_action_bars";

    // The stored action bar of a character: its ten slots in order, each an item definition id or
    // null for an empty slot. A character without a row has never changed its bar and has an empty
    // one, so no existing character gets a row here.
    public const string Sql = """
        create table character_action_bars (
            character_id uuid primary key references characters(id) on delete cascade,
            slots jsonb not null,
            updated_at timestamptz not null default now(),
            constraint ck_character_action_bars_slots check (
                jsonb_typeof(slots) = 'array'
                and jsonb_array_length(slots) = 10
                and not jsonb_path_exists(slots, 'strict $[*] ? (@.type() != "string" && @.type() != "null")'))
        );
        """;
}
