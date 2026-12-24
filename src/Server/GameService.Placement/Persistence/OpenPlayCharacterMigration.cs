namespace Mmorpg.GameService.Placement.Persistence;

internal static class OpenPlayCharacterMigration
{
    public const string Id = "202612251320_open_play_characters";

    // A character leaves for another group only when it has no open play here.
    public const string Sql = """
        create index ix_simulation_plays_open_character on simulation_plays (character_id)
            where ended_at is null;
        """;
}
