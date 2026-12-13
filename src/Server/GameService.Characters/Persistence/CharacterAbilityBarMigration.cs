namespace Mmorpg.GameService.Characters.Persistence;

internal static class CharacterAbilityBarMigration
{
    public const string Id = "202612131300_character_ability_bars";

    // The stored ability bar of a character: its ten slots in order, each an ability id or null
    // for an empty slot. A character without a row has never changed its bar, and the
    // SimulationWorker gives it the default bar, so no existing character gets a row here.
    public const string Sql = """
        create table character_ability_bars (
            character_id uuid primary key references characters(id) on delete cascade,
            slots jsonb not null,
            updated_at timestamptz not null default now(),
            constraint ck_character_ability_bars_slots check (
                jsonb_typeof(slots) = 'array'
                and jsonb_array_length(slots) = 10
                and not jsonb_path_exists(slots, 'strict $[*] ? (@.type() != "string" && @.type() != "null")'))
        );
        """;
}
